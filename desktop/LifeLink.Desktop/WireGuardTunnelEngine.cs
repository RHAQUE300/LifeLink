using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace LifeLink.Desktop;

/// <summary>
/// LifeLink-owned control plane for WireGuard. The official WireGuard tunnel
/// service supplies the signed Windows tunnel implementation; LifeLink owns
/// profile validation, lifecycle, status, telemetry and the user experience.
/// The WireGuard tray manager is never launched.
/// </summary>
internal sealed class WireGuardTunnelEngine : IDisposable
{
    private const string TunnelName = "lifelink";
    private const string ServiceName = "WireGuardTunnel$" + TunnelName;
    private const int MaximumProfileBytes = 512 * 1024;
    private readonly string _root;
    private readonly string _configPath;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private CancellationTokenSource? _monitor;
    private Task? _monitorTask;
    private string _status = "disconnected";
    private string _message = "VPN is disconnected.";
    private long _sequence;
    private long _received;
    private long _sent;
    private int _disposed;

    public event Action<string, string, bool>? StatusChanged;
    public event Action<OpenVpnManagementEvent>? TelemetryChanged;

    public WireGuardTunnelEngine(string appDataDirectory)
    {
        // Keep the provider's private key in the signed-in user's local
        // app-data tree, then grant the tunnel service explicit read access.
        // ProgramData would require elevation before the service installer is
        // even invoked, breaking first-use connects from a standard account.
        _root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LifeLink", "Vpn", "WireGuard");
        _configPath = Path.Combine(_root, TunnelName + ".conf");
    }

    public (string Status, string Message, bool Connected) Snapshot()
    {
        lock (_gate) return (_status, _message, _status == "connected");
    }

