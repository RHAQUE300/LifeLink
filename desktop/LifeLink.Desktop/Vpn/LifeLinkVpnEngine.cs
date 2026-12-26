using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace LifeLink.Desktop.Vpn;

/// <summary>
/// LifeLink-owned connector for the Windows built-in SSTP/RAS stack.
/// It creates a per-user phonebook entry and drives the OS tunnel API through
/// the inbox Windows networking tools; no third-party VPN application/runtime
/// is installed, launched, or required.
/// </summary>
internal sealed class WindowsRasSstpConnector : IVpnProtocolConnector
{
    private const string PublicRelayUsername = "vpn";
    private const string PublicRelayPassword = "vpn";
    private readonly string _entryName;

    public VpnProtocol Protocol => VpnProtocol.Sstp;

    public WindowsRasSstpConnector(VpnEndpoint endpoint)
    {
        if (endpoint.Protocol != VpnProtocol.Sstp)
            throw new ArgumentException("The Windows SSTP connector only accepts SSTP endpoints.", nameof(endpoint));
        if (!VpnConnectorRegistry.IsSafePublicEndpoint(endpoint.Host, endpoint.Port))
            throw new ArgumentException("The SSTP server address is invalid.", nameof(endpoint));

        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(endpoint.Host.ToLowerInvariant()));
        _entryName = "LifeLink-" + Convert.ToHexString(digest.AsSpan(0, 6));
    }

    public async Task ConnectAsync(VpnConnectionProfile profile, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("LifeLink's native SSTP connector currently requires Windows 10 or later.");
        if (profile.Endpoint.Protocol != Protocol || profile.Endpoint.Port != 443)
            throw new NotSupportedException("The selected endpoint is not a supported Windows SSTP relay.");
        if (!string.Equals(profile.Username, PublicRelayUsername, StringComparison.Ordinal) ||
            !string.Equals(profile.Secret, PublicRelayPassword, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("The public relay authentication profile is not valid.");

        var server = PowerShellLiteral(profile.Endpoint.Host);
        var name = PowerShellLiteral(_entryName);
        var configure = "$ErrorActionPreference='Stop'; " +
            "$old=Get-VpnConnection -Name '" + name + "' -ErrorAction SilentlyContinue; " +
            "if($null -ne $old -and $old.ConnectionStatus -eq 'Connected'){ " +
            "rasdial.exe '" + name + "' /disconnect | Out-Null; } " +
            "if($null -ne $old){ Remove-VpnConnection -Name '" + name + "' -Force -ErrorAction Stop; } " +
            "Add-VpnConnection -Name '" + name + "' -ServerAddress '" + server + "' " +
            "-TunnelType Sstp -AuthenticationMethod Pap,Chap,MSChapv2 " +
            "-EncryptionLevel Required -SplitTunneling:$false -RememberCredential:$false -Force | Out-Null";
        await RunPowerShellAsync(configure, cancellationToken).ConfigureAwait(false);

        try
        {
            var result = await RunProcessAsync(
                Path.Combine(Environment.SystemDirectory, "rasdial.exe"),
                new[] { _entryName, PublicRelayUsername, PublicRelayPassword },
                cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
                throw new IOException("Windows could not establish the SSTP connection. " + SafeOutput(result.Output));

            // RAS can report Connected before Windows has installed the default
            // route. Do not advertise a working tunnel until its full IPv4 route
            // is the effective default route.
            var deadline = DateTime.UtcNow.AddSeconds(90);
            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await IsConnectedAsync(cancellationToken).ConfigureAwait(false)) return;
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }

            throw new IOException("Windows connected the SSTP session but did not install a verified full-tunnel IPv4 default route within 90 seconds.");
        }
        catch
        {
            await CleanupFailedConnectionAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return;
        var result = await RunProcessAsync(
            Path.Combine(Environment.SystemDirectory, "rasdial.exe"),
            new[] { _entryName, "/disconnect" },
            cancellationToken).ConfigureAwait(false);

        if (await IsRasConnectedAsync(cancellationToken).ConfigureAwait(false))
            throw new IOException("Windows still reports the LifeLink SSTP connection as active. " + SafeOutput(result.Output));

        var name = PowerShellLiteral(_entryName);
        await RunPowerShellAsync(
            "$ErrorActionPreference='Stop'; Remove-VpnConnection -Name '" + name + "' -Force -ErrorAction SilentlyContinue",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> IsConnectedAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (!await IsRasConnectedAsync(cancellationToken).ConfigureAwait(false)) return false;
        var name = PowerShellLiteral(_entryName);
        var script = "$ErrorActionPreference='Stop'; " +
            "$vpn=Get-NetIPInterface -InterfaceAlias '" + name + "' -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "if($null -eq $vpn){exit 2}; " +
            "$routes=Get-NetRoute -DestinationPrefix '0.0.0.0/0' -AddressFamily IPv4 -ErrorAction SilentlyContinue | " +
            "ForEach-Object { $iface=Get-NetIPInterface -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue; " +
            "if($null -ne $iface){ [pscustomobject]@{ InterfaceIndex=$_.InterfaceIndex; Metric=([int]$_.RouteMetric+[int]$iface.InterfaceMetric) } } }; " +
            "$best=$routes | Sort-Object Metric | Select-Object -First 1; " +
            "if($null -eq $best -or $best.InterfaceIndex -ne $vpn.InterfaceIndex){exit 3}; exit 0";
        try
        {
            var result = await RunPowerShellAsync(script, cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0;
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    private async Task<bool> IsRasConnectedAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var name = PowerShellLiteral(_entryName);
        var script = "$ErrorActionPreference='Stop'; $v=Get-VpnConnection -Name '" + name +
            "' -ErrorAction SilentlyContinue; if($null -ne $v -and $v.ConnectionStatus -eq 'Connected'){exit 0}else{exit 1}";
        try
        {
            var result = await RunPowerShellAsync(script, cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0;
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    private async Task CleanupFailedConnectionAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            await RunProcessAsync(
                Path.Combine(Environment.SystemDirectory, "rasdial.exe"),
                new[] { _entryName, "/disconnect" },
                cancellationToken).ConfigureAwait(false);
        }
        catch { /* Best-effort cleanup must not replace the original connection error. */ }

        if (await IsRasConnectedAsync(cancellationToken).ConfigureAwait(false))
            throw new IOException("LifeLink could not confirm that the failed SSTP session was disconnected.");

        try
        {
            var name = PowerShellLiteral(_entryName);
            await RunPowerShellAsync(
                "$ErrorActionPreference='Stop'; Remove-VpnConnection -Name '" + name + "' -Force -ErrorAction SilentlyContinue",
                cancellationToken).ConfigureAwait(false);
        }
        catch { /* Keep the original connection failure; the next attempt removes stale entries. */ }
    }

    private static async Task<(int ExitCode, string Output)> RunPowerShellAsync(string script, CancellationToken cancellationToken)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var result = await RunProcessAsync(
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", encoded },
            cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new IOException("Windows rejected the LifeLink VPN connection configuration. " + SafeOutput(result.Output));
        return result;
    }

    private static async Task<(int ExitCode, string Output)> RunProcessAsync(
        string executable, IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        if (!process.Start()) throw new IOException("Windows could not start its built-in VPN networking utility.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var output = (await stdout.ConfigureAwait(false)) + Environment.NewLine + (await stderr.ConfigureAwait(false));
            return (process.ExitCode, output);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch { /* The process may have exited between the check and termination. */ }
            if (cancellationToken.IsCancellationRequested) throw;
            throw new TimeoutException("The Windows VPN networking utility did not respond within two minutes.");
        }
    }

    private static string PowerShellLiteral(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    private static string SafeOutput(string value)
    {
        var sanitized = value.Replace(PublicRelayPassword, "[redacted]", StringComparison.Ordinal);
        return sanitized.Length > 1200 ? sanitized[..1200] : sanitized.Trim();
    }
}

/// <summary>LifeLink's connection lifecycle and public status surface.</summary>
internal sealed class LifeLinkVpnEngine : IDisposable
{
    private IVpnProtocolConnector? _activeConnector;
    private readonly VpnConnectorRegistry _connectors = new();
    private CancellationTokenSource? _routeMonitorCancellation;
    private Task? _routeMonitorTask;
    private string _status = "disconnected";
    private string _message = "LifeLink native VPN is ready.";
    private bool _disposed;

    public LifeLinkVpnEngine()
    {
        if (OperatingSystem.IsWindows())
            _connectors.Register(VpnProtocol.Sstp, endpoint => new WindowsRasSstpConnector(endpoint));
    }

    public event Action<string, string, bool>? StatusChanged;

    public (string Status, string Message, bool Connected) Snapshot() =>
        (_status, _message, _status == "connected");

    public async Task ConnectAsync(string host, string country)
    {
        ThrowIfDisposed();
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Native LifeLink VPN connections are currently supported on Windows.");
        if (!VpnConnectorRegistry.IsSafePublicEndpoint(host, 443))
            throw new ArgumentException("The selected public VPN server address is invalid.", nameof(host));

        Set("connecting", "LifeLink is configuring its native Windows SSTP connector for " + country + "…");
        try
        {
            var resolvedAddresses = await System.Net.Dns.GetHostAddressesAsync(host, CancellationToken.None).ConfigureAwait(false);
            if (resolvedAddresses.Length == 0 || resolvedAddresses.Any(address =>
                !VpnConnectorRegistry.IsSafePublicEndpoint(address.ToString(), 443)))
                throw new UnauthorizedAccessException("The selected server name resolved to a non-public or unsupported network address.");

            if (_activeConnector is not null)
            {
                await _activeConnector.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
                _activeConnector = null;
            }

            var profile = VpnProfileTranslator.Normalize(
                "SSTP", host, 443, "VPN Gate public volunteer relay",
                credentialKind: VpnCredentialKind.UsernamePassword,
                username: "vpn", secret: "vpn", country: country, isFree: true);
            var connector = _connectors.CreateConnector(profile.Endpoint);
            _activeConnector = connector;
            try
            {
                await connector.ConnectAsync(profile, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                try { await connector.DisconnectAsync(CancellationToken.None).ConfigureAwait(false); }
                catch { /* Preserve the original connection failure; shutdown can retry. */ }
                _activeConnector = null;
                throw;
            }
            Set("connected", "LifeLink's native SSTP tunnel is connected to " + country + "; the full IPv4 default route is verified. IPv6 kill-switch protection is not yet available.");
            StartRouteMonitor(connector, country);
        }
        catch (Exception ex)
        {
            Set("error", "LifeLink could not establish the native SSTP tunnel: " + ex.Message);
            throw;
        }
    }

    public async Task DisconnectAsync()
    {
        ThrowIfDisposed();
        if (_activeConnector is null)
        {
            Set("disconnected", "No LifeLink VPN connection is active.");
            return;
        }

        Set("disconnecting", "LifeLink is asking Windows to disconnect the native VPN tunnel…");
        await StopRouteMonitorAsync().ConfigureAwait(false);
        try
        {
            await _activeConnector.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
            _activeConnector = null;
            Set("disconnected", "Windows confirmed that the LifeLink VPN tunnel is disconnected.");
        }
        catch (Exception ex)
        {
            Set("error", "LifeLink could not confirm VPN disconnection: " + ex.Message);
            throw;
        }
    }

    private void StartRouteMonitor(IVpnProtocolConnector connector, string country)
    {
        _routeMonitorCancellation?.Cancel();
        _routeMonitorCancellation?.Dispose();
        _routeMonitorCancellation = new CancellationTokenSource();
        _routeMonitorTask = MonitorRouteAsync(connector, country, _routeMonitorCancellation.Token);
    }

    private async Task MonitorRouteAsync(IVpnProtocolConnector connector, string country, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        var consecutiveRouteFailures = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (await connector.IsConnectedAsync(cancellationToken).ConfigureAwait(false))
                {
                    consecutiveRouteFailures = 0;
                    continue;
                }

                // Ignore one transient PowerShell/RAS query failure. Two
                // consecutive failed checks are enough to mark protection unknown.
                consecutiveRouteFailures++;
                if (consecutiveRouteFailures < 2) continue;
                Set("error", "LifeLink detected that the SSTP tunnel's verified IPv4 default route was lost for " +
                    country + ". The connection is no longer considered protected; disconnect or reconnect. " +
                    "An automatic network kill switch is not yet available.");
                return;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Set("error", "LifeLink's VPN route monitor failed: " + ex.Message +
                ". The tunnel's protection state can no longer be verified.");
        }
    }

    private async Task StopRouteMonitorAsync()
    {
        var cancellation = _routeMonitorCancellation;
        var task = _routeMonitorTask;
        _routeMonitorCancellation = null;
        _routeMonitorTask = null;
        if (cancellation is null) return;
        cancellation.Cancel();
        if (task is not null)
        {
            try { await task.ConfigureAwait(false); }
            catch { /* Monitor shutdown must not prevent an explicit disconnect. */ }
        }
        cancellation.Dispose();
    }

    private void Set(string status, string message)
    {
        _status = status;
        _message = message;
        StatusChanged?.Invoke(status, message, status == "connected");
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public void Dispose()
    {
        _disposed = true;
        _routeMonitorCancellation?.Cancel();
        _routeMonitorCancellation?.Dispose();
        _routeMonitorCancellation = null;
        _routeMonitorTask = null;
    }
}
