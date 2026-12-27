using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LifeLink.Desktop;

namespace LifeLink.Desktop.Vpn;

internal sealed record WireGuardTransferEvent(
    long Sequence,
    string Kind,
    DateTime TimestampUtc,
    string Message,
    string State,
    long BytesReceived,
    long BytesSent);

/// <summary>
/// LifeLink control plane for provider-supplied WireGuard profiles. The official
/// signed WireGuard tunnel service provides the Windows WireGuardNT dataplane;
/// LifeLink owns import validation, key-file protection, endpoint pinning,
/// firewall policy, lifecycle, handshake state and telemetry. The vendor tray
/// manager is never launched.
/// </summary>
internal sealed class WireGuardTunnelEngine : IDisposable
{
    private const string TunnelName = "lifelink";
    private const string ServiceName = "WireGuardTunnel$" + TunnelName;
    private const int MaximumProfileBytes = 32 * 1024;
    private const int MaximumCommandOutputChars = 16 * 1024;

    private readonly string _root;
    private readonly string _configPath;
    private readonly WindowsVpnKillSwitch _killSwitch;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private CancellationTokenSource? _monitor;
    private Task? _monitorTask;
    private string _status = "disconnected";
    private string _message = "Import a WireGuard provider profile to connect.";
    private string _profileName = "";
    private bool _hasRecoveryState;
    private long _sequence;
    private long _received;
    private long _sent;
    private int _disposed;
    private long _connectStartedUnixSeconds;

    private sealed class WireGuardRecoveryRequiredException : Exception
    {
        public WireGuardRecoveryRequiredException(string message) : base(message) { }
    }

    public event Action<string, string, bool>? StatusChanged;
    public event Action<WireGuardTransferEvent>? TelemetryChanged;

    public WireGuardTunnelEngine(string appDataDirectory, WindowsVpnKillSwitch killSwitch)
    {
        ArgumentNullException.ThrowIfNull(killSwitch);
        _killSwitch = killSwitch;
        _root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LifeLink", "Vpn", "WireGuard");
        _configPath = Path.Combine(_root, TunnelName + ".conf");
    }

    public (string Status, string Message, bool Connected) Snapshot()
    {
        lock (_gate) return (_status, _message, _status == "connected");
    }

    public bool HasConnectionOrRecoveryState
    {
        get
        {
            lock (_gate)
                return _hasRecoveryState ||
                       _status is "connecting" or "connected" or "disconnecting" ||
                       File.Exists(_configPath) ||
                       string.Equals(_killSwitch.GetPersistedWireGuardTunnelName(), TunnelName, StringComparison.Ordinal);
        }
    }

