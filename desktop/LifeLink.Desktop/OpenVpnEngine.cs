using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace LifeLink.Desktop;

internal sealed record OpenVpnManagementEvent(long Sequence, string Kind, DateTime TimestampUtc, string Message, string State, long? BytesReceived, long? BytesSent);

internal sealed class OpenVpnEngine : IDisposable
{
    private readonly string _session;
    private readonly string _diagnosticsDirectory;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private Process? _process;
    private string? _managementPassword;
    private int _managementPort;
    private CancellationTokenSource? _monitor;
    private ManagementSession? _managementSession;
    private Task? _managementWatcher;
    private readonly Queue<OpenVpnManagementEvent> _managementHistory = new();
    private long _managementSequence;
     private string _status = "disconnected";
    private string _message = "VPN is disconnected.";

    public event Action<string, string, bool>? StatusChanged;
    public event Action<OpenVpnManagementEvent>? ManagementEventReceived;

    public OpenVpnEngine(string appDataDirectory)
    {
        _session = Path.Combine(appDataDirectory, "Vpn", "Session");
        _diagnosticsDirectory = Path.Combine(appDataDirectory, "Vpn", "Diagnostics");
    }

    public (string Status, string Message, bool Connected) Snapshot()
    {
        lock (_gate) return (_status, _message, _status == "connected");
    }

    public IReadOnlyList<OpenVpnManagementEvent> ManagementHistorySnapshot()
    {
        lock (_gate) return _managementHistory.ToArray();
    }

    public Task ConnectAsync(string ip, string configBase64, string country) =>
        ConnectCoreAsync(ip, configBase64, country, "vpn", "vpn");

    public Task ConnectProfileAsync(string configBase64, string profileName, string username, string password) =>
        ConnectProfileAsync(configBase64, profileName, username, password, null);

    public Task ConnectProfileAsync(string configBase64, string profileName, string username, string password, string? pinnedRemoteIp) =>
        ConnectCoreAsync(null, configBase64, profileName, username, password, pinnedRemoteIp);