    public void DetectExistingTunnel()
    {
        try
        {
            var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var serviceQuery = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(systemDirectory, "sc.exe"),
                Arguments = "query \"" + ServiceName + "\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            if (serviceQuery is null) return;
            using (serviceQuery)
            {
                var output = serviceQuery.StandardOutput.ReadToEnd();
                var error = serviceQuery.StandardError.ReadToEnd();
                if (!serviceQuery.WaitForExit(5000))
                {
                    try { serviceQuery.Kill(entireProcessTree: true); } catch { }
                    return;
                }
                if (serviceQuery.ExitCode == 0 || File.Exists(_configPath))
                {
                    Set("error", "A previous LifeLink WireGuard tunnel or protected provider profile was found. Disconnect it from this LifeLink workspace before starting another provider.");
                    StartupDiagnostics.Write("Detected a persisted LifeLink WireGuard tunnel service or protected configuration during startup. It will be offered for explicit in-app cleanup.");
                }
                else if (!string.IsNullOrWhiteSpace(error))
                {
                    StartupDiagnostics.Write("WireGuard recovery check: " + error.Trim());
                }
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not inspect a previous LifeLink WireGuard tunnel during startup.", ex);
        }
    }

    public async Task ConnectProfileAsync(string configBase64, string profileName)
    {
        await _lifecycleGate.WaitAsync();
        try
        {
            ThrowIfDisposed();
            var wireguard = FindWireGuardExecutable()
                ?? throw new FileNotFoundException(
                    "The official WireGuard tunnel runtime is not installed. Install or repair the LifeLink Windows package.");

            byte[] bytes;
            try { bytes = Convert.FromBase64String(configBase64); }
            catch { throw new InvalidOperationException("The WireGuard provider returned an invalid profile."); }
            if (bytes.Length is 0 or > MaximumProfileBytes)
                throw new InvalidOperationException("The WireGuard profile must be between 1 byte and 512 KiB.");

            string source;
            try { source = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException)
            {
                throw new InvalidOperationException("The WireGuard profile is not valid UTF-8.");
            }

            var safeProfile = PrepareProfile(source);
            if (await IsServiceRunningAsync())
                throw new InvalidOperationException("A WireGuard tunnel is already running. Disconnect it before switching profiles.");

            Set("connecting", "Preparing the WireGuard tunnel for " + SafeProfileName(profileName) + "…");
            Directory.CreateDirectory(_root);
            RestrictDirectoryAccess(_root);
            // Protect a leftover config before overwriting it as well; an
            // interrupted prior run must never leave an old private key with
            // permissive file-level ACLs during the next connection attempt.
            if (File.Exists(_configPath)) RestrictFileAccess(_configPath);
            await File.WriteAllTextAsync(_configPath, safeProfile, new UTF8Encoding(false));
            RestrictFileAccess(_configPath);

            try
            {
                await RunElevatedAsync(wireguard, ["/installtunnelservice", _configPath], TimeSpan.FromSeconds(45));
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                while (!timeout.IsCancellationRequested)
                {
                    if (await IsServiceRunningAsync()) break;
                    await Task.Delay(500, timeout.Token);
                }
                if (!await IsServiceRunningAsync())
                    throw new InvalidOperationException("Windows did not start the WireGuard tunnel service. Check the WireGuard diagnostic log.");

                var wgPath = FindWgExecutable(wireguard);
                if (!File.Exists(wgPath))
                    throw new FileNotFoundException("The official WireGuard command-line utility (wg.exe) is missing from its installation folder.");

                Set("connecting", "WireGuard tunnel service is running. Waiting for the provider's first authenticated peer handshake…");
                lock (_gate)
                {
                    _received = 0;
                    _sent = 0;
                    _monitor?.Cancel();
                    _monitor?.Dispose();
                    _monitor = new CancellationTokenSource();
                    _monitorTask = MonitorAsync(wgPath, _monitor.Token, SafeProfileName(profileName));
                }
            }
            catch
            {
                // Do not leave a half-created service or a plaintext private key behind.
                try { await StopTunnelCoreAsync(wireguard); } catch { }
                throw;
            }
        }
        catch (Exception ex)
        {
            Set("error", ex.Message);
            throw;
        }
        finally { _lifecycleGate.Release(); }
    }

    public async Task DisconnectAsync()
    {
        await _lifecycleGate.WaitAsync();
        try
        {
            var wireguard = FindWireGuardExecutable();
            if (wireguard is null)
            {
                if (File.Exists(_configPath))
                    throw new FileNotFoundException("WireGuard is unavailable; LifeLink cannot safely remove its active tunnel service or private configuration.");
                Set("disconnected", "VPN is disconnected.");
                return;
            }

            Task? monitorTask;
            lock (_gate)
            {
                _monitor?.Cancel();
                monitorTask = _monitorTask;
            }
            if (monitorTask is not null)
            {
                try { await monitorTask.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (TimeoutException) { }
                catch (OperationCanceledException) { }
            }

            if (await IsServiceRunningAsync() || await ServiceExistsAsync())
                Set("disconnecting", "Stopping the WireGuard tunnel service…");

            await StopTunnelCoreAsync(wireguard);
            Set("disconnected", "WireGuard confirmed that its tunnel service stopped. The temporary profile was removed.");
        }
        catch (Exception ex)
        {
            Set("error", "LifeLink could not confirm WireGuard shutdown. The protected profile was retained for safe recovery. " + ex.Message);
            throw;
        }
        finally { _lifecycleGate.Release(); }
    }

    private async Task MonitorAsync(string wgPath, CancellationToken token, string profileName)
    {
        var startedUtc = DateTime.UtcNow;
        var handshakeConfirmed = false;
        var handshakeTimedOut = false;
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!await IsServiceRunningAsync())
                {
                    Set("error", "The WireGuard tunnel service stopped unexpectedly. No connected state is being reported.");
                    return;
                }

                var handshake = await ReadLatestHandshakeAsync(wgPath);
                var transfer = await ReadTransferAsync(wgPath);
                if (transfer.HasValue)
                {
                    lock (_gate)
                    {
                        _received = transfer.Value.Received;
                        _sent = transfer.Value.Sent;
                    }
                    PublishTelemetry();
                }

                if (handshake > 0 && !handshakeConfirmed)
                {
                    handshakeConfirmed = true;
                    Set("connected", "WireGuard confirmed an authenticated peer handshake for " + profileName + ".");
                }
                else if (!handshakeConfirmed && !handshakeTimedOut && DateTime.UtcNow - startedUtc > TimeSpan.FromSeconds(90))
                {
                    handshakeTimedOut = true;
                    Set("error", "The WireGuard service started, but no authenticated peer handshake arrived within 90 seconds. Check the provider endpoint, keys and network access. The tunnel remains available to disconnect from LifeLink.");
                }

                await Task.Delay(3000, token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Set("error", "WireGuard status monitoring failed: " + ex.Message);
        }
    }

    private async Task StopTunnelCoreAsync(string wireguard)
    {
        if (await ServiceExistsAsync())
            await RunElevatedAsync(wireguard, ["/uninstalltunnelservice", TunnelName], TimeSpan.FromSeconds(45));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (await ServiceExistsAsync())
            await Task.Delay(250, timeout.Token);

        if (await ServiceExistsAsync())
            throw new TimeoutException("Windows still reports the WireGuard tunnel service after removal.");

        try
        {
            if (File.Exists(_configPath)) File.Delete(_configPath);
            if (Directory.Exists(_root) && !Directory.EnumerateFileSystemEntries(_root).Any())
                Directory.Delete(_root);
        }
        catch (Exception ex)
        {
            throw new IOException("The WireGuard tunnel stopped, but its protected temporary profile could not be removed.", ex);
        }

        lock (_gate)
        {
            _monitor?.Cancel();
            _monitor?.Dispose();
            _monitor = null;
            _monitorTask = null;
        }
    }

    private async Task<bool> IsServiceRunningAsync()
    {
        var result = await RunAsync(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe"),
            ["query", ServiceName], TimeSpan.FromSeconds(5), allowNonZero: true);
        return result.ExitCode == 0 && result.Output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<bool> ServiceExistsAsync()
    {
        var result = await RunAsync(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe"),
            ["query", ServiceName], TimeSpan.FromSeconds(5), allowNonZero: true);
        // sc.exe returns ERROR_SERVICE_DOES_NOT_EXIST (1060) when the
        // tunnel service is absent. A successful query also covers a stopped
        // service, which still needs explicit uninstall during cleanup.
        return result.ExitCode == 0;
    }

    private static async Task<long> ReadLatestHandshakeAsync(string wgPath)
    {
        var result = await RunAsync(wgPath, ["show", TunnelName, "latest-handshakes"], TimeSpan.FromSeconds(5), allowNonZero: true);
        if (result.ExitCode != 0) return 0;
        long latest = 0;
        foreach (var line in result.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length >= 2 && long.TryParse(fields[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var stamp))
                latest = Math.Max(latest, stamp);
        }
        return latest;
    }

    private static async Task<(long Received, long Sent)?> ReadTransferAsync(string wgPath)
    {
        var result = await RunAsync(wgPath, ["show", TunnelName, "transfer"], TimeSpan.FromSeconds(5), allowNonZero: true);
        if (result.ExitCode != 0) return null;
        long received = 0, sent = 0;
        var found = false;
        foreach (var line in result.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 3) continue;
            if (long.TryParse(fields[^2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rx) &&
                long.TryParse(fields[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var tx))
            {
                received = checked(received + Math.Max(0, rx));
                sent = checked(sent + Math.Max(0, tx));
                found = true;
            }
        }
        return found ? (received, sent) : (0, 0);
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(
        string executable, IReadOnlyList<string> arguments, TimeSpan timeout, bool allowNonZero = false)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory
        };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        try
        {
            if (!process.Start()) throw new InvalidOperationException("Windows could not start " + Path.GetFileName(executable) + ".");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException(Path.GetFileName(executable) + " could not start: " + ex.Message, ex);
        }

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(timeout);
        try { await process.WaitForExitAsync(cancellation.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException(Path.GetFileName(executable) + " did not finish within " + timeout.TotalSeconds + " seconds.");
        }
        var output = (await stdout) + Environment.NewLine + (await stderr);
        if (!allowNonZero && process.ExitCode != 0)
            throw new InvalidOperationException(Path.GetFileName(executable) + " failed (exit code " + process.ExitCode + "): " + output.Trim());
        return (process.ExitCode, output);
    }

    private static async Task RunElevatedAsync(string executable, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = executable,
            Arguments = string.Join(" ", arguments.Select(QuoteArgument)),
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory
        }) ?? throw new InvalidOperationException("Windows did not start the WireGuard service controller.");

        using var cancellation = new CancellationTokenSource(timeout);
        try { await process.WaitForExitAsync(cancellation.Token); }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("The WireGuard service controller did not finish within " + timeout.TotalSeconds + " seconds.");
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException("WireGuard rejected the tunnel service operation (exit code " + process.ExitCode + ").");
    }

    private static string QuoteArgument(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    private static string? FindWireGuardExecutable()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var candidates = new[]
        {
            Path.Combine(programFiles, "WireGuard", "wireguard.exe"),
            Path.Combine(programFilesX86, "WireGuard", "wireguard.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string FindWgExecutable(string wireguard) =>
        Path.Combine(Path.GetDirectoryName(wireguard)!, "wg.exe");

    internal static string PrepareProfile(string profile)
    {
        if (string.IsNullOrWhiteSpace(profile) || Encoding.UTF8.GetByteCount(profile) > MaximumProfileBytes)
            throw new InvalidOperationException("WireGuard profile is empty or exceeds the 512 KiB limit.");

        var sections = new List<(string Name, Dictionary<string, string> Values)>();
        Dictionary<string, string>? current = null;
        foreach (var raw in profile.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                var name = line[1..^1].Trim();
                if (!name.Equals("Interface", StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals("Peer", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("WireGuard profile contains an unsupported section: " + name + ".");
                if (name.Equals("Interface", StringComparison.OrdinalIgnoreCase))
                {
                    if (sections.Count != 0)
                        throw new InvalidOperationException("A WireGuard profile may contain only one Interface section, before all Peer sections.");
                    current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    sections.Add(("Interface", current));
                }
                else
                {
                    if (sections.Count == 0)
                        throw new InvalidOperationException("A WireGuard Peer section cannot appear before Interface.");
                    current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    sections.Add(("Peer", current));
                }
                continue;
            }

            if (current is null)
                throw new InvalidOperationException("WireGuard profile settings must be inside an Interface or Peer section.");
            var separator = line.IndexOf('=');
            if (separator <= 0)
                throw new InvalidOperationException("WireGuard profile contains a malformed setting.");
            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (value.Length == 0 || value.Any(ch => ch == '\0' || ch == '\r' || ch == '\n'))
                throw new InvalidOperationException("WireGuard profile contains an empty or invalid value for " + key + ".");
            if (!current.TryAdd(key, value))
                throw new InvalidOperationException("WireGuard profile repeats the " + key + " setting.");
        }

        if (sections.Count < 2 || sections[0].Name != "Interface")
            throw new InvalidOperationException("A WireGuard profile must contain one Interface section and at least one Peer section.");

        var interfaceValues = sections[0].Values;
        ValidateAllowedKeys(interfaceValues, ["PrivateKey", "Address", "DNS", "ListenPort", "MTU"], "Interface");
        RequireKey(interfaceValues, "PrivateKey", "Interface");
        RequireKey(interfaceValues, "Address", "Interface");
        ValidateKey(interfaceValues["PrivateKey"], "Interface PrivateKey");
        ValidateCidrs(interfaceValues["Address"], "Interface Address");
        if (interfaceValues.TryGetValue("DNS", out var dns))
        {
            foreach (var value in dns.Split(',').Select(v => v.Trim()))
                if (!IPAddress.TryParse(value, out _))
                    throw new InvalidOperationException("WireGuard DNS entries must be valid IP addresses.");
        }
        if (interfaceValues.TryGetValue("ListenPort", out var listenPort) &&
            (!int.TryParse(listenPort, out var port) || port is < 1 or > 65535))
            throw new InvalidOperationException("WireGuard ListenPort must be between 1 and 65535.");
        if (interfaceValues.TryGetValue("MTU", out var mtu) &&
            (!int.TryParse(mtu, out var mtuValue) || mtuValue is < 576 or > 9000))
            throw new InvalidOperationException("WireGuard MTU must be between 576 and 9000.");

        var endpointCount = 0;
        for (var index = 1; index < sections.Count; index++)
        {
            var values = sections[index].Values;
            ValidateAllowedKeys(values, ["PublicKey", "PresharedKey", "AllowedIPs", "Endpoint", "PersistentKeepalive"], "Peer");
            RequireKey(values, "PublicKey", "Peer");
            RequireKey(values, "AllowedIPs", "Peer");
            ValidateKey(values["PublicKey"], "Peer PublicKey");
            if (values.TryGetValue("PresharedKey", out var psk)) ValidateKey(psk, "Peer PresharedKey");
            ValidateCidrs(values["AllowedIPs"], "Peer AllowedIPs");
            if (values.TryGetValue("Endpoint", out var endpoint))
            {
                ValidateEndpoint(endpoint);
                endpointCount++;
            }
            if (values.TryGetValue("PersistentKeepalive", out var keepalive) &&
                (!int.TryParse(keepalive, out var seconds) || seconds is < 0 or > 65535))
                throw new InvalidOperationException("WireGuard PersistentKeepalive must be between 0 and 65535 seconds.");
        }
        if (endpointCount == 0)
            throw new InvalidOperationException("At least one WireGuard Peer must define an Endpoint.");

        var output = new StringBuilder();
        foreach (var section in sections)
        {
            output.Append('[').Append(section.Name).AppendLine("]");
            foreach (var item in section.Values)
                output.Append(item.Key).Append(" = ").AppendLine(item.Value);
            output.AppendLine();
        }
        return output.ToString();
    }

    private static void ValidateAllowedKeys(Dictionary<string, string> values, string[] allowed, string section)
    {
        var set = new HashSet<string>(allowed, StringComparer.OrdinalIgnoreCase);
        var unsupported = values.Keys.FirstOrDefault(key => !set.Contains(key));
        if (unsupported is not null)
            throw new InvalidOperationException("WireGuard " + section + " contains an unsupported or unsafe setting: " + unsupported + ".");
    }

    private static void RequireKey(Dictionary<string, string> values, string key, string section)
    {
        if (!values.ContainsKey(key))
            throw new InvalidOperationException("WireGuard " + section + " is missing required " + key + ".");
    }

    private static void ValidateKey(string value, string label)
    {
        try
        {
            var decoded = Convert.FromBase64String(value);
            if (decoded.Length != 32 || Convert.ToBase64String(decoded) != value)
                throw new FormatException();
        }
        catch (FormatException)
        {
            throw new InvalidOperationException(label + " must be a valid 32-byte WireGuard key encoded as Base64.");
        }
    }

    private static void ValidateCidrs(string value, string label)
    {
        foreach (var item in value.Split(',').Select(part => part.Trim()))
        {
            var slash = item.LastIndexOf('/');
            if (slash <= 0 || !IPAddress.TryParse(item[..slash], out var address) ||
                !int.TryParse(item[(slash + 1)..], out var prefix) ||
                prefix < 0 || prefix > (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128))
                throw new InvalidOperationException(label + " contains an invalid IP network: " + item + ".");
        }
    }

    private static void ValidateEndpoint(string value)
    {
        string host, portText;
        if (value.StartsWith('['))
        {
            var close = value.IndexOf(']');
            if (close < 2 || close + 2 > value.Length || value[close + 1] != ':')
                throw new InvalidOperationException("WireGuard Endpoint must use a valid host:port value.");
            host = value[1..close];
            portText = value[(close + 2)..];
            if (!IPAddress.TryParse(host, out var ipv6) || ipv6.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
                throw new InvalidOperationException("WireGuard bracketed Endpoint hosts must be IPv6 addresses.");
        }
        else
        {
            var colon = value.LastIndexOf(':');
            if (colon <= 0 || value[..colon].Contains(':'))
                throw new InvalidOperationException("WireGuard IPv6 endpoints must use square brackets.");
            host = value[..colon];
            portText = value[(colon + 1)..];
            if (!IPAddress.TryParse(host, out _) && Uri.CheckHostName(host) != UriHostNameType.Dns)
                throw new InvalidOperationException("WireGuard Endpoint contains an invalid host name.");
        }
        if (!int.TryParse(portText, out var port) || port is < 1 or > 65535)
            throw new InvalidOperationException("WireGuard Endpoint port must be between 1 and 65535.");
    }

    private static void RestrictDirectoryAccess(string path) =>
        ApplyPrivateAcl(path, isDirectory: true);

    private static void RestrictFileAccess(string path) =>
        ApplyPrivateAcl(path, isDirectory: false);

    private static void ApplyPrivateAcl(string path, bool isDirectory)
    {
        var userSid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value
            ?? throw new InvalidOperationException("Windows could not identify the current user for the protected VPN profile.");
        var icacls = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "icacls.exe");
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = icacls,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        process.StartInfo.ArgumentList.Add(path);
        process.StartInfo.ArgumentList.Add("/inheritance:r");
        var inheritance = isDirectory ? "(OI)(CI)" : string.Empty;
        process.StartInfo.ArgumentList.Add("/grant:r");
        process.StartInfo.ArgumentList.Add("*" + userSid + ":" + inheritance + "F");
        process.StartInfo.ArgumentList.Add("/grant:r");
        process.StartInfo.ArgumentList.Add("*S-1-5-18:" + inheritance + "F"); // Local System runs the tunnel service.
        process.StartInfo.ArgumentList.Add("/grant:r");
        process.StartInfo.ArgumentList.Add("*S-1-5-32-544:" + inheritance + "F"); // Local Administrators can recover the profile.
        if (!process.Start()) throw new InvalidOperationException("Windows could not start icacls to protect the WireGuard private key.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(10000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("Windows did not finish applying the protected WireGuard profile permissions.");
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException("Windows could not restrict access to the WireGuard private key. " + (error + output).Trim());
    }

    private static string SafeProfileName(string value)
    {
        var name = Path.GetFileNameWithoutExtension(value ?? string.Empty).Trim();
        return string.IsNullOrWhiteSpace(name) ? "Imported WireGuard provider" : name[..Math.Min(name.Length, 100)];
    }

    private void PublishTelemetry()
    {
        long sequence, received, sent;
        lock (_gate) { sequence = ++_sequence; received = _received; sent = _sent; }
        TelemetryChanged?.Invoke(new OpenVpnManagementEvent(
            sequence, "bytecount", DateTime.UtcNow, "WireGuard peer transfer counters updated.",
            "WireGuard", received, sent));
    }

    private void Set(string status, string message)
    {
        lock (_gate) { _status = status; _message = message; }
        var snapshot = Snapshot();
        StatusChanged?.Invoke(snapshot.Status, snapshot.Message, snapshot.Connected);
    }

    private void ThrowIfDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(WireGuardTunnelEngine));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _monitor?.Cancel();
        _monitor?.Dispose();
        // Do not silently delete a configuration while Windows may still be using it.
        // Normal application shutdown invokes DisconnectAsync before Dispose.
    }
}