    /// <summary>Detect an orphaned service or retained firewall lock at startup.</summary>
    public void DetectExistingTunnel()
    {
        try
        {
            var serviceExists = ServiceExistsSynchronously(TimeSpan.FromSeconds(5));
            var retainedLock = string.Equals(
                _killSwitch.GetPersistedWireGuardTunnelName(), TunnelName, StringComparison.Ordinal);
            var configExists = File.Exists(_configPath);
            if (serviceExists || retainedLock || configExists)
            {
                lock (_gate) _hasRecoveryState = true;
                Set("error",
                    "A previous LifeLink WireGuard tunnel or protected provider profile was found. Use Disconnect in this workspace to verify tunnel shutdown and remove its firewall lock safely.");
                StartupDiagnostics.Write("Detected a persisted LifeLink WireGuard service, profile or firewall lock. It requires explicit in-app recovery.");
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not inspect a previous LifeLink WireGuard tunnel during startup.", ex);
            lock (_gate) _hasRecoveryState = true;
            Set("error", "LifeLink could not verify the previous WireGuard tunnel state. Use Disconnect to attempt safe recovery.");
        }
    }

    public async Task ConnectProfileAsync(string configBase64, string profileName)
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        ParsedWireGuardProfile? parsed = null;
        byte[]? decodedBytes = null;
        byte[]? pinnedConfiguration = null;
        var profileWritten = false;
        var serviceInstallSucceeded = false;

        try
        {
            ThrowIfDisposed();
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("LifeLink WireGuard tunnel service support currently requires Windows 10 or later.");

            if (_killSwitch.IsActive &&
                !string.Equals(_killSwitch.GetPersistedWireGuardTunnelName(), TunnelName, StringComparison.Ordinal))
                throw new InvalidOperationException("Another LifeLink VPN provider owns the active firewall lock. Disconnect that tunnel before starting WireGuard.");

            if (_killSwitch.IsActive)
                throw new WireGuardRecoveryRequiredException("A previous LifeLink WireGuard firewall lock is active. Use Disconnect to verify tunnel shutdown and remove the existing policy before importing another provider.");

            try { decodedBytes = Convert.FromBase64String(configBase64); }
            catch (FormatException) { throw new InvalidOperationException("The selected WireGuard provider profile is not valid Base64."); }

            if (decodedBytes.Length is 0 or > MaximumProfileBytes)
                throw new InvalidOperationException("WireGuard profiles must be between 1 byte and 32 KiB.");

            string source;
            try { source = new UTF8Encoding(false, true).GetString(decodedBytes); }
            catch (DecoderFallbackException)
            {
                throw new InvalidOperationException("The WireGuard profile is not valid UTF-8.");
            }

            parsed = WireGuardProfileParser.Parse(source);
            var addresses = await Dns.GetHostAddressesAsync(parsed.EndpointHost).ConfigureAwait(false);
            if (addresses.Length == 0 ||
                addresses.Any(address => !VpnConnectorRegistry.IsSafePublicEndpoint(address.ToString(), parsed.EndpointPort)))
                throw new UnauthorizedAccessException("The WireGuard endpoint name resolved to a private, reserved or unsupported address.");

            var publicIpv4 = addresses.FirstOrDefault(address =>
                address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
            if (publicIpv4 is null)
                throw new NotSupportedException("LifeLink's initial WireGuard connector requires a public IPv4 endpoint so its firewall can pin the outer tunnel traffic.");

            // Pin the outer UDP peer to the validated public IPv4 result. The
            // WireGuard tunnel service will not perform a second DNS lookup.
            pinnedConfiguration = parsed.CreatePinnedConfiguration(publicIpv4);

            if (await ServiceExistsAsync().ConfigureAwait(false) || File.Exists(_configPath))
            {
                lock (_gate) _hasRecoveryState = true;
                throw new WireGuardRecoveryRequiredException("A previous LifeLink WireGuard tunnel service or protected profile already exists. It was left untouched; use Disconnect to recover it before importing another profile.");
            }

            // Only validated profiles may trigger a privileged runtime install.
            await Task.Run(WireGuardDependencyInstaller.EnsureInstalled).ConfigureAwait(false);
            var wireguard = FindWireGuardExecutable()
                ?? throw new FileNotFoundException(
                    "The signed WireGuard for Windows tunnel runtime could not be located after installation. Install LifeLink using the full Windows Setup/MSI package, then retry.");

            Set("connecting", "Preparing the protected WireGuard profile for " + SafeProfileName(profileName) + "…");
            Directory.CreateDirectory(_root);
            RestrictPathAccess(_root, isDirectory: true);
            if (File.Exists(_configPath))
                RestrictPathAccess(_configPath, isDirectory: false);

            // Create the OS firewall lock before a tunnel interface or route is
            // opened. The public peer IP is the only public IPv4 exception.
            await _killSwitch.EnableWireGuardAsync(publicIpv4.ToString(), TunnelName, CancellationToken.None).ConfigureAwait(false);
            lock (_gate)
            {
                _hasRecoveryState = true;
                _profileName = SafeProfileName(profileName);
            }

            await WriteProtectedProfileAsync(pinnedConfiguration).ConfigureAwait(false);
            profileWritten = true;

            // Recheck as close as possible to service creation; never take over
            // a tunnel another application created after the earlier validation.
            if (await ServiceExistsAsync().ConfigureAwait(false))
                throw new WireGuardRecoveryRequiredException("A WireGuard tunnel service appeared during setup. LifeLink left it untouched and retained its firewall lock; use Disconnect to recover safely.");

            _connectStartedUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            await RunElevatedAsync(wireguard, ["/installtunnelservice", _configPath], TimeSpan.FromSeconds(60)).ConfigureAwait(false);
            serviceInstallSucceeded = true;
            await WaitForServiceStateAsync(running: true, TimeSpan.FromSeconds(25)).ConfigureAwait(false);

            var wgPath = FindWgExecutable(wireguard);
            if (!File.Exists(wgPath))
                throw new FileNotFoundException("The official WireGuard command-line utility is missing from its installation folder.");

            Set("connecting", "WireGuard tunnel service is running. Waiting for an authenticated peer handshake and verified route…");
            lock (_gate)
            {
                _received = 0;
                _sent = 0;
                _monitor?.Cancel();
                _monitor?.Dispose();
                _monitor = new CancellationTokenSource();
                _monitorTask = MonitorAsync(wgPath, _monitor.Token, _profileName);
            }
        }
        catch (WireGuardRecoveryRequiredException ex)
        {
            lock (_gate) _hasRecoveryState = true;
            Set("error", ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            // Only remove files created by this attempt. A pre-existing service
            // or profile is never overwritten, deleted or disconnected here.
            try
            {
                var wireguard = FindWireGuardExecutable();
                var existingService = await ServiceExistsAsync().ConfigureAwait(false);
                if (existingService)
                {
                    if (!serviceInstallSucceeded || wireguard is null)
                        throw new IOException("A WireGuard service exists but LifeLink cannot prove that this connection attempt created it. Its profile and firewall lock were preserved.");
                    await RunElevatedAsync(wireguard, ["/uninstalltunnelservice", TunnelName], TimeSpan.FromSeconds(60)).ConfigureAwait(false);
                }

                if (serviceInstallSucceeded)
                    await WaitForServiceStateAsync(running: false, TimeSpan.FromSeconds(20)).ConfigureAwait(false);

                if (profileWritten && File.Exists(_configPath))
                    File.Delete(_configPath);

                var ourLockRemains = string.Equals(
                    _killSwitch.GetPersistedWireGuardTunnelName(), TunnelName, StringComparison.Ordinal);
                if (ourLockRemains && !await ServiceExistsAsync().ConfigureAwait(false))
                    await _killSwitch.DisableAsync(CancellationToken.None).ConfigureAwait(false);

                lock (_gate) _hasRecoveryState = _killSwitch.IsActive && _killSwitch.GetPersistedWireGuardTunnelName() == TunnelName;
            }
            catch (Exception cleanupError)
            {
                lock (_gate) _hasRecoveryState = true;
                throw new AggregateException(
                    "WireGuard setup failed and Windows cleanup could not be confirmed. The protected profile and firewall lock were retained; use Disconnect to retry safe recovery.",
                    ex, cleanupError);
            }

            Set("error", ex.Message);
            throw;
        }
        finally
        {
            if (decodedBytes is not null) CryptographicOperations.ZeroMemory(decodedBytes);
            if (pinnedConfiguration is not null) CryptographicOperations.ZeroMemory(pinnedConfiguration);
            parsed?.Dispose();
            _lifecycleGate.Release();
        }
    }

    public async Task DisconnectAsync()
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            var wireguard = FindWireGuardExecutable();
            var retainedLock = string.Equals(
                _killSwitch.GetPersistedWireGuardTunnelName(), TunnelName, StringComparison.Ordinal);
            var serviceExists = await ServiceExistsAsync().ConfigureAwait(false);

            if (serviceExists && !retainedLock)
                throw new UnauthorizedAccessException("A WireGuard tunnel service exists, but no matching LifeLink firewall marker proves ownership. The service was left untouched; restore its LifeLink protection marker or stop it manually before using Disconnect.");

            if (wireguard is null && (serviceExists || retainedLock || File.Exists(_configPath)))
                throw new FileNotFoundException("WireGuard is unavailable. LifeLink cannot safely remove its tunnel service, protected profile or firewall lock.");

            if (!serviceExists && !retainedLock && !File.Exists(_configPath))
            {
                lock (_gate) _hasRecoveryState = false;
                Set("disconnected", "No LifeLink WireGuard tunnel or recovery lock is active.");
                return;
            }

            Set("disconnecting", "LifeLink is verifying and stopping its WireGuard tunnel before removing the firewall lock…");
            await StopMonitorAsync().ConfigureAwait(false);

            if (wireguard is null)
                throw new FileNotFoundException("The WireGuard tunnel runtime is not available for safe recovery.");

            if (await ServiceExistsAsync().ConfigureAwait(false))
                await RunElevatedAsync(wireguard, ["/uninstalltunnelservice", TunnelName], TimeSpan.FromSeconds(60)).ConfigureAwait(false);

            await WaitForServiceStateAsync(running: false, TimeSpan.FromSeconds(25)).ConfigureAwait(false);

            if (File.Exists(_configPath))
                File.Delete(_configPath);
            if (Directory.Exists(_root) && !Directory.EnumerateFileSystemEntries(_root).Any())
                Directory.Delete(_root);

            if (_killSwitch.IsActive)
            {
                if (!retainedLock)
                    throw new IOException("A LifeLink firewall lock is active but does not identify this WireGuard tunnel. It was left unchanged.");
                await _killSwitch.DisableAsync(CancellationToken.None).ConfigureAwait(false);
            }

            lock (_gate) _hasRecoveryState = false;
            Set("disconnected", "WireGuard confirmed that its tunnel service stopped. The protected profile and firewall lock were removed.");
        }
        catch (Exception ex)
        {
            lock (_gate) _hasRecoveryState = true;
            Set("error", "LifeLink could not confirm WireGuard shutdown. The protected profile and firewall lock were retained. " + ex.Message);
            throw;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task MonitorAsync(string wgPath, CancellationToken token, string profileName)
    {
        var handshakeConfirmed = false;
        var handshakeTimeoutReported = false;
        var handshakeDeadline = DateTimeOffset.FromUnixTimeSeconds(_connectStartedUnixSeconds).AddSeconds(90);
        var routeFailures = 0;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                if (!await IsServiceRunningAsync().ConfigureAwait(false))
                {
                    Set("error", "The WireGuard tunnel service stopped unexpectedly. Its Windows firewall lock remains installed; use Disconnect for recovery.");
                    lock (_gate) _hasRecoveryState = true;
                    return;
                }

                if (!handshakeConfirmed && !handshakeTimeoutReported && DateTimeOffset.UtcNow >= handshakeDeadline)
                {
                    handshakeTimeoutReported = true;
                    Set("error", "WireGuard has not received a fresh authenticated peer handshake within 90 seconds. The firewall lock remains active. Check the provider endpoint/profile, or disconnect to try another profile.");
                }

                if (!await _killSwitch.VerifyProtectionAsync(token).ConfigureAwait(false))
                {
                    Set("error", "Windows no longer confirms every LifeLink firewall protection rule. The retained firewall policy was not removed; disconnect only after the tunnel is down.");
                    continue;
                }

                var routeVerified = await IsDefaultRouteOnTunnelAsync(token).ConfigureAwait(false);
                if (!routeVerified)
                {
                    routeFailures++;
                    if (routeFailures >= 2)
                    {
                        Set("error", "LifeLink detected that the WireGuard interface no longer owns the effective IPv4 default route. The firewall lock remains installed.");
                    }
                    continue;
                }
                routeFailures = 0;

                var latestHandshake = await ReadLatestHandshakeAsync(wgPath, token).ConfigureAwait(false);
                if (!handshakeConfirmed && latestHandshake >= _connectStartedUnixSeconds)
                {
                    handshakeConfirmed = true;
                    Set("connected", "WireGuard confirmed a fresh peer handshake and a verified IPv4 route for " + profileName + ". This validated single-peer /0 profile activates WireGuard for Windows' built-in tunnel kill switch; LifeLink's persistent outer-endpoint firewall lock is also active. LifeLink's additional firewall rules cover wired/wireless interfaces.");
                }

                var transfer = await ReadTransferAsync(wgPath, token).ConfigureAwait(false);
                if (transfer.HasValue)
                {
                    lock (_gate)
                    {
                        _received = transfer.Value.Received;
                        _sent = transfer.Value.Sent;
                    }
                    PublishTelemetry();
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            lock (_gate) _hasRecoveryState = true;
            Set("error", "WireGuard monitoring failed; the firewall lock remains installed. " + ex.Message);
        }
    }

    private async Task<bool> IsDefaultRouteOnTunnelAsync(CancellationToken token)
    {
        var script = "$ErrorActionPreference='Stop'; try { " +
            "$vpn=Get-NetIPInterface -InterfaceAlias '" + TunnelName + "' -AddressFamily IPv4 -ErrorAction Stop | Select-Object -First 1; " +
            "if($null -eq $vpn){exit 1}; " +
            "$routes=Get-NetRoute -DestinationPrefix '0.0.0.0/0' -AddressFamily IPv4 -ErrorAction Stop | " +
            "ForEach-Object { $iface=Get-NetIPInterface -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 -ErrorAction Stop; " +
            "if($null -ne $iface){ [pscustomobject]@{ InterfaceIndex=$_.InterfaceIndex; Metric=([int]$_.RouteMetric+[int]$iface.InterfaceMetric) } } }; " +
            "$best=$routes | Sort-Object Metric | Select-Object -First 1; " +
            "if($null -eq $best -or $best.InterfaceIndex -ne $vpn.InterfaceIndex){exit 1}; exit 0" +
            " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 2 }";
        var result = await RunPowerShellQueryAsync(script, token).ConfigureAwait(false);
        if (result.ExitCode == 2)
            throw new IOException("Windows could not verify the WireGuard default route. " + SafeOutput(result.Output));
        return result.ExitCode == 0;
    }

    private async Task<(long Received, long Sent)?> ReadTransferAsync(string wgPath, CancellationToken token)
    {
        var result = await RunAsync(wgPath, ["show", TunnelName, "transfer"], TimeSpan.FromSeconds(8), token, allowNonZero: true).ConfigureAwait(false);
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

    private async Task<long> ReadLatestHandshakeAsync(string wgPath, CancellationToken token)
    {
        var result = await RunAsync(wgPath, ["show", TunnelName, "latest-handshakes"], TimeSpan.FromSeconds(8), token, allowNonZero: true).ConfigureAwait(false);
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

    private async Task WaitForServiceStateAsync(bool running, TimeSpan timeout)
    {
        var started = DateTime.UtcNow;
        while (DateTime.UtcNow - started < timeout)
        {
            var state = await IsServiceRunningAsync().ConfigureAwait(false);
            var exists = await ServiceExistsAsync().ConfigureAwait(false);
            if (running ? state : !exists) return;
            await Task.Delay(250).ConfigureAwait(false);
        }
        throw new TimeoutException(running
            ? "Windows did not start the LifeLink WireGuard tunnel service."
            : "Windows still reports the LifeLink WireGuard tunnel service after removal.");
    }

    private async Task<bool> IsServiceRunningAsync()
    {
        var result = await RunAsync(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe"),
            ["query", ServiceName], TimeSpan.FromSeconds(8), CancellationToken.None, allowNonZero: true).ConfigureAwait(false);
        return result.ExitCode == 0 && result.Output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<bool> ServiceExistsAsync()
    {
        var result = await RunAsync(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe"),
            ["query", ServiceName], TimeSpan.FromSeconds(8), CancellationToken.None, allowNonZero: true).ConfigureAwait(false);
        if (result.ExitCode == 0) return true;
        // 1060 is the documented ERROR_SERVICE_DOES_NOT_EXIST result.
        if (result.Output.Contains("1060", StringComparison.OrdinalIgnoreCase) ||
            result.Output.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
            return false;
        throw new IOException("Windows could not verify whether the LifeLink WireGuard service exists. " + SafeOutput(result.Output));
    }

    private bool ServiceExistsSynchronously(TimeSpan timeout)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe"),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        process.StartInfo.ArgumentList.Add("query");
        process.StartInfo.ArgumentList.Add(ServiceName);
        if (!process.Start()) throw new IOException("Could not start the Windows service query.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        if (!process.WaitForExit((int)timeout.TotalMilliseconds))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("Windows did not return the WireGuard service state.");
        }
        if (process.ExitCode == 0) return true;
        if ((output + error).Contains("1060", StringComparison.OrdinalIgnoreCase) ||
            (output + error).Contains("does not exist", StringComparison.OrdinalIgnoreCase))
            return false;
        throw new IOException("Windows could not verify the WireGuard service state. " + SafeOutput(output + error));
    }

    private async Task WriteProtectedProfileAsync(byte[] bytes)
    {
        RestrictPathAccess(_root, isDirectory: true);
        if (File.Exists(_configPath))
            RestrictPathAccess(_configPath, isDirectory: false);

        await using (var stream = new FileStream(_configPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            await stream.WriteAsync(bytes).ConfigureAwait(false);

        RestrictPathAccess(_configPath, isDirectory: false);
    }

    private async Task StopMonitorAsync()
    {
        CancellationTokenSource? monitor;
        Task? task;
        lock (_gate)
        {
            monitor = _monitor;
            task = _monitorTask;
            _monitor = null;
            _monitorTask = null;
        }
        if (monitor is null) return;
        monitor.Cancel();
        if (task is not null)
        {
            try { await task.WaitAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false); }
            catch (TimeoutException) { }
            catch (OperationCanceledException) { }
        }
        monitor.Dispose();
    }

    private static async Task<(int ExitCode, string Output)> RunPowerShellQueryAsync(string script, CancellationToken token)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        return await RunAsync(
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            ["-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", encoded],
            TimeSpan.FromSeconds(12), token, allowNonZero: true).ConfigureAwait(false);
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(
        string executable, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken token, bool allowNonZero = false)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory
            }
        };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        try
        {
            if (!process.Start()) throw new IOException("Windows could not start " + Path.GetFileName(executable) + ".");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new IOException(Path.GetFileName(executable) + " could not start. " + ex.Message, ex);
        }

        var stdout = process.StandardOutput.ReadToEndAsync(token);
        var stderr = process.StandardError.ReadToEndAsync(token);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        cancellation.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(cancellation.Token).ConfigureAwait(false);
            var output = (await stdout.ConfigureAwait(false)) + Environment.NewLine + (await stderr.ConfigureAwait(false));
            if (!allowNonZero && process.ExitCode != 0)
                throw new IOException(Path.GetFileName(executable) + " failed (exit code " + process.ExitCode + "): " + SafeOutput(output));
            return (process.ExitCode, SafeOutput(output));
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            if (token.IsCancellationRequested) throw;
            throw new TimeoutException(Path.GetFileName(executable) + " did not finish within " + timeout.TotalSeconds + " seconds.");
        }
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
        }) ?? throw new IOException("Windows did not start the WireGuard tunnel service controller.");

        using var cancellation = new CancellationTokenSource(timeout);
        try { await process.WaitForExitAsync(cancellation.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("The WireGuard service controller did not finish within " + timeout.TotalSeconds + " seconds.");
        }
        if (process.ExitCode != 0)
            throw new IOException("WireGuard rejected the tunnel service operation (exit code " + process.ExitCode + ").");
    }

        private static string SafeOutput(string value)
    {
        var sanitized = Regex.Replace(
            value ?? string.Empty,
            @"(?im)((?:PrivateKey|PresharedKey)\s*=\s*)[^\r\n]+",
            "$1[redacted]");
        return sanitized.Length > MaximumCommandOutputChars
            ? sanitized[..MaximumCommandOutputChars] + " [truncated]"
            : sanitized.Trim();
    }

private static string QuoteArgument(string value) =>
        "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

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

    private static void RestrictPathAccess(string path, bool isDirectory)
    {
        var userSid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value
            ?? throw new IOException("Windows could not identify the current account for private-key access control.");
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "icacls.exe"),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        foreach (var argument in new[]
        {
            path,
            "/inheritance:r",
            "/grant:r", "*" + userSid + ":" + (isDirectory ? "(OI)(CI)" : "") + "F",
            "/grant:r", "*S-1-5-18:" + (isDirectory ? "(OI)(CI)" : "") + "F",
            "/grant:r", "*S-1-5-32-544:" + (isDirectory ? "(OI)(CI)" : "") + "F"
        }) process.StartInfo.ArgumentList.Add(argument);

        if (!process.Start()) throw new IOException("Windows could not start the WireGuard profile ACL helper.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(10000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("Windows did not finish protecting the WireGuard private-key file.");
        }
        if (process.ExitCode != 0)
            throw new IOException("Windows could not restrict access to the WireGuard private-key profile. " + SafeOutput(stdout + stderr));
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
        TelemetryChanged?.Invoke(new WireGuardTransferEvent(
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
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _monitor?.Cancel();
        _monitor?.Dispose();
        // Do not delete the protected profile or firewall lock while a tunnel
        // might still be running. The MainWindow close path disconnects first.
    }
}