    private async Task ConnectCoreAsync(string? selectedIp, string configBase64, string profileName, string username, string password, string? pinnedRemoteIp = null)
    {
        await _lifecycleGate.WaitAsync();
        Process? launchedChild = null;
        try
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("The native VPN engine currently supports Windows Desktop only.");
            if (selectedIp is not null)
            {
                if (!IPAddress.TryParse(selectedIp, out var selected) || !IsPublicIpv4(selected) ||
                    selected.AddressFamily != AddressFamily.InterNetwork ||
                    !string.Equals(selected.ToString(), selectedIp, StringComparison.Ordinal))
                    throw new InvalidOperationException("Invalid VPN relay address.");
            }
            else if (string.IsNullOrWhiteSpace(profileName) || profileName.Length > 120)
            {
                throw new InvalidOperationException("Choose a valid OpenVPN profile name.");
            }

            if (username.Length > 512 || password.Length > 512 ||
                username.Contains('\r') || username.Contains('\n') || username.Contains('\0') ||
                password.Contains('\r') || password.Contains('\n') || password.Contains('\0'))
                throw new InvalidOperationException("OpenVPN credentials contain unsupported characters or exceed the size limit.");

            var relayLabel = selectedIp ?? profileName.Trim();
            lock (_gate)
            {
                if (_process is { HasExited: false })
                    throw new InvalidOperationException("A VPN session is already running.");
                _status = "connecting";
                _message = selectedIp is null
                    ? "Preparing the OpenVPN profile " + relayLabel + "…"
                    : "Preparing the free " + profileName + " VPN relay…";
            }
            Publish();

            lock (_gate)
            {
                _process = null;
                _managementPassword = null;
                _managementPort = 0;
                _managementSession?.Dispose();
                _managementSession = null;
                _managementWatcher = null;
                _managementHistory.Clear();
                // Keep sequence IDs unique across relay reconnects during this engine lifetime.
                _monitor?.Cancel();
                _monitor?.Dispose();
                _monitor = null;
            }
            // The previous monitor may still be unwinding after cancellation.
            // Do not dispose its Process handle out from under that task.
            Cleanup();

            var exe = FindOpenVpn() ?? throw new FileNotFoundException(
                "OpenVPN Community is not installed. Install or repair the LifeLink-managed OpenVPN Community runtime.");
            var executableVersion = FileVersionInfo.GetVersionInfo(exe).ProductVersion
                ?? FileVersionInfo.GetVersionInfo(exe).FileVersion;
            if (!IsSupportedOpenVpnVersion(executableVersion))
                throw new InvalidOperationException(
                    "LifeLink VPN requires OpenVPN Community 2.7.10 or newer. Detected version: " +
                    (executableVersion ?? "unknown") + ". Repair OpenVPN through LifeLink's installer or update package.");
            byte[] decoded;
            try { decoded = Convert.FromBase64String(configBase64); }
            catch { throw new InvalidOperationException("The OpenVPN provider returned an invalid profile."); }
            if (decoded.Length == 0 || decoded.Length > 512 * 1024)
                throw new InvalidOperationException("The OpenVPN profile is empty or exceeds the 512 KiB safety limit.");

            string profile;
            try { profile = new UTF8Encoding(false, true).GetString(decoded); }
            catch (DecoderFallbackException)
            {
                throw new InvalidOperationException("The OpenVPN profile is not valid UTF-8.");
            }
            var config = selectedIp is null
                ? PrepareImportedProfile(profile, pinnedRemoteIp)
                : PrepareProfile(profile, selectedIp);

            var managementPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var managementPort = GetFreePort();
            var configPath = Path.Combine(_session, "lifelink.ovpn");
            var authPath = Path.Combine(_session, "auth.txt");
            var managementPath = Path.Combine(_session, "management.txt");
            var logPath = Path.Combine(_session, "openvpn.log");

            try
            {
                Directory.CreateDirectory(_session);
                RestrictSessionDirectory(_session);
                await File.WriteAllTextAsync(configPath, config, new UTF8Encoding(false));
                var useCredentials = !string.IsNullOrEmpty(username) || !string.IsNullOrEmpty(password);
                if (useCredentials)
                    await File.WriteAllTextAsync(authPath, username + Environment.NewLine + password + Environment.NewLine, new UTF8Encoding(false));
                await File.WriteAllTextAsync(managementPath, managementPassword + Environment.NewLine, new UTF8Encoding(false));

                var args = "--config " + Q(configPath);
                if (useCredentials) args += " --auth-user-pass " + Q(authPath);
                args += " --management 127.0.0.1 " + managementPort + " " + Q(managementPath) +
                        " --log " + Q(logPath) + " --verb 4 --auth-nocache";
                var statePath = Path.Combine(_session, "session.state");
                // Persist the authenticated management port before starting the
                // elevated process. If LifeLink exits in the narrow start window,
                // explicit recovery can still authenticate to and stop this exact
                // OpenVPN session without guessing from process names.
                await File.WriteAllTextAsync(statePath, "0" + Environment.NewLine + managementPort + Environment.NewLine, new UTF8Encoding(false));
                RestrictFileAccess(statePath);

                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Path.GetDirectoryName(exe)!
                };

                try
                {
                    launchedChild = Process.Start(psi) ?? throw new InvalidOperationException("Windows did not start OpenVPN.");
                    await File.WriteAllTextAsync(statePath, launchedChild.Id + Environment.NewLine + managementPort + Environment.NewLine, new UTF8Encoding(false));
                }
                catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
                {
                    throw new InvalidOperationException(
                        "Windows administrator approval is required to create the VPN tunnel. No VPN process was started.", ex);
                }

                CancellationToken token;
                lock (_gate)
                {
                    _process = launchedChild;
                    _managementPassword = managementPassword;
                    _managementPort = managementPort;
                    _monitor = new CancellationTokenSource();
                    token = _monitor.Token;
                    _status = "connecting";
                    _message = selectedIp is null
                        ? "Starting the OpenVPN tunnel to " + relayLabel + "…"
                        : "Starting the system VPN tunnel to the free " + profileName + " relay…";
                }
                // Start monitoring before publishing UI state so a WebView
                // notification failure can never leave an unobserved OpenVPN process.
                _ = WatchAsync(launchedChild, logPath, profileName, selectedIp ?? relayLabel, selectedIp is null, token);
                _managementWatcher = WatchManagementAsync(launchedChild, managementPort, managementPassword, token);
                Publish();
            }
            catch
            {
                bool processOwned;
                lock (_gate)
                {
                    processOwned = launchedChild is not null && ReferenceEquals(_process, launchedChild);
                    if (!processOwned)
                    {
                        _managementPassword = null;
                        _managementPort = 0;
                    }
                }
                if (launchedChild is not null && !processOwned)
                {
                    try { if (!launchedChild.HasExited) launchedChild.Kill(entireProcessTree: true); } catch { }
                    try { launchedChild.WaitForExit(5000); } catch { }
                }
                if (!processOwned) Cleanup();
                throw;
            }
        }
        catch (Exception ex)
        {
            Set("error", ex.Message);
            throw;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task DisconnectAsync()
    {
        await _lifecycleGate.WaitAsync();
        try
        {
            Process? child;
            string? password;
            int port;
            ManagementSession? session;
            Task? managementWatcher;
            lock (_gate)
            {
                child = _process;
                password = _managementPassword;
                port = _managementPort;
                session = _managementSession;
                managementWatcher = _managementWatcher;
            }

            if (child is null)
            {
                CloseManagementSession();
                lock (_gate) { _managementPassword = null; _managementPort = 0; _monitor?.Cancel(); }
                Cleanup();
                Set("disconnected", "VPN is disconnected.");
                return;
            }

            if (child.HasExited)
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_process, child)) _process = null;
                    _managementPassword = null;
                    _managementPort = 0;
                    _monitor?.Cancel();
                }
                CloseManagementSession();
                Cleanup();
                Set("disconnected", "OpenVPN had already exited; the VPN session has been cleared.");
                return;
            }

            Set("disconnecting", "Sending a shutdown command through LifeLink's authenticated OpenVPN management session…");
            Exception? controlError = null;
            try
            {
                if (string.IsNullOrEmpty(password))
                    throw new IOException("The OpenVPN control-channel credentials are unavailable.");

                if (session is not null)
                    await session.SendCommandAsync("signal SIGTERM", CancellationToken.None);
                else
                {
                    // Cancel and await the persistent reader before opening a
                    // one-shot control connection; OpenVPN permits only one
                    // management client at a time.
                    lock (_gate) _monitor?.Cancel();
                    await AwaitManagementWatcherAsync(managementWatcher);
                    await ManagementCommandAsync(port, password, "signal SIGTERM");
                }
            }
            catch (Exception ex)
            {
                controlError = ex;
                session?.Dispose();
                lock (_gate)
                {
                    if (ReferenceEquals(_managementSession, session)) _managementSession = null;
                    _monitor?.Cancel();
                }
                await AwaitManagementWatcherAsync(managementWatcher);
                try
                {
                    if (!child.HasExited && !string.IsNullOrEmpty(password))
                        await ManagementCommandAsync(port, password, "signal SIGTERM");
                }
                catch (Exception fallbackError)
                {
                    controlError = new AggregateException(ex, fallbackError);
                    try { if (!child.HasExited) child.Kill(entireProcessTree: true); } catch { }
                }
            }
            finally { lock (_gate) _monitor?.Cancel(); }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try { await child.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { if (!child.HasExited) child.Kill(entireProcessTree: true); } catch { }
                try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                catch
                {
                    Set("error", "OpenVPN did not confirm shutdown after a forced stop. The tunnel may still be active.");
                    throw new TimeoutException("OpenVPN shutdown timed out; the process may still be active.");
                }
            }

            lock (_gate)
            {
                if (ReferenceEquals(_process, child)) _process = null;
                _managementPassword = null;
                _managementPort = 0;
                _monitor?.Cancel();
            }
            await AwaitManagementWatcherAsync(managementWatcher);
            CloseManagementSession();
            Cleanup();
            Set("disconnected", controlError is null
                ? "VPN disconnected; OpenVPN confirmed that the tunnel process stopped."
                : "The management channel failed, so LifeLink used its verified process-stop fallback and confirmed that OpenVPN exited.");
        }
        finally { _lifecycleGate.Release(); }
    }

    private static string BuildConnectedStatusMessage(string providerName, bool importedProfile)
    {
        var destination = importedProfile
            ? "the " + providerName + " OpenVPN profile"
            : "the free " + providerName + " relay";
        return "OpenVPN is active and Windows confirms both system-wide VPN default routes through " + destination + ".";
    }

    private async Task WatchAsync(Process child, string logPath, string country, string relayIp, bool importedProfile, CancellationToken token)
    {
        var confirmed = false;
        var startedUtc = DateTime.UtcNow;
        var routeLossStartedUtc = DateTime.MinValue;
        // Public volunteer relays can be slow to complete TLS negotiation. The
        // previous 90-second hard cutoff killed otherwise progressing attempts.
        const int connectTimeoutSeconds = 240;
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (child.HasExited)
                {
                    var log = Read(logPath);
                    var exitCode = child.ExitCode;
                    var failureDiagnostics = confirmed ? null : SaveDiagnostics(
                        logPath, country, relayIp, startedUtc,
                        "OpenVPN exited before the tunnel was established.", exitCode);
                    lock (_gate)
                    {
                        if (!ReferenceEquals(_process, child)) return;
                        _process = null;
                        _managementPassword = null;
                        _managementPort = 0;
                    }
                    CloseManagementSession();
                    Cleanup();
                    Set(confirmed ? "disconnected" : "error",
                        confirmed
                            ? "VPN relay disconnected; OpenVPN exited (code " + exitCode + ")."
                            : "OpenVPN exited before establishing the VPN tunnel (code " + exitCode + "). " +
                              LastError(log, exitCode) + "\nFull diagnostics saved to: " + failureDiagnostics);
                    return;
                }

                var current = Read(logPath);
                var initialized = current.Contains("Initialization Sequence Completed", StringComparison.OrdinalIgnoreCase);
                var routesPresent = (initialized || confirmed) && HasTunnelDefaultRoutes();
                if (!confirmed && initialized && routesPresent)
                {
                    confirmed = true;
                    routeLossStartedUtc = DateTime.MinValue;
                    Set("connected", BuildConnectedStatusMessage(country, importedProfile));
                }
                else if (!confirmed && DateTime.UtcNow - startedUtc > TimeSpan.FromSeconds(connectTimeoutSeconds))
                {
                    var failureDiagnostics = SaveDiagnostics(
                        logPath, country, relayIp, startedUtc,
                        "Connection attempt exceeded the 240-second deadline.", null);
                    await StopFailedProcessAsync(child);
                    current = Read(logPath);
                    var detail = LastError(current, null);
                    failureDiagnostics = SaveDiagnostics(
                        logPath, country, relayIp, startedUtc,
                        "Connection attempt exceeded the 240-second deadline. " + detail, null);
                    var handshakeCompleted = current.Contains("Initialization Sequence Completed", StringComparison.OrdinalIgnoreCase);
                    lock (_gate)
                    {
                        if (!ReferenceEquals(_process, child)) return;
                        _process = null;
                        _managementPassword = null;
                        _managementPort = 0;
                    }
                    CloseManagementSession();
                    Cleanup();
                    Set("error",
                        (handshakeCompleted
                            ? "OpenVPN completed its connection handshake, but Windows did not confirm both VPN default routes within "
                            : "OpenVPN did not complete its connection handshake within ") +
                        connectTimeoutSeconds + " seconds. " + detail +
                        "\nFull diagnostics saved to: " + failureDiagnostics);
                    return;
                }
                else if (confirmed && !routesPresent)
                {
                    if (routeLossStartedUtc == DateTime.MinValue) routeLossStartedUtc = DateTime.UtcNow;
                    else if (DateTime.UtcNow - routeLossStartedUtc > TimeSpan.FromSeconds(15))
                    {
                        var routeDiagnostics = SaveDiagnostics(
                            logPath, country, relayIp, startedUtc,
                            "VPN routes disappeared after tunnel establishment.", null);
                        await StopFailedProcessAsync(child);
                        routeDiagnostics = SaveDiagnostics(
                            logPath, country, relayIp, startedUtc,
                            "VPN routes disappeared after tunnel establishment.", null);
                        lock (_gate)
                        {
                            if (!ReferenceEquals(_process, child)) return;
                            _process = null;
                            _managementPassword = null;
                            _managementPort = 0;
                        }
                        CloseManagementSession();
                        Cleanup();
                        Set("error", "The OpenVPN process is still running, but Windows no longer reports both VPN default routes. The tunnel is no longer considered safe. Full diagnostics saved to: " + routeDiagnostics);
                        return;
                    }
                }
                else if (routesPresent)
                {
                    routeLossStartedUtc = DateTime.MinValue;
                }

                await Task.Delay(1000, token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            // A monitor failure means tunnel state can no longer be trusted. Stop
            // OpenVPN before publishing an error so the user is not left routed
            // through an unobserved background process.
            var monitorDiagnostics = SaveDiagnostics(
                logPath, country, relayIp, startedUtc,
                "VPN monitor failed: " + ex.Message, null);
            try { await StopFailedProcessAsync(child); }
            catch (Exception stopError)
            {
                StartupDiagnostics.Write("Could not stop OpenVPN after a monitor failure.", stopError);
                monitorDiagnostics = SaveDiagnostics(
                    logPath, country, relayIp, startedUtc,
                    "VPN monitor failed: " + ex.Message + Environment.NewLine +
                    "OpenVPN shutdown could not be confirmed: " + stopError.Message, null);
                Set("error", "VPN monitoring failed and LifeLink could not confirm that OpenVPN stopped. The process may still be active; use Disconnect before trying another relay. " +
                    stopError.Message + "\nFull diagnostics saved to: " + monitorDiagnostics);
                return;
            }
            monitorDiagnostics = SaveDiagnostics(
                logPath, country, relayIp, startedUtc,
                "VPN monitor failed: " + ex.Message, null);
            lock (_gate)
            {
                if (!ReferenceEquals(_process, child)) return;
                _process = null;
                _managementPassword = null;
                _managementPort = 0;
            }
            CloseManagementSession();
            Cleanup();
            Set("error", "VPN monitoring failed; LifeLink stopped the OpenVPN process to avoid leaving an unverified tunnel. " +
                ex.Message + "\nFull diagnostics saved to: " + monitorDiagnostics);
        }
    }

    private static async Task AwaitManagementWatcherAsync(Task? watcher)
    {
        if (watcher is null) return;
        try { await watcher.WaitAsync(TimeSpan.FromSeconds(4)); }
        catch (TimeoutException ex) { StartupDiagnostics.Write("The OpenVPN management event reader did not stop promptly.", ex); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { StartupDiagnostics.Write("The OpenVPN management event reader ended with an error during shutdown.", ex); }
    }

    private async Task WatchManagementAsync(Process child, int port, string password, CancellationToken token)
    {
        while (!token.IsCancellationRequested && !child.HasExited)
        {
            ManagementSession? session = null;
            Task? readerTask = null;
            try
            {
                session = await ManagementSession.ConnectAsync(port, password, token);
                lock (_gate)
                {
                    if (!ReferenceEquals(_process, child) || token.IsCancellationRequested || child.HasExited)
                    {
                        session.Dispose();
                        return;
                    }
                    _managementSession = session;
                }

                RecordManagementEvent(new OpenVpnManagementEvent(
                    0, "connection", DateTime.UtcNow,
                    "Authenticated to the local OpenVPN management interface. This is the same OpenVPN process controlled by LifeLink.",
                    "Authenticated", null, null));

                readerTask = session.ReadNotificationsAsync(line =>
                {
                    var parsed = ParseManagementEvent(line);
                    if (parsed is not null) RecordManagementEvent(parsed);
                }, token);

                await session.SendCommandAsync("state on all", token);
                await session.SendCommandAsync("log on all", token);
                try
                {
                    await session.SendCommandAsync("bytecount 5", token);
                }
                catch (Exception ex)
                {
                    RecordManagementEvent(new OpenVpnManagementEvent(
                        0, "warning", DateTime.UtcNow,
                        "OpenVPN connected, but transfer-counter subscription was unavailable: " + SafeManagementError(ex.Message),
                        "Authenticated", null, null));
                }

                RecordManagementEvent(new OpenVpnManagementEvent(
                    0, "info", DateTime.UtcNow,
                    "Live OpenVPN state, log and transfer notifications are enabled.",
                    "Authenticated", null, null));

                await readerTask;
                if (!token.IsCancellationRequested && !child.HasExited)
                    throw new IOException("The OpenVPN management connection closed.");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested && !child.HasExited)
                {
                    RecordManagementEvent(new OpenVpnManagementEvent(
                        0, "warning", DateTime.UtcNow,
                        "The live OpenVPN management feed disconnected; LifeLink will reconnect. " + SafeManagementError(ex.Message),
                        "Reconnecting", null, null));
                }
            }
            finally
            {
                if (session is not null)
                {
                    session.Dispose();
                    lock (_gate)
                    {
                        if (ReferenceEquals(_managementSession, session))
                            _managementSession = null;
                    }
                    if (readerTask is not null)
                    {
                        try { await readerTask; } catch { }
                    }
                }
            }

            if (!token.IsCancellationRequested && !child.HasExited)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(2), token); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private static OpenVpnManagementEvent? ParseManagementEvent(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;

        if (line.StartsWith(">LOG:", StringComparison.OrdinalIgnoreCase))
        {
            var fields = line[5..].Split(',', 3);
            if (fields.Length < 3) return null;
            var flags = fields[1];
            var kind = flags.Contains('F') || flags.Contains('N') || flags.Contains('W') ? "warning" : "log";
            return new OpenVpnManagementEvent(0, kind, DateTime.UtcNow,
                SafeManagementMessage(fields[2]), "", null, null);
        }

        if (line.StartsWith(">STATE:", StringComparison.OrdinalIgnoreCase))
        {
            var fields = line[7..].Split(',');
            if (fields.Length < 2) return null;
            var state = fields[1].Trim();
            var detail = fields.Length > 2 ? SafeManagementMessage(fields[2]) : "";
            var endpointDetails = new List<string>();
            if (fields.Length > 3 && !string.IsNullOrWhiteSpace(fields[3]))
                endpointDetails.Add("tunnel " + fields[3].Trim());
            if (fields.Length > 4 && !string.IsNullOrWhiteSpace(fields[4]))
            {
                var remote = fields[4].Trim();
                if (fields.Length > 5 && !string.IsNullOrWhiteSpace(fields[5])) remote += ":" + fields[5].Trim();
                endpointDetails.Add("relay " + remote);
            }
            var address = endpointDetails.Count > 0 ? " · " + string.Join(" · ", endpointDetails) : "";
            var message = string.IsNullOrWhiteSpace(detail) ? state + address : state + " · " + detail + address;
            return new OpenVpnManagementEvent(0, "state", DateTime.UtcNow, message, state, null, null);
        }

        if (line.StartsWith(">BYTECOUNT:", StringComparison.OrdinalIgnoreCase))
        {
            var fields = line[11..].Split(',');
            // OpenVPN client notifications use >BYTECOUNT:BYTES_IN,BYTES_OUT.
            // Accept the timestamp-prefixed form as a forward-compatible variant.
            var offset = fields.Length == 3 ? 1 : 0;
            if ((fields.Length != 2 && fields.Length != 3) ||
                !long.TryParse(fields[offset], NumberStyles.Integer, CultureInfo.InvariantCulture, out var received) ||
                !long.TryParse(fields[offset + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sent))
                return null;
            return new OpenVpnManagementEvent(0, "bytecount", DateTime.UtcNow,
                "OpenVPN transfer counters updated.", "", received, sent);
        }

        if (line.StartsWith(">PASSWORD:", StringComparison.OrdinalIgnoreCase))
            return new OpenVpnManagementEvent(0, "warning", DateTime.UtcNow,
                "OpenVPN requested interactive credential input. LifeLink does not display or persist password prompts in the live console.",
                "", null, null);

        if (line.StartsWith(">FATAL:", StringComparison.OrdinalIgnoreCase))
            return new OpenVpnManagementEvent(0, "warning", DateTime.UtcNow,
                "OpenVPN reported a fatal engine event: " + SafeManagementMessage(line[7..]),
                "", null, null);

        if (line.StartsWith(">NEED-OK:", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith(">NEED-STR:", StringComparison.OrdinalIgnoreCase))
            return new OpenVpnManagementEvent(0, "warning", DateTime.UtcNow,
                "OpenVPN requested an interactive confirmation or text response. LifeLink withheld the prompt details from the live console.",
                "", null, null);

        if (line.StartsWith(">HOLD:", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith(">INFO:", StringComparison.OrdinalIgnoreCase))
        {
            var colon = line.IndexOf(':');
            var message = SafeManagementMessage(line[(colon + 1)..]);
            if (message.Contains("Management Interface", StringComparison.OrdinalIgnoreCase)) return null;
            return new OpenVpnManagementEvent(0, "info", DateTime.UtcNow, message, "", null, null);
        }

        return null;
    }

    private void RecordManagementEvent(OpenVpnManagementEvent entry)
    {
        OpenVpnManagementEvent stored;
        Action<OpenVpnManagementEvent>? handler;
        lock (_gate)
        {
            stored = entry with { Sequence = ++_managementSequence };
            _managementHistory.Enqueue(stored);
            while (_managementHistory.Count > 200) _managementHistory.Dequeue();
            handler = ManagementEventReceived;
        }

        try { handler?.Invoke(stored); }
        catch (Exception ex) { StartupDiagnostics.Write("Could not publish an OpenVPN management event.", ex); }
    }

    private static string SafeManagementMessage(string value)
    {
        var message = (value ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        if (message.Length == 0) return "(empty OpenVPN message)";
        if (System.Text.RegularExpressions.Regex.IsMatch(message,
            @"(?i)(password|passwd|auth-user-pass|username)\s*[:=]"))
            return "Sensitive OpenVPN authentication log entry withheld.";
        return message.Length > 1200 ? message[..1200] + "…" : message;
    }

    private static string SafeManagementError(string value)
    {
        var message = SafeManagementMessage(value);
        return message.Length > 400 ? message[..400] + "…" : message;
    }

    private void CloseManagementSession()
    {
        ManagementSession? session;
        lock (_gate)
        {
            session = _managementSession;
            _managementSession = null;
        }
        session?.Dispose();
    }

    private sealed class ManagementSession : IDisposable
    {
        private readonly TcpClient _client;
        private readonly StreamReader _reader;
        private readonly StreamWriter _writer;
        private readonly SemaphoreSlim _commandGate = new(1, 1);
        private readonly object _responseGate = new();
        private TaskCompletionSource<string>? _pendingResponse;
        private int _disposed;

        private ManagementSession(TcpClient client, StreamReader reader, StreamWriter writer)
        {
            _client = client;
            _reader = reader;
            _writer = writer;
        }

        public static async Task<ManagementSession> ConnectAsync(int port, string password, CancellationToken token)
        {
            var client = new TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port, token);
                var stream = client.GetStream();
                var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
                var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var prompt = await reader.ReadLineAsync(timeout.Token);
                if (prompt is null || !prompt.StartsWith("ENTER PASSWORD:", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("The local control port did not request the OpenVPN management password.");

                await writer.WriteLineAsync(("password \"" + password + "\"").AsMemory(), timeout.Token);
                var authenticated = false;
                for (var i = 0; i < 10; i++)
                {
                    var line = await reader.ReadLineAsync(timeout.Token);
                    if (line is null) break;
                    if (line.StartsWith("SUCCESS: password is correct", StringComparison.OrdinalIgnoreCase))
                    {
                        authenticated = true;
                        break;
                    }
                    if (line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase)) break;
                }
                if (!authenticated)
                    throw new UnauthorizedAccessException("Could not authenticate to the local OpenVPN control channel.");

                var bannerReceived = false;
                for (var i = 0; i < 10; i++)
                {
                    var line = await reader.ReadLineAsync(timeout.Token);
                    if (line is null) break;
                    if (line.StartsWith(">INFO:OpenVPN Management Interface", StringComparison.OrdinalIgnoreCase))
                    {
                        bannerReceived = true;
                        break;
                    }
                    if (line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase)) break;
                }
                if (!bannerReceived)
                    throw new IOException("The authenticated control service did not identify itself as the OpenVPN Management Interface.");

                return new ManagementSession(client, reader, writer);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        public async Task SendCommandAsync(string command, CancellationToken token)
        {
            await _commandGate.WaitAsync(token);
            try
            {
                if (Volatile.Read(ref _disposed) != 0)
                    throw new ObjectDisposedException(nameof(ManagementSession));

                var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (_responseGate) _pendingResponse = response;
                try
                {
                    await _writer.WriteLineAsync(command.AsMemory(), token);
                    var line = await response.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
                    if (line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("OpenVPN rejected management command '" + command + "': " + SafeManagementMessage(line));
                    if (!line.StartsWith("SUCCESS:", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("OpenVPN did not confirm management command '" + command + "': " + SafeManagementMessage(line));
                }
                finally
                {
                    lock (_responseGate)
                    {
                        if (ReferenceEquals(_pendingResponse, response)) _pendingResponse = null;
                    }
                }
            }
            finally { _commandGate.Release(); }
        }

        public async Task ReadNotificationsAsync(Action<string> onNotification, CancellationToken token)
        {
            while (!token.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
            {
                var line = await _reader.ReadLineAsync(token);
                if (line is null) throw new IOException("OpenVPN closed its management connection.");

                if (line.StartsWith("SUCCESS:", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
                {
                    TaskCompletionSource<string>? pending;
                    lock (_responseGate) pending = _pendingResponse;
                    if (pending is not null)
                    {
                        pending.TrySetResult(line);
                        continue;
                    }
                }

                onNotification(line);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { _client.Dispose(); } catch { }
            try { _reader.Dispose(); } catch { }
            try { _writer.Dispose(); } catch { }
        }
    }

    private async Task StopFailedProcessAsync(Process child)
    {
        await _lifecycleGate.WaitAsync();
        try
        {
            string? password;
            int port;
            ManagementSession? session;
            Task? managementWatcher;
            lock (_gate)
            {
                if (!ReferenceEquals(_process, child)) return;
                password = _managementPassword;
                port = _managementPort;
                session = _managementSession;
                managementWatcher = _managementWatcher;
            }
            if (child.HasExited) return;

            Exception? controlError = null;
            if (session is not null)
            {
                try
                {
                    // The persistent session remains usable even if the original
                    // password value has already been cleared from engine state.
                    await session.SendCommandAsync("signal SIGTERM", CancellationToken.None);
                }
                catch (Exception persistentError)
                {
                    controlError = persistentError;
                    session.Dispose();
                    lock (_gate)
                    {
                        if (ReferenceEquals(_managementSession, session)) _managementSession = null;
                        _monitor?.Cancel();
                    }
                    await AwaitManagementWatcherAsync(managementWatcher);
                    if (!string.IsNullOrEmpty(password))
                    {
                        try
                        {
                            if (!child.HasExited)
                                await ManagementCommandAsync(port, password, "signal SIGTERM");
                        }
                        catch (Exception fallbackError)
                        {
                            controlError = new AggregateException(persistentError, fallbackError);
                        }
                    }
                }
            }
            else
            {
                // The persistent client may be in the middle of connecting.
                // Stop and await it before using OpenVPN's single management slot.
                lock (_gate) _monitor?.Cancel();
                await AwaitManagementWatcherAsync(managementWatcher);
                if (string.IsNullOrEmpty(password))
                {
                    controlError = new IOException("OpenVPN control-channel credentials are unavailable.");
                }
                else
                {
                    try
                    {
                        if (!child.HasExited)
                            await ManagementCommandAsync(port, password, "signal SIGTERM");
                    }
                    catch (Exception ex) { controlError = ex; }
                }
            }

            if (!child.HasExited)
            {
                try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
                catch
                {
                    try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
                    catch (Exception killError)
                    {
                        throw new InvalidOperationException(
                            "LifeLink could not signal or force-stop OpenVPN. The VPN process may still be active.",
                            new AggregateException(controlError ?? new IOException("OpenVPN did not exit after SIGTERM."), killError));
                    }

                    try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                    catch (Exception waitError)
                    {
                        throw new TimeoutException(
                            "LifeLink could not confirm that OpenVPN stopped. The VPN process may still be active.",
                            new AggregateException(controlError ?? new IOException("OpenVPN did not exit after SIGTERM."), waitError));
                    }
                }
            }

            if (!child.HasExited)
                throw new TimeoutException("LifeLink could not confirm that OpenVPN stopped. The VPN process may still be active.");
        }
        finally { _lifecycleGate.Release(); }
    }

    private static string PrepareProfile(string profile, string selectedIp) =>
        PrepareProfileCore(profile, selectedIp);

    private static string PrepareImportedProfile(string profile, string? pinnedRemoteIp = null) =>
        PrepareProfileCore(profile, null, pinnedRemoteIp);

    private static string PrepareProfileCore(string profile, string? selectedIp, string? pinnedRemoteIp = null)
    {
        if (profile.Length > 512 * 1024) throw new InvalidOperationException("VPN profile is too large.");
        var blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "plugin", "script-security", "up", "down", "route-up", "route-pre-down",
            "ipchange", "tls-verify", "client-connect", "client-disconnect", "learn-address",
            "management", "config", "cd", "daemon", "service", "log", "log-append",
            "askpass", "auth-user-pass-verify",
            "writepid", "status", "pkcs11-provider"
        };
        var inlineBlocks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ca", "cert", "key", "tls-auth", "tls-crypt", "tls-crypt-v2",
            "dh", "extra-certs", "pkcs12", "secret", "crl-verify", "auth-user-pass"
        };
        var fileDirectives = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ca", "cert", "key", "tls-auth", "tls-crypt", "tls-crypt-v2",
            "dh", "extra-certs", "pkcs12", "secret", "crl-verify"
        };
        var output = new List<string>();
        var remoteSeen = false;
        string? legacyCipher = null;
        var compressionCompatibilityRequired = false;
        var allowCompressionSpecified = false;
        string? activeInlineBlock = null;
        var discardInlineBlock = false;

        foreach (var raw in profile.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();

            if (activeInlineBlock is not null)
            {
                if (!discardInlineBlock) output.Add(raw);
                if (line.StartsWith("</", StringComparison.Ordinal))
                {
                    var closingName = line.Length > 3 && line.EndsWith(">", StringComparison.Ordinal)
                        ? line[2..^1].Trim()
                        : string.Empty;
                    if (!string.Equals(closingName, activeInlineBlock, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("VPN profile contains a mismatched inline credential block.");
                    activeInlineBlock = null;
                    discardInlineBlock = false;
                }
                else if (line.StartsWith("<", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("VPN profile contains a nested inline credential block.");
                }
                continue;
            }

            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
            {
                output.Add(raw);
                continue;
            }

            if (line.StartsWith("</", StringComparison.Ordinal))
                throw new InvalidOperationException("VPN profile contains an unexpected inline-block closing tag.");

            if (line.StartsWith("<", StringComparison.Ordinal))
            {
                if (!line.EndsWith(">", StringComparison.Ordinal))
                    throw new InvalidOperationException("VPN profile contains an invalid inline credential block.");
                var blockName = line[1..^1].Trim();
                if (!inlineBlocks.Contains(blockName))
                    throw new InvalidOperationException("VPN profile contains an unsupported inline block: " + blockName);
                activeInlineBlock = blockName;
                discardInlineBlock = blockName.Equals("auth-user-pass", StringComparison.OrdinalIgnoreCase);
                if (!discardInlineBlock) output.Add(raw);
                continue;
            }

            if (line.StartsWith(">", StringComparison.Ordinal))
                throw new InvalidOperationException("VPN profile contains an unexpected inline-block delimiter.");

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            var directive = parts[0];

            if (directive.Equals("cipher", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length < 2)
                    throw new InvalidOperationException("The VPN profile contains a cipher directive without an algorithm.");
                legacyCipher = parts[1].Trim('"').ToUpperInvariant();
            }
            if (directive.Equals("comp-lzo", StringComparison.OrdinalIgnoreCase) ||
                directive.Equals("compress", StringComparison.OrdinalIgnoreCase))
                compressionCompatibilityRequired = true;
            if (directive.Equals("allow-compression", StringComparison.OrdinalIgnoreCase))
                allowCompressionSpecified = true;

            if (blocked.Contains(directive))
                throw new InvalidOperationException("VPN profile rejected unsafe directive: " + directive);

            if (directive.Equals("remote", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length < 2)
                    throw new InvalidOperationException("OpenVPN profile contains a remote directive without a server.");
                var remoteHost = parts[1].Trim('"');
                if (selectedIp is not null)
                {
                    if (!IPAddress.TryParse(remoteHost, out var remote) ||
                        !string.Equals(remote.ToString(), selectedIp, StringComparison.Ordinal))
                        throw new InvalidOperationException("VPN profile server does not match the selected relay.");
                }
                else if (!IsValidRemoteHost(remoteHost))
                {
                    throw new InvalidOperationException("OpenVPN profile contains an invalid or unsupported remote server address.");
                }
                if (pinnedRemoteIp is not null)
                {
                    if (!IPAddress.TryParse(pinnedRemoteIp, out var pinnedAddress) ||
                        !IsPublicIpv4(pinnedAddress) ||
                        pinnedAddress.AddressFamily != AddressFamily.InterNetwork)
                        throw new InvalidOperationException("LifeLink could not validate the pinned OpenVPN relay address.");
                    var remoteArguments = parts.Skip(2).ToArray();
                    var remoteSuffix = remoteArguments.Length == 1 &&
                        new[] { "udp", "udp4", "tcp", "tcp-client", "tcp4", "tcp4-client" }
                            .Contains(remoteArguments[0], StringComparer.OrdinalIgnoreCase)
                        ? " 1194 " + remoteArguments[0]
                        : remoteArguments.Length > 0 ? " " + string.Join(" ", remoteArguments) : "";
                    var remoteLine = "remote " + pinnedAddress + remoteSuffix;
                    output.Add(remoteLine);
                    remoteSeen = true;
                    continue;
                }
                remoteSeen = true;
            }

            if (directive.Equals("auth-user-pass", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length > 1)
                    throw new InvalidOperationException("OpenVPN profile references an external username/password file. Import a self-contained profile and enter credentials in LifeLink instead.");
                continue; // LifeLink supplies optional credentials through its private session file.
            }

            if (fileDirectives.Contains(directive))
                throw new InvalidOperationException("VPN profile references an external credential file that is not included in the selected relay profile: " + directive);

            output.Add(raw);
        }

        if (activeInlineBlock is not null)
            throw new InvalidOperationException("VPN profile contains an unterminated inline credential block: " + activeInlineBlock);
        if (!remoteSeen)
            throw new InvalidOperationException("VPN profile did not contain the selected server.");

        if (legacyCipher is not null)
        {
            var compatibleLegacyCiphers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "AES-128-CBC", "AES-256-CBC" };
            var defaultCiphers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "AES-128-GCM", "AES-256-GCM", "CHACHA20-POLY1305" };
            if (compatibleLegacyCiphers.Contains(legacyCipher))
            {
                var dataCipherIndex = output.FindLastIndex(x =>
                    x.TrimStart().StartsWith("data-ciphers ", StringComparison.OrdinalIgnoreCase));
                if (dataCipherIndex >= 0)
                {
                    var fields = output[dataCipherIndex].Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    var configured = fields.Length > 1 ? fields[1].Trim('"') : "DEFAULT";
                    var ciphers = configured.Split(':', StringSplitOptions.RemoveEmptyEntries).ToList();
                    if (!ciphers.Contains(legacyCipher, StringComparer.OrdinalIgnoreCase)) ciphers.Add(legacyCipher);
                    output[dataCipherIndex] = "data-ciphers " + string.Join(":", ciphers);
                }
                else
                {
                    // OpenVPN 2.7 no longer adds the legacy cipher value to
                    // its TLS data-cipher negotiation list automatically.
                    output.Add("data-ciphers DEFAULT:" + legacyCipher);
                }
            }
            else if (!defaultCiphers.Contains(legacyCipher))
            {
                throw new InvalidOperationException(
                    "The free relay requests an unsupported or insecure data-channel cipher: " + legacyCipher);
            }
        }

        if (!output.Any(x => x.TrimStart().StartsWith("redirect-gateway", StringComparison.OrdinalIgnoreCase)))
            output.Add("redirect-gateway def1");
        if (!output.Any(x => x.Trim().Equals("redirect-gateway ipv6", StringComparison.OrdinalIgnoreCase)))
            output.Add("redirect-gateway ipv6");
        if (!output.Any(x => x.Trim().Equals("block-ipv6", StringComparison.OrdinalIgnoreCase)))
            output.Add("block-ipv6");
        if (!output.Any(x => x.Trim().Equals("block-outside-dns", StringComparison.OrdinalIgnoreCase)))
            output.Add("block-outside-dns");
        if (!output.Any(x => x.Trim().Equals("auth-nocache", StringComparison.OrdinalIgnoreCase)))
            output.Add("auth-nocache");
        if (compressionCompatibilityRequired && !allowCompressionSpecified)
        {
            // Permit decompression from older VPN Gate relays, but never send
            // compressed traffic from the client (VORACLE mitigation).
            output.Add("allow-compression asym");
        }

        return string.Join(Environment.NewLine, output) + Environment.NewLine;
    }

    internal static (string Host, int Port) GetSingleImportedProfileEndpoint(string profile)
    {
        // Run the full importer policy before trusting the endpoint metadata.
        _ = PrepareImportedProfile(profile);
        var remotes = new List<(string Host, int Port)>();
        foreach (var raw in profile.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !parts[0].Equals("remote", StringComparison.OrdinalIgnoreCase)) continue;
            if (parts.Length is < 2 or > 4)
                throw new InvalidOperationException("LifeLink currently requires one simple OpenVPN remote endpoint.");
            var host = parts[1].Trim('"');
            var port = 1194;
            var supportedTransport = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "udp", "udp4", "tcp", "tcp-client", "tcp4", "tcp4-client"
            };
            if (parts.Length >= 3)
            {
                if (int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var parsedPort))
                {
                    port = parsedPort;
                    if (parts.Length == 4 && !supportedTransport.Contains(parts[3]))
                        throw new NotSupportedException("The OpenVPN remote endpoint uses an unsupported transport protocol.");
                }
                else if (parts.Length == 3 && supportedTransport.Contains(parts[2]))
                {
                    // OpenVPN permits a protocol token without an explicit port.
                    port = 1194;
                }
                else
                {
                    throw new InvalidOperationException("The OpenVPN remote endpoint contains an invalid port or transport protocol.");
                }
            }
            if (port is < 1 or > 65535 || !IsValidRemoteHost(host))
                throw new InvalidOperationException("The OpenVPN remote endpoint is invalid.");
            remotes.Add((host, port));
        }
        if (remotes.Count != 1)
            throw new NotSupportedException("LifeLink requires exactly one OpenVPN remote endpoint so the firewall can pin the outer tunnel safely.");
        return remotes[0];
    }

    internal static async Task DisconnectPersistedSessionAsync(string appDataDirectory)
    {
        if (!OperatingSystem.IsWindows()) return;
        var session = Path.Combine(appDataDirectory, "Vpn", "Session");
        if (!Directory.Exists(session)) return;
        var statePath = Path.Combine(session, "session.state");
        var managementPath = Path.Combine(session, "management.txt");
        if (!File.Exists(statePath) || !File.Exists(managementPath))
            throw new IOException("A previous OpenVPN session is incomplete. LifeLink retained its firewall lock because it cannot safely identify and stop the tunnel.");

        var state = await File.ReadAllLinesAsync(statePath).ConfigureAwait(false);
        if (state.Length < 2 ||
            !int.TryParse(state[0], NumberStyles.None, CultureInfo.InvariantCulture, out var processId) ||
            !int.TryParse(state[1], NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            processId < 0 || port is < 1 or > 65535)
            throw new IOException("The saved OpenVPN recovery metadata is invalid. The firewall lock remains active.");

        var password = (await File.ReadAllTextAsync(managementPath).ConfigureAwait(false))
            .Split(['\\r', '\\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(password))
            throw new IOException("The saved OpenVPN control credential is missing. The firewall lock remains active.");

        var processExists = false;
        if (processId > 0)
        {
            Process? candidate = null;
            try { candidate = Process.GetProcessById(processId); }
            catch (ArgumentException) { }
            if (candidate is not null)
            {
                using (candidate)
                {
                    if (!candidate.HasExited)
                    {
                        string executablePath;
                        try { executablePath = candidate.MainModule?.FileName ?? string.Empty; }
                        catch (Exception ex) { throw new IOException("LifeLink could not verify the saved OpenVPN process identity. The firewall lock remains active.", ex); }
                        var expectedPath = FindOpenVpn();
                        if (expectedPath is null || !string.Equals(Path.GetFullPath(executablePath), Path.GetFullPath(expectedPath), StringComparison.OrdinalIgnoreCase))
                            throw new IOException("The saved OpenVPN process identity no longer matches the installed runtime. The firewall lock remains active.");
                        processExists = true;
                    }
                }
            }
        }

        if (processId > 0 && !processExists)
        {
            // The persisted PID is absent or has exited; the process that owned
            // this authenticated session is gone, so its session files can be
            // removed without sending a command to a possibly unrelated process.
            try { Directory.Delete(session, recursive: true); }
            catch (Exception ex) { throw new IOException("The old OpenVPN process has exited, but LifeLink could not remove its protected session files. The firewall lock remains active.", ex); }
            return;
        }

        if (processId == 0)
        {
            // The app may have stopped between starting OpenVPN and recording
            // its PID. The saved management port is still sufficient to detect
            // the exact local control socket. A closed port means the process
            // never started or has already exited.
            try
            {
                using var probe = new TcpClient();
                await probe.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception)
            {
                try { Directory.Delete(session, recursive: true); }
                catch (Exception ex) { throw new IOException("The OpenVPN control socket is closed, but LifeLink could not remove its protected session files. The firewall lock remains active.", ex); }
                return;
            }
        }

        // Authentication to the per-session localhost management interface is
        // required before a running process can be asked to stop.
        try
        {
            await ManagementCommandAsync(port, password, "signal SIGTERM").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new IOException("LifeLink could not authenticate to the previous OpenVPN session. The firewall lock remains active.", ex);
        }

        if (processId > 0)
        {
            try
            {
                using var existing = Process.GetProcessById(processId);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                await existing.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (ArgumentException) { }
            catch (OperationCanceledException)
            {
                throw new TimeoutException("The previous OpenVPN process did not confirm shutdown. The firewall lock remains active.");
            }
        }
        else
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    using var probe = new TcpClient();
                    await probe.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
                    await Task.Delay(250).ConfigureAwait(false);
                }
                catch (Exception) { break; }
            }
            try
            {
                using var probe = new TcpClient();
                await probe.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
                throw new TimeoutException("The previous OpenVPN control port remains open after the shutdown request. The firewall lock remains active.");
            }
            catch (TimeoutException) { throw; }
            catch (Exception) { /* Closed control port confirms the session process has exited. */ }
        }

        try { Directory.Delete(session, recursive: true); }
        catch (Exception ex) { throw new IOException("The previous OpenVPN tunnel stopped, but LifeLink could not remove its protected session files. The firewall lock remains active.", ex); }
    }

    private static void RestrictSessionDirectory(string path)
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value
            ?? throw new UnauthorizedAccessException("LifeLink could not identify the current Windows user for OpenVPN session protection.");
        var icacls = Path.Combine(Environment.SystemDirectory, "icacls.exe");
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = icacls,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            }
        };
        process.StartInfo.ArgumentList.Add(path);
        process.StartInfo.ArgumentList.Add("/inheritance:r");
        process.StartInfo.ArgumentList.Add("/grant:r");
        process.StartInfo.ArgumentList.Add("*" + sid + ":(OI)(CI)F");
        process.StartInfo.ArgumentList.Add("*S-1-5-18:(OI)(CI)F");
        process.StartInfo.ArgumentList.Add("*S-1-5-32-544:(OI)(CI)F");
        if (!process.Start()) throw new IOException("Windows could not start the OpenVPN session ACL helper.");
        if (!process.WaitForExit(10000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("Windows did not finish securing the OpenVPN session directory.");
        }
        if (process.ExitCode != 0)
            throw new UnauthorizedAccessException("Windows could not restrict access to the OpenVPN configuration and control credentials. " +
                (process.StandardError.ReadToEnd() + process.StandardOutput.ReadToEnd()).Trim());
    }

    private static void RestrictFileAccess(string path)
    {
        // The file inherits the protected session-directory ACL. Reapply the
        // ACL explicitly to protect against files moved into the directory.
        RestrictSessionDirectory(Path.GetDirectoryName(path)!);
    }

    private static bool IsValidRemoteHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253 ||
            host.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            return false;
        if (IPAddress.TryParse(host, out _)) return true;
        if (Uri.CheckHostName(host) != UriHostNameType.Dns) return false;
        return System.Text.RegularExpressions.Regex.IsMatch(
            host.TrimEnd('.'),
            @"^(?=.{1,253}$)(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)(?:\.(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?))*$");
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
            var outputTask = route.StandardOutput.ReadToEndAsync();
            var errorTask = route.StandardError.ReadToEndAsync();
            if (!route.WaitForExit(5000))
            {
                try { route.Kill(entireProcessTree: true); } catch { }
                try { route.WaitForExit(2000); } catch { }
                return false;
            }
            var output = outputTask.GetAwaiter().GetResult();
            _ = errorTask.GetAwaiter().GetResult();
            return route.ExitCode == 0 && HasSplitDefaultRoutes(output);
        }
        catch { return false; }
    }

    private static bool HasSplitDefaultRoutes(string output)
    {
        var firstRoutes = System.Text.RegularExpressions.Regex.Matches(
                output, @"(?m)^\s*0\.0\.0\.0\s+128\.0\.0\.0\s+(\S+)\s+(\S+)")
            .Cast<System.Text.RegularExpressions.Match>()
            .Select(match => (Gateway: match.Groups[1].Value, Interface: match.Groups[2].Value))
            .ToArray();
        var secondRoutes = System.Text.RegularExpressions.Regex.Matches(
                output, @"(?m)^\s*128\.0\.0\.0\s+128\.0\.0\.0\s+(\S+)\s+(\S+)")
            .Cast<System.Text.RegularExpressions.Match>()
            .Select(match => (Gateway: match.Groups[1].Value, Interface: match.Groups[2].Value))
            .ToArray();

        return firstRoutes.Any(first => secondRoutes.Any(second =>
            string.Equals(first.Gateway, second.Gateway, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(first.Interface, second.Interface, StringComparison.OrdinalIgnoreCase)));
    }

    private static string? FindOpenVpn()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var candidates = RuntimeInformation.ProcessArchitecture == Architecture.X86
            ? new List<string>
            {
                Path.Combine(programFilesX86, "OpenVPN", "bin", "openvpn.exe"),
                Path.Combine(programFiles, "OpenVPN", "bin", "openvpn.exe")
            }
            : new List<string>
            {
                Path.Combine(programFiles, "OpenVPN", "bin", "openvpn.exe"),
                Path.Combine(programFilesX86, "OpenVPN", "bin", "openvpn.exe")
            };

        // MSI install locations can differ on ARM64 and on machines with a
        // customised Program Files directory. Check machine-wide installer
        // registration as well as the standard paths.
        var registryKeys = RuntimeInformation.ProcessArchitecture == Architecture.X86
            ? new[] { @"SOFTWARE\WOW6432Node\OpenVPN", @"SOFTWARE\OpenVPN" }
            : new[] { @"SOFTWARE\OpenVPN", @"SOFTWARE\WOW6432Node\OpenVPN" };
        foreach (var keyPath in registryKeys)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(keyPath, writable: false);
                var installLocation = key?.GetValue("InstallLocation") as string;
                if (!string.IsNullOrWhiteSpace(installLocation))
                {
                    candidates.Add(Path.Combine(installLocation, "bin", "openvpn.exe"));
                    candidates.Add(Path.Combine(installLocation, "openvpn.exe"));
                }
            }
            catch { }
        }

        return candidates
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(File.Exists);
    }
    private static bool IsPublicIpv4(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var bytes = address.GetAddressBytes();
        var a = bytes[0];
        var b = bytes[1];
        var c = bytes[2];
        if (a == 0 || a == 10 || a == 127 || a >= 224) return false;
        if (a == 100 && b >= 64 && b <= 127) return false;
        if (a == 169 && b == 254) return false;
        if (a == 172 && b >= 16 && b <= 31) return false;
        if (a == 192 && (b == 0 || b == 168)) return false;
        if (a == 192 && b == 88 && c == 99) return false;
        if (a == 198 && (b == 18 || b == 19 || (b == 51 && c == 100))) return false;
        if (a == 203 && b == 0 && c == 113) return false;
        return true;
    }

    private static bool IsSupportedOpenVpnVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var match = System.Text.RegularExpressions.Regex.Match(value, @"\d+\.\d+\.\d+");
        return match.Success && Version.TryParse(match.Value, out var version) &&
               version >= new Version(2, 7, 10);
    }

    private static int GetFreePort() { using var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); return ((IPEndPoint)l.LocalEndpoint).Port; }
    private static string Q(string s) => "\"" + s.Replace("\"", "\\\"") + "\"";
    private static string Read(string p) { try { return File.Exists(p) ? File.ReadAllText(p) : ""; } catch { return ""; } }
    private string SaveDiagnostics(
        string logPath, string country, string relayIp, DateTime startedUtc, string reason, int? exitCode)
    {
        Directory.CreateDirectory(_diagnosticsDirectory);
        var logLines = Read(logPath).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var tail = logLines.TakeLast(240);
        var path = Path.Combine(_diagnosticsDirectory, "last-attempt.txt");
        var content = new StringBuilder()
            .AppendLine("LifeLink OpenVPN connection diagnostics")
            .AppendLine("Timestamp (UTC): " + DateTime.UtcNow.ToString("O"))
            .AppendLine("Relay: " + country + " (" + relayIp + ")")
            .AppendLine("Elapsed: " + (DateTime.UtcNow - startedUtc).ToString())
            .AppendLine("Exit code: " + (exitCode?.ToString() ?? "(not exited)"))
            .AppendLine("Failure: " + reason)
            .AppendLine()
            .AppendLine("OpenVPN log (last 240 lines):")
            .AppendLine(string.Join(Environment.NewLine, tail))
            .ToString();
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    private static string LastError(string log, int? exitCode = null)
    {
        var lines = log.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToArray();
        var relevant = lines.Where(line =>
                line.Contains("ERROR", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("AUTH_FAILED", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Options error", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("TLS", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("VERIFY", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Inactivity timeout", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Connection timed out", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Connection reset", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Initialization Sequence Completed", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("PUSH_REPLY", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Exiting", StringComparison.OrdinalIgnoreCase))
            .TakeLast(16)
            .ToArray();
        if (relevant.Length == 0) relevant = lines.TakeLast(12).ToArray();
        if (relevant.Length > 0) return "OpenVPN detail:\n" + string.Join("\n", relevant);
        return exitCode.HasValue
            ? "OpenVPN exited with code " + exitCode.Value + " without writing a log. Check the OpenVPN driver and Windows event logs."
            : "OpenVPN did not write a log. Check the OpenVPN driver and Windows event logs.";
    }

    internal static async Task ManagementCommandAsync(int port, string password, string command)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromSeconds(5));
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var passwordPrompt = await reader.ReadLineAsync(timeout.Token);
        if (passwordPrompt is null || !passwordPrompt.StartsWith("ENTER PASSWORD:", StringComparison.OrdinalIgnoreCase))
            throw new IOException("The local control port did not request the OpenVPN management password.");

        await writer.WriteLineAsync("password \"" + password + "\"");
        var authenticated = false;
        for (var i = 0; i < 10; i++)
        {
            var line = await reader.ReadLineAsync(timeout.Token);
            if (line is null) break;
            if (line.StartsWith("SUCCESS: password is correct", StringComparison.OrdinalIgnoreCase))
            {
                authenticated = true;
                break;
            }
            if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
                break;
        }
        if (!authenticated)
            throw new UnauthorizedAccessException("Could not authenticate to the local OpenVPN control channel.");

        // OpenVPN sends its version banner after successful password verification.
        var banner = await reader.ReadLineAsync(timeout.Token);
        if (banner is null || !banner.StartsWith(">INFO:OpenVPN Management Interface", StringComparison.OrdinalIgnoreCase))
            throw new IOException("The authenticated control service did not identify itself as the OpenVPN Management Interface.");

        await writer.WriteLineAsync(command);
        var response = await reader.ReadLineAsync(timeout.Token);
        if (response is null || !response.StartsWith("SUCCESS:", StringComparison.OrdinalIgnoreCase))
            throw new IOException("OpenVPN did not confirm the management command: " + (response ?? "control channel closed."));
    }

    private void Set(string status, string message) { lock (_gate) { _status = status; _message = message; } Publish(); }
    private void Publish() { var s = Snapshot(); StatusChanged?.Invoke(s.Status, s.Message, s.Connected); }
    private void Cleanup() { try { if (Directory.Exists(_session)) Directory.Delete(_session, true); } catch { } }
    public void Dispose()
    {
        Process? child;
        lock (_gate)
        {
            _monitor?.Cancel();
            _monitor?.Dispose();
            _monitor = null;
            _managementSession?.Dispose();
            _managementSession = null;
            child = _process;
            _process = null;
            _managementPassword = null;
            _managementPort = 0;
        }

        // Normal window shutdown performs an authenticated DisconnectAsync first.
        // This is the last-resort cleanup path for abnormal disposal.
        try
        {
            if (child is { HasExited: false })
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit(5000);
            }
        }
        catch (Exception ex) { StartupDiagnostics.Write("OpenVPN emergency cleanup failed.", ex); }
        finally
        {
            var stopped = child is null;
            try { stopped = stopped || child!.HasExited; } catch { }
            if (stopped) Cleanup();
            else StartupDiagnostics.Write("OpenVPN remained active after emergency cleanup; preserving its session files.");
            try { child?.Dispose(); } catch { }
        }
    }
}
