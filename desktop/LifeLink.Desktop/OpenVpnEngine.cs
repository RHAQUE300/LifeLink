using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace LifeLink.Desktop;

internal sealed class OpenVpnEngine : IDisposable
{
    private readonly string _session;
    private readonly object _gate = new();
    private Process? _process;
    private string? _managementPassword;
    private int _managementPort;
    private CancellationTokenSource? _monitor;
    private string _status = "disconnected";
    private string _message = "VPN is disconnected.";

    public event Action<string, string, bool>? StatusChanged;

    public OpenVpnEngine(string appDataDirectory)
    {
        _session = Path.Combine(appDataDirectory, "Vpn", "Session");
        Directory.CreateDirectory(_session);
    }

    public (string Status, string Message, bool Connected) Snapshot()
    {
        lock (_gate) return (_status, _message, _status == "connected");
    }

    public async Task ConnectAsync(string ip, string configBase64, string country)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The native VPN engine currently supports Windows Desktop only.");
        if (!IPAddress.TryParse(ip, out var selected) || selected.AddressFamily != AddressFamily.InterNetwork)
            throw new InvalidOperationException("Invalid VPN relay address.");
        lock (_gate) if (_process is { HasExited: false }) throw new InvalidOperationException("A VPN session is already running.");

        var exe = FindOpenVpn() ?? throw new FileNotFoundException("OpenVPN Community is not installed. Install the official Windows OpenVPN Community client and restart LifeLink.");
        byte[] decoded;
        try { decoded = Convert.FromBase64String(configBase64); }
        catch { throw new InvalidOperationException("The free relay returned an invalid OpenVPN profile."); }
        var profile = new UTF8Encoding(false, true).GetString(decoded);
        var config = PrepareProfile(profile, selected.ToString());

        Directory.CreateDirectory(_session);
        var configPath = Path.Combine(_session, "lifelink.ovpn");
        var authPath = Path.Combine(_session, "auth.txt");
        var managementPath = Path.Combine(_session, "management.txt");
        var logPath = Path.Combine(_session, "openvpn.log");
        _managementPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _managementPort = GetFreePort();
        await File.WriteAllTextAsync(configPath, config, new UTF8Encoding(false));
        await File.WriteAllTextAsync(authPath, "vpn\nvpn\n", new UTF8Encoding(false));
        await File.WriteAllTextAsync(managementPath, _managementPassword + Environment.NewLine, new UTF8Encoding(false));

        var args = "--config " + Q(configPath) + " --auth-user-pass " + Q(authPath) +
                   " --management 127.0.0.1 " + _managementPort + " " + Q(managementPath) +
                   " --log " + Q(logPath) + " --verb 3 --auth-nocache";
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(exe)!
        };

        Process child;
        try { child = Process.Start(psi) ?? throw new InvalidOperationException("Windows did not start OpenVPN."); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Set("error", "Administrator approval was cancelled. No VPN tunnel was started.");
            throw new InvalidOperationException("Windows administrator approval is required to create the VPN tunnel.");
        }

        CancellationToken token;
        lock (_gate)
        {
            _process = child;
            _monitor?.Cancel();
            _monitor = new CancellationTokenSource();
            token = _monitor.Token;
            _status = "connecting";
            _message = "Starting the system VPN tunnel to the free " + country + " relay…";
        }
        Publish();
        _ = WatchAsync(child, logPath, country, token);
    }

    public async Task DisconnectAsync()
    {
        Process? child;
        string? password;
        int port;
        lock (_gate) { child = _process; password = _managementPassword; port = _managementPort; }
        if (child is null || child.HasExited) { Set("disconnected", "VPN is disconnected."); return; }
        if (string.IsNullOrEmpty(password)) throw new InvalidOperationException("The VPN control channel is unavailable; connection state is not safe to assume.");
        await ManagementCommandAsync(port, password, "signal SIGTERM");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await child.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { Set("error", "OpenVPN did not confirm shutdown. The tunnel may still be active."); throw new TimeoutException("OpenVPN shutdown timed out."); }
        lock (_gate) { _monitor?.Cancel(); _process?.Dispose(); _process = null; _managementPassword = null; }
        Cleanup();
        Set("disconnected", "VPN disconnected; OpenVPN confirmed that the tunnel process stopped.");
    }

    private async Task WatchAsync(Process child, string logPath, string country, CancellationToken token)
    {
        var confirmed = false;
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (child.HasExited)
                {
                    var log = Read(logPath);
                    lock (_gate) { if (!ReferenceEquals(_process, child)) return; _process = null; _managementPassword = null; }
                    Cleanup();
                    Set("disconnected", confirmed ? "VPN relay disconnected; no active tunnel is reported." : "VPN connection failed before the tunnel was established. " + LastError(log));
                    return;
                }
                var current = Read(logPath);
                if (!confirmed && current.Contains("Initialization Sequence Completed", StringComparison.OrdinalIgnoreCase) && HasTunnelDefaultRoutes())
                {
                    confirmed = true;
                    Set("connected", "OpenVPN is active and Windows confirms both system-wide VPN default routes through the free " + country + " relay.");
                }
                await Task.Delay(1000, token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Set("error", "VPN monitor error: " + ex.Message); }
    }

    private static string PrepareProfile(string profile, string selectedIp)
    {
        if (profile.Length > 512 * 1024) throw new InvalidOperationException("VPN profile is too large.");
        var blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "plugin", "script-security", "up", "down", "route-up", "route-pre-down", "ipchange", "tls-verify", "client-connect", "client-disconnect", "learn-address", "management", "config", "cd", "daemon", "service", "log", "log-append", "writepid", "status", "pkcs11-provider" };
        var output = new List<string>();
        var remoteSeen = false;
        foreach (var raw in profile.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';') || line.StartsWith('<') || line.StartsWith('>')) { output.Add(raw); continue; }
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            if (blocked.Contains(parts[0])) throw new InvalidOperationException("VPN profile rejected unsafe directive: " + parts[0]);
            if (parts[0].Equals("remote", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length < 2 || !IPAddress.TryParse(parts[1], out var remote) || remote.ToString() != selectedIp)
                    throw new InvalidOperationException("VPN profile server does not match the selected relay.");
                remoteSeen = true;
            }
            if (parts[0].Equals("auth-user-pass", StringComparison.OrdinalIgnoreCase)) continue;
            output.Add(raw);
        }
        if (!remoteSeen) throw new InvalidOperationException("VPN profile did not contain the selected server.");
        output.Add("auth-user-pass");
        if (!output.Any(x => x.TrimStart().StartsWith("redirect-gateway def1", StringComparison.OrdinalIgnoreCase))) output.Add("redirect-gateway def1");
        if (!output.Any(x => x.Trim().Equals("redirect-gateway ipv6", StringComparison.OrdinalIgnoreCase))) output.Add("redirect-gateway ipv6");
        if (!output.Any(x => x.Trim().Equals("block-ipv6", StringComparison.OrdinalIgnoreCase))) output.Add("block-ipv6");
        if (!output.Any(x => x.Trim().Equals("block-outside-dns", StringComparison.OrdinalIgnoreCase))) output.Add("block-outside-dns");
        output.Add("auth-nocache");
        return string.Join(Environment.NewLine, output) + Environment.NewLine;
    }

    private static bool HasTunnelDefaultRoutes()
    {
        try
        {
            using var route = new Process
            {
                StartInfo = new ProcessStartInfo("route.exe", "print -4")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            route.Start();
            var output = route.StandardOutput.ReadToEnd();
            if (!route.WaitForExit(5000)) { try { route.Kill(true); } catch { } return false; }
            return route.ExitCode == 0 &&
                   System.Text.RegularExpressions.Regex.IsMatch(output, @"(?m)^\s*0\.0\.0\.0\s+128\.0\.0\.0\s+\S+") &&
                   System.Text.RegularExpressions.Regex.IsMatch(output, @"(?m)^\s*128\.0\.0\.0\s+128\.0\.0\.0\s+\S+");
        }
        catch { return false; }
    }

    private static string? FindOpenVpn()
    {
        var paths = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenVPN", "bin", "openvpn.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "OpenVPN", "bin", "openvpn.exe")
        };
        return paths.FirstOrDefault(File.Exists);
    }
    private static int GetFreePort() { using var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); return ((IPEndPoint)l.LocalEndpoint).Port; }
    private static string Q(string s) => "\"" + s.Replace("\"", "\\\"") + "\"";
    private static string Read(string p) { try { return File.Exists(p) ? File.ReadAllText(p) : ""; } catch { return ""; } }
    private static string LastError(string log) => log.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault(x => x.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || x.Contains("failed", StringComparison.OrdinalIgnoreCase) || x.Contains("AUTH_FAILED", StringComparison.OrdinalIgnoreCase))?.Trim() ?? "";

    private static async Task ManagementCommandAsync(int port, string password, string command)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromSeconds(5));
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        if (await reader.ReadLineAsync(timeout.Token) is null) throw new IOException("OpenVPN control channel closed.");
        await writer.WriteLineAsync("password \"" + password + "\"");
        var ok = false;
        for (var i = 0; i < 10; i++)
        {
            var line = await reader.ReadLineAsync(timeout.Token);
            if (line is null) break;
            if (line.Contains("SUCCESS", StringComparison.OrdinalIgnoreCase)) { ok = true; break; }
            if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase)) break;
        }
        if (!ok) throw new UnauthorizedAccessException("Could not authenticate to the local OpenVPN control channel.");
        await writer.WriteLineAsync(command);
        _ = await reader.ReadLineAsync(timeout.Token);
    }

    private void Set(string status, string message) { lock (_gate) { _status = status; _message = message; } Publish(); }
    private void Publish() { var s = Snapshot(); StatusChanged?.Invoke(s.Status, s.Message, s.Connected); }
    private void Cleanup() { try { if (Directory.Exists(_session)) Directory.Delete(_session, true); } catch { } }
    public void Dispose() { _monitor?.Cancel(); _monitor?.Dispose(); _process?.Dispose(); }
}
