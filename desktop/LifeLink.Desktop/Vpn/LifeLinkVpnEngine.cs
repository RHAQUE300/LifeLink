using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using LifeLink.Desktop;

namespace LifeLink.Desktop.Vpn;

internal sealed class VpnExistingRasSessionException : IOException
{
    public VpnExistingRasSessionException(string message) : base(message) { }

    public VpnExistingRasSessionException(string message, Exception innerException)
        : base(message, innerException) { }
}

/// <summary>
/// LifeLink-owned connector for the Windows built-in SSTP and L2TP/IPsec RAS stacks.
/// It creates a per-user phonebook entry and drives the OS tunnel API through
/// the inbox Windows networking tools; no third-party VPN application/runtime
/// is installed, launched, or required.
/// </summary>
internal sealed class WindowsRasVpnConnector : IVpnProtocolConnector
{
    private const string PublicRelayUsername = "vpn";
    private const string PublicRelayPassword = "vpn";
    private readonly string _entryName;
    private readonly VpnProtocol _protocol;

    public VpnProtocol Protocol => _protocol;
    public string ConnectionName => _entryName;

    public WindowsRasVpnConnector(VpnEndpoint endpoint)
    {
        if (endpoint.Protocol is not (VpnProtocol.Sstp or VpnProtocol.L2tpIpsec))
            throw new ArgumentException("The Windows RAS connector does not support this protocol.", nameof(endpoint));
        if (!VpnConnectorRegistry.IsSafePublicEndpoint(endpoint.Host, endpoint.Port))
            throw new ArgumentException("The VPN server address is invalid.", nameof(endpoint));

        _protocol = endpoint.Protocol;
        var serverIdentity = (endpoint.IpAddress ?? endpoint.Host).Trim().ToLowerInvariant();
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(serverIdentity));
        _entryName = "LifeLink-" + Convert.ToHexString(digest.AsSpan(0, 6));
    }

    public static async Task DisconnectNamedConnectionAsync(string connectionName, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return;
        if (connectionName.Length != 21 ||
            !connectionName.StartsWith("LifeLink-", StringComparison.Ordinal) ||
            !connectionName.Skip(9).All(character => character is >= '0' and <= '9' or >= 'A' and <= 'F'))
            throw new ArgumentException("The persisted LifeLink RAS connection name is invalid.", nameof(connectionName));

        await RunProcessAsync(
            Path.Combine(Environment.SystemDirectory, "rasdial.exe"),
            new[] { connectionName, "/disconnect" },
            cancellationToken).ConfigureAwait(false);

        var name = PowerShellLiteral(connectionName);
        var checkScript = "$ErrorActionPreference='Stop'; try { " +
            "$v=Get-VpnConnection -ErrorAction Stop | Where-Object { $_.Name -eq '" + name +
            "' } | Select-Object -First 1; " +
            "if($null -eq $v){exit 1}; " +
            "if([string]$v.ConnectionStatus -eq 'Disconnected'){exit 1}; " +
            "if([string]$v.ConnectionStatus -eq 'Connected'){exit 0}; " +
            "[Console]::Error.WriteLine('Unexpected RAS status: ' + [string]$v.ConnectionStatus); exit 2" +
            " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 2 }";
        var status = await RunPowerShellRawAsync(checkScript, cancellationToken).ConfigureAwait(false);
        if (status.ExitCode == 0)
            throw new IOException("Windows still reports the previous LifeLink RAS tunnel as connected. The firewall kill switch was retained.");
        if (status.ExitCode != 1)
            throw new IOException("Windows could not confirm an absent or explicitly Disconnected RAS profile. The firewall kill switch was retained. " + SafeOutput(status.Output));

        await RunPowerShellAsync(
            "$ErrorActionPreference='Stop'; " +
            "$v=Get-VpnConnection -ErrorAction Stop | Where-Object { $_.Name -eq '" + name + "' } | Select-Object -First 1; " +
            "if($null -eq $v){exit 0}; " +
            "if([string]$v.ConnectionStatus -ne 'Disconnected'){ throw 'The LifeLink RAS profile changed state before removal; the firewall lock was retained.'; } " +
            "Remove-VpnConnection -Name '" + name + "' -Force -ErrorAction Stop",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task ConnectAsync(VpnConnectionProfile profile, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("LifeLink's native RAS connector currently requires Windows 10 or later.");
        var validPort = Protocol == VpnProtocol.Sstp
            ? profile.Endpoint.Port is >= 1 and <= 65535
            : profile.Endpoint.Port == 500;
        var expectedCredential = Protocol == VpnProtocol.Sstp
            ? VpnCredentialKind.UsernamePassword
            : VpnCredentialKind.PreSharedKey;
        if (profile.Endpoint.Protocol != Protocol || !validPort ||
            profile.CredentialKind != expectedCredential)
            throw new NotSupportedException("The selected endpoint profile is incompatible with this Windows VPN connector.");
        if (!string.Equals(profile.Username, PublicRelayUsername, StringComparison.Ordinal) ||
            !string.Equals(profile.Secret, PublicRelayPassword, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("The public relay authentication profile is not valid.");

        // L2TP has no TLS hostname validation here, so pin the RAS
        // server address to the IP from the official directory instead of
        // resolving the hostname a second time during tunnel establishment.
        var serverAddress = Protocol == VpnProtocol.L2tpIpsec &&
                            !string.IsNullOrWhiteSpace(profile.Endpoint.IpAddress)
            ? profile.Endpoint.IpAddress
            : Protocol == VpnProtocol.Sstp && profile.Endpoint.Port != 443
                ? profile.Endpoint.Host + ":" + profile.Endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : profile.Endpoint.Host;
        var server = PowerShellLiteral(serverAddress);
        var name = PowerShellLiteral(_entryName);
        var tunnelType = Protocol == VpnProtocol.Sstp ? "Sstp" : "L2tp";
        var sharedSecret = Protocol == VpnProtocol.L2tpIpsec ? "-L2tpPsk '" + PublicRelayPassword + "' " : "";
        var existingStateScript = "$ErrorActionPreference='Stop'; try { " +
            "$old=Get-VpnConnection -ErrorAction Stop | Where-Object { $_.Name -eq '" + name + "' } | Select-Object -First 1; " +
            "if($null -eq $old){exit 1}; " +
            "if([string]$old.ConnectionStatus -eq 'Disconnected'){exit 1}; " +
            "[Console]::Error.WriteLine('Existing LifeLink RAS profile is not explicitly Disconnected: ' + [string]$old.ConnectionStatus); exit 2" +
            " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 2 }";
        (int ExitCode, string Output) existingState;
        try
        {
            existingState = await RunPowerShellRawAsync(existingStateScript, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new VpnExistingRasSessionException("Windows could not verify the existing LifeLink RAS profile. It was left untouched and the firewall lock remains active; use Disconnect to recover safely.", ex);
        }
        if (existingState.ExitCode != 1)
            throw new VpnExistingRasSessionException("LifeLink found an existing or unverified RAS profile and will not replace or disconnect it. The firewall lock remains active; use Disconnect to recover safely. " + SafeOutput(existingState.Output));

        var configure = "$ErrorActionPreference='Stop'; try { " +
            "$old=Get-VpnConnection -ErrorAction Stop | Where-Object { $_.Name -eq '" + name + "' } | Select-Object -First 1; " +
            " } catch { [Console]::Error.WriteLine('Could not verify existing LifeLink RAS profile: ' + $_.Exception.Message); exit 42; } " +
            "if($null -ne $old -and [string]$old.ConnectionStatus -ne 'Disconnected'){ [Console]::Error.WriteLine('Existing LifeLink RAS profile changed state before replacement.'); exit 42; } " +
            "if($null -ne $old){ try { Remove-VpnConnection -Name '" + name + "' -Force -ErrorAction Stop; } catch { [Console]::Error.WriteLine('Could not safely remove existing LifeLink RAS profile: ' + $_.Exception.Message); exit 42; } } " +
            "Add-VpnConnection -Name '" + name + "' -ServerAddress '" + server + "' " +
            "-TunnelType " + tunnelType + " " + sharedSecret +
            "-AuthenticationMethod Pap,Chap,MSChapv2 " +
            "-EncryptionLevel Required -SplitTunneling:$false -RememberCredential:$false -Force | Out-Null";
        (int ExitCode, string Output) configureResult;
        try
        {
            configureResult = await RunPowerShellRawAsync(configure, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new VpnExistingRasSessionException("Windows could not confirm safe replacement of the LifeLink RAS profile. The existing session was left untouched and the firewall lock remains active; use Disconnect to recover safely.", ex);
        }
        if (configureResult.ExitCode == 42)
            throw new VpnExistingRasSessionException("LifeLink refused to replace a RAS profile that became active, transitional or unqueryable during setup. The firewall lock remains active; use Disconnect to recover safely. " + SafeOutput(configureResult.Output));
        if (configureResult.ExitCode != 0)
            throw new IOException("Windows rejected the LifeLink VPN connection configuration. " + SafeOutput(configureResult.Output));

        try
        {
            var result = await RunProcessAsync(
                Path.Combine(Environment.SystemDirectory, "rasdial.exe"),
                new[] { _entryName, PublicRelayUsername, PublicRelayPassword },
                cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
                throw new IOException("Windows could not establish the selected native VPN connection. " + SafeOutput(result.Output));

            // RAS can report Connected before Windows has installed the default
            // route. Do not advertise a working tunnel until its full IPv4 route
            // is the effective default route.
            var deadline = DateTime.UtcNow.AddSeconds(180);
            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await IsConnectedAsync(cancellationToken).ConfigureAwait(false)) return;
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }

            throw new IOException("Windows connected the VPN session but did not install a verified full-tunnel IPv4 default route within 180 seconds.");
        }
        catch
        {
            await CleanupFailedConnectionAsync(CancellationToken.None).ConfigureAwait(false);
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
            throw new IOException("Windows still reports the LifeLink VPN connection as active. " + SafeOutput(result.Output));

        var name = PowerShellLiteral(_entryName);
        await RunPowerShellAsync(
            "$ErrorActionPreference='Stop'; " +
            "$v=Get-VpnConnection -ErrorAction Stop | Where-Object { $_.Name -eq '" + name + "' } | Select-Object -First 1; " +
            "if($null -eq $v){exit 0}; " +
            "if([string]$v.ConnectionStatus -ne 'Disconnected'){ throw 'The LifeLink RAS profile changed state before removal; the firewall lock was retained.'; } " +
            "Remove-VpnConnection -Name '" + name + "' -Force -ErrorAction Stop",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> IsConnectedAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (!await IsRasConnectedAsync(cancellationToken).ConfigureAwait(false)) return false;
        var name = PowerShellLiteral(_entryName);
        var script = "$ErrorActionPreference='Stop'; try { " +
            "$vpn=Get-NetIPInterface -InterfaceAlias '" + name + "' -AddressFamily IPv4 -ErrorAction Stop | Select-Object -First 1; " +
            "if($null -eq $vpn){exit 1}; " +
            "$routes=Get-NetRoute -DestinationPrefix '0.0.0.0/0' -AddressFamily IPv4 -ErrorAction Stop | " +
            "ForEach-Object { $iface=Get-NetIPInterface -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 -ErrorAction Stop; " +
            "if($null -ne $iface){ [pscustomobject]@{ InterfaceIndex=$_.InterfaceIndex; Metric=([int]$_.RouteMetric+[int]$iface.InterfaceMetric) } } }; " +
            "$best=$routes | Sort-Object Metric | Select-Object -First 1; " +
            "if($null -eq $best -or $best.InterfaceIndex -ne $vpn.InterfaceIndex){exit 1}; exit 0" +
            " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 2 }";
        var result = await RunPowerShellRawAsync(script, cancellationToken).ConfigureAwait(false);
        return result.ExitCode switch
        {
            0 => true,
            1 => false,
            _ => throw new IOException("Windows could not verify the LifeLink VPN default-route state. " + SafeOutput(result.Output))
        };
    }

    private async Task<bool> IsRasConnectedAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var name = PowerShellLiteral(_entryName);
        var script = "$ErrorActionPreference='Stop'; try { " +
            "$v=Get-VpnConnection -ErrorAction Stop | Where-Object { $_.Name -eq '" + name +
            "' } | Select-Object -First 1; " +
            "if($null -eq $v){exit 1}; " +
            "if([string]$v.ConnectionStatus -eq 'Disconnected'){exit 1}; " +
            "if([string]$v.ConnectionStatus -eq 'Connected'){exit 0}; " +
            "[Console]::Error.WriteLine('Unexpected RAS status: ' + [string]$v.ConnectionStatus); exit 2" +
            " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 2 }";
        var result = await RunPowerShellRawAsync(script, cancellationToken).ConfigureAwait(false);
        return result.ExitCode switch
        {
            0 => true,
            1 => false,
            _ => throw new IOException("Windows could not verify that the LifeLink VPN profile is absent, connected or explicitly disconnected. " + SafeOutput(result.Output))
        };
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

    private static async Task<(int ExitCode, string Output)> RunPowerShellRawAsync(string script, CancellationToken cancellationToken)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        return await RunProcessAsync(
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", encoded },
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<(int ExitCode, string Output)> RunPowerShellAsync(string script, CancellationToken cancellationToken)
    {
        var result = await RunPowerShellRawAsync(script, cancellationToken).ConfigureAwait(false);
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
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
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
            throw new TimeoutException("The Windows VPN networking utility did not respond within five minutes.");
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
    private readonly VpnServerDirectory _serverDirectory;
    private readonly WindowsVpnKillSwitch _killSwitch = new();
    private readonly string _appDataDirectory;
    private readonly OpenVpnEngine _openVpnEngine;
    private readonly WireGuardTunnelEngine _wireGuardEngine;
    private string? _activeProfileEngine;
    private CancellationTokenSource? _routeMonitorCancellation;
    private Task? _routeMonitorTask;
    private string _status = "disconnected";
    private string _message = "LifeLink native VPN is ready.";
    private bool _disposed;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private CancellationTokenSource? _activeConnectCancellation;

    public LifeLinkVpnEngine()
    {
        _appDataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LifeLink");
        _openVpnEngine = new OpenVpnEngine(_appDataDirectory);
        _wireGuardEngine = new WireGuardTunnelEngine(_appDataDirectory);
        _openVpnEngine.StatusChanged += ProfileEngine_StatusChanged;
        _wireGuardEngine.StatusChanged += ProfileEngine_StatusChanged;
        _openVpnEngine.ManagementEventReceived += item => ManagementEventChanged?.Invoke(item);
        _wireGuardEngine.TelemetryChanged += item => ManagementEventChanged?.Invoke(item);
        if (OperatingSystem.IsWindows())
        {
            _connectors.Register(VpnProtocol.Sstp, endpoint => new WindowsRasVpnConnector(endpoint));
            _connectors.Register(VpnProtocol.L2tpIpsec, endpoint => new WindowsRasVpnConnector(endpoint));
            _wireGuardEngine.DetectExistingTunnel();
        }
        _serverDirectory = new VpnServerDirectory(
            new IVpnServerDirectory[] { new VpnGateSstpDirectory() },
            _connectors);
        if (_killSwitch.IsActive)
        {
            _activeProfileEngine = _killSwitch.GetPersistedEngineKind();
            Set("error", "A previous LifeLink " + _activeProfileEngine +
                " VPN session left its Windows firewall kill switch active. Use Disconnect to recover the tunnel and remove that policy safely before reconnecting.");
        }
        else if (OperatingSystem.IsWindows() && _wireGuardEngine.Snapshot().Status == "error")
        {
            // A tunnel/config can survive independently of LifeLink's marker
            // (for example, manual cleanup or an interrupted first setup).
            // Surface it and allow explicit engine cleanup rather than trapping
            // the user behind a permanently busy WireGuard service state.
            _activeProfileEngine = "wireguard";
            Set("error", "A WireGuard tunnel or protected profile exists without a matching LifeLink firewall recovery marker. Disconnect to stop and clean the orphaned provider tunnel before reconnecting.");
        }
    }

    public event Action<string, string, bool>? StatusChanged;
    public event Action<OpenVpnManagementEvent>? ManagementEventChanged;
    public string? ActiveProfileType => _activeProfileEngine;

    public (string Status, string Message, bool Connected) Snapshot() =>
        (_status, _message, _status == "connected");

    public async Task ConnectAsync(string host, string country, string protocol = "auto")
    {
        ThrowIfDisposed();
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Native LifeLink VPN connections are currently supported on Windows.");
        if (!VpnConnectorRegistry.IsSafePublicEndpoint(host, 443))
            throw new ArgumentException("The selected public VPN server address is invalid.", nameof(host));

        await _connectionLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        using var connectCancellation = new CancellationTokenSource();
        _activeConnectCancellation = connectCancellation;
        var cancellationToken = connectCancellation.Token;
        Set("connecting", "LifeLink is selecting a compatible native Windows VPN protocol for " + country + "…");
        try
        {
            if (_killSwitch.IsActive && _activeConnector is null)
                throw new InvalidOperationException("A previous LifeLink firewall kill-switch policy is still active. Use Disconnect to recover the previous tunnel and remove it safely before starting another relay.");
            if (_activeProfileEngine is not null ||
                IsProfileEngineBusy(_openVpnEngine.Snapshot().Status) ||
                IsProfileEngineBusy(_wireGuardEngine.Snapshot().Status))
                throw new InvalidOperationException("Disconnect the active or recovering imported VPN profile before selecting a public relay.");

            var resolvedAddresses = await System.Net.Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            if (resolvedAddresses.Length == 0 || resolvedAddresses.Any(address =>
                !VpnConnectorRegistry.IsSafePublicEndpoint(address.ToString(), 443)))
                throw new UnauthorizedAccessException("The selected server name resolved to a non-public or unsupported network address.");

            // The CSV feed is only a display/ranking source. Resolve the
            // selected relay against VPN Gate's official per-protocol listing
            // before choosing a connector or using any published credentials.
            var advertisedEndpoints = await _serverDirectory.DiscoverCompatibleAsync(cancellationToken).ConfigureAwait(false);
            var selectedAddresses = resolvedAddresses.Select(address => address.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var selectedEndpoints = advertisedEndpoints.Where(endpoint =>
                endpoint.Host.Equals(host, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(endpoint.IpAddress, host, StringComparison.OrdinalIgnoreCase) ||
                (endpoint.IpAddress is not null &&
                 selectedAddresses.Contains(endpoint.IpAddress) &&
                 (string.IsNullOrWhiteSpace(country) ||
                  string.Equals(endpoint.Country, country, StringComparison.OrdinalIgnoreCase)))).ToArray();
            if (selectedEndpoints.Length == 0)
                throw new UnauthorizedAccessException("The selected relay is not currently advertising a supported protocol in the official VPN Gate directory.");

            if (_activeConnector is not null)
            {
                await StopRouteMonitorAsync().ConfigureAwait(false);
                await _activeConnector.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
                _activeConnector = null;
                if (_killSwitch.IsActive)
                    await _killSwitch.DisableAsync(CancellationToken.None).ConfigureAwait(false);
            }

            var requestedProtocols = protocol.Trim().ToLowerInvariant() switch
            {
                "auto" or "" => new[] { VpnProtocol.Sstp, VpnProtocol.L2tpIpsec },
                "sstp" => new[] { VpnProtocol.Sstp },
                "l2tp" or "l2tp/ipsec" => new[] { VpnProtocol.L2tpIpsec },
                _ => throw new NotSupportedException("LifeLink does not have a registered native connector for the requested VPN protocol.")
            };
            var candidates = selectedEndpoints
                .Where(endpoint => requestedProtocols.Contains(endpoint.Protocol))
                .OrderBy(endpoint => Array.IndexOf(requestedProtocols, endpoint.Protocol))
                .ToArray();
            if (candidates.Length == 0)
                throw new NotSupportedException("The selected relay does not advertise the requested native VPN protocol.");
            if (candidates.Any(endpoint => string.IsNullOrWhiteSpace(endpoint.IpAddress)) ||
                candidates.Select(endpoint => endpoint.IpAddress)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count() != 1)
                throw new UnauthorizedAccessException("The selected relay's advertised protocols do not share one pinned public IPv4 address.");

            var failures = new List<string>();
            foreach (var endpoint in candidates)
            {
                var candidate = endpoint.Protocol;
                var credentialKind = candidate == VpnProtocol.Sstp
                    ? VpnCredentialKind.UsernamePassword
                    : VpnCredentialKind.PreSharedKey;
                var candidateAddresses = await System.Net.Dns.GetHostAddressesAsync(endpoint.Host, cancellationToken).ConfigureAwait(false);
                if (candidateAddresses.Length == 0 ||
                    endpoint.IpAddress is null ||
                    candidateAddresses.Any(address => !VpnConnectorRegistry.IsSafePublicEndpoint(address.ToString(), endpoint.Port)) ||
                    candidateAddresses.Any(address =>
                        !address.ToString().Equals(endpoint.IpAddress, StringComparison.OrdinalIgnoreCase)))
                    throw new UnauthorizedAccessException("The official relay hostname no longer resolves exclusively to its published public address.");

                var profile = VpnProfileTranslator.Normalize(
                    candidate == VpnProtocol.Sstp ? "SSTP" : "L2TP/IPsec",
                    endpoint.Host, endpoint.Port, endpoint.Source,
                    credentialKind: credentialKind,
                    username: "vpn", secret: "vpn", country: endpoint.Country ?? country,
                    isFree: endpoint.IsFree, ipAddress: endpoint.IpAddress);
                var connector = _connectors.CreateConnector(profile.Endpoint);
                _activeConnector = connector;
                try
                {
                    // Install the physical-interface block before RAS creates the
                    // tunnel. The validated relay IP remains the sole public IPv4
                    // exception, so the outer SSTP/L2TP transport can still start.
                    try
                    {
                        if (string.IsNullOrWhiteSpace(endpoint.IpAddress))
                            throw new UnauthorizedAccessException("The official directory did not provide a pinned public IPv4 relay address.");
                        if (connector is not WindowsRasVpnConnector rasConnector)
                            throw new NotSupportedException("This native connector has not registered a Windows firewall tunnel-interface identity.");
                        await _killSwitch.EnableAsync(endpoint.IpAddress, rasConnector.ConnectionName, cancellationToken, "ras").ConfigureAwait(false);
                    }
                    catch (Exception killSwitchError)
                    {
                        // No new RAS connection has been started yet. Never issue
                        // /disconnect here: a matching profile may belong to a
                        // previous session. If installation partially succeeded,
                        // retain its marker and let explicit Disconnect recover it.
                        _activeConnector = null;
                        throw new VpnKillSwitchException(
                            _killSwitch.IsActive
                                ? "Windows firewall protection could not be fully verified. Any persistent lock was retained; use Disconnect to recover safely."
                                : "LifeLink did not start the VPN because Windows firewall protection could not be enabled.",
                            killSwitchError);
                    }

                    await connector.ConnectAsync(profile, cancellationToken).ConfigureAwait(false);
                    StartRouteMonitor(connector, country);
                    Set("connected", "Windows confirmed LifeLink's native " +
                        (candidate == VpnProtocol.Sstp ? "SSTP" : "L2TP/IPsec") +
                        " tunnel to " + country + ". Full IPv4 route verified; Windows firewall blocks public IPv4 (except the selected relay), off-tunnel IPv6 and conventional DNS on wired/wireless interfaces only. Other adapters and full DNS leak protection are not verified.");
                    return;
                }
                catch (Exception ex)
                {
                    if (ex is VpnKillSwitchException) throw;
                    if (ex is VpnExistingRasSessionException)
                    {
                        // The connector refused to replace a live/unknown RAS
                        // profile. Keep the firewall marker but do not call the
                        // connector's generic cleanup path, which could disconnect
                        // a session that this attempt did not create.
                        _activeConnector = null;
                        throw new VpnKillSwitchException(
                            "LifeLink found an existing or unverified RAS session. It was left untouched and the firewall lock remains active; use Disconnect to recover safely.",
                            ex);
                    }
                    failures.Add(candidate + ": " + ex.Message);
                    try
                    {
                        await connector.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
                        _activeConnector = null;
                        // Keep the verified firewall lock installed while trying
                        // the next advertised protocol for this same pinned relay.
                    }
                    catch (Exception cleanupError)
                    {
                        // Never start another protocol while a previous tunnel
                        // may still be active. Retain the connector so the user
                        // can explicitly retry teardown.
                        _activeConnector = connector;
                        throw new AggregateException(
                            "LifeLink could not confirm teardown of the failed " + candidate +
                            " session; automatic protocol fallback was stopped.",
                            ex, cleanupError);
                    }
                }
            }

            // Keep the firewall lock after all protocol attempts fail. A subsequent
            // relay attempt must not silently open a window for off-tunnel traffic;
            // the user explicitly disconnects to remove the lock before retrying.
            if (_killSwitch.IsActive)
            {
                var protectedFailure = "All compatible native VPN protocols failed for this relay. The Windows firewall lock is retained; use Disconnect before selecting another relay.";
                Set("error", protectedFailure);
                throw new VpnKillSwitchException(protectedFailure,
                    new AggregateException(failures.Select(message => new IOException(message))));
            }

            throw new AggregateException("No compatible native VPN protocol could connect to this relay.",
                failures.Select(message => new IOException(message)));
        }
        catch (Exception ex)
        {
            Set("error", "LifeLink could not establish a native VPN tunnel: " + ex.Message);
            throw;
        }
        finally
        {
            _activeConnectCancellation = null;
            _connectionLock.Release();
        }
    }

    public async Task ConnectProfileAsync(string profileType, string configBase64, string profileName, string username, string password)
    {
        ThrowIfDisposed();
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Imported LifeLink VPN profiles are currently supported on Windows Desktop only.");
        var kind = profileType.Trim().ToLowerInvariant();
        if (kind is not ("openvpn" or "wireguard"))
            throw new NotSupportedException("LifeLink supports imported OpenVPN and WireGuard profiles only.");
        await _connectionLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_killSwitch.IsActive || _activeConnector is not null ||
                IsProfileEngineBusy(_openVpnEngine.Snapshot().Status) ||
                IsProfileEngineBusy(_wireGuardEngine.Snapshot().Status))
                throw new InvalidOperationException("Disconnect the existing VPN session and recover its firewall lock before importing another provider profile.");

            if (kind == "openvpn")
            {
                var bytes = Convert.FromBase64String(configBase64);
                string source;
                try { source = new System.Text.UTF8Encoding(false, true).GetString(bytes); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
                var endpoint = OpenVpnEngine.GetSingleImportedProfileEndpoint(source);
                var relayIp = await ResolveSinglePublicIpv4Async(endpoint.Host, endpoint.Port, CancellationToken.None).ConfigureAwait(false);
                await Task.Run(OpenVpnDependencyInstaller.EnsureInstalled).ConfigureAwait(false);
                var connectionName = CreateProfileConnectionIdentity();
                await _killSwitch.EnableAsync(relayIp.ToString(), connectionName, CancellationToken.None, "openvpn").ConfigureAwait(false);
                _activeProfileEngine = "openvpn";
                Set("connecting", "LifeLink is starting the imported OpenVPN profile with its outer relay IP pinned and the Windows firewall lock active…");
                await _openVpnEngine.ConnectProfileAsync(configBase64, profileName, username, password, relayIp.ToString()).ConfigureAwait(false);
            }
            else
            {
                var bytes = Convert.FromBase64String(configBase64);
                string source;
                try { source = new System.Text.UTF8Encoding(false, true).GetString(bytes); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
                using var parsed = WireGuardProfileParser.Parse(source);
                var relayIp = await ResolveSinglePublicIpv4Async(parsed.EndpointHost, parsed.EndpointPort, CancellationToken.None).ConfigureAwait(false);
                await Task.Run(WireGuardDependencyInstaller.EnsureInstalled).ConfigureAwait(false);
                var pinnedConfiguration = parsed.CreatePinnedConfiguration(relayIp);
                string pinnedBase64;
                try { pinnedBase64 = Convert.ToBase64String(pinnedConfiguration); }
                finally { CryptographicOperations.ZeroMemory(pinnedConfiguration); }
                var connectionName = CreateProfileConnectionIdentity();
                await _killSwitch.EnableAsync(relayIp.ToString(), connectionName, CancellationToken.None, "wireguard").ConfigureAwait(false);
                _activeProfileEngine = "wireguard";
                Set("connecting", "LifeLink is starting the imported WireGuard profile with its outer endpoint pinned and the Windows firewall lock active…");
                await _wireGuardEngine.ConnectProfileAsync(pinnedBase64, profileName).ConfigureAwait(false);
            }

            StartProfileProtectionMonitor(kind);
        }
        catch (Exception ex)
        {
            Set("error", "LifeLink could not establish the imported " + kind + " VPN profile: " + ex.Message);
            throw;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public async Task DisconnectAsync()
    {
        ThrowIfDisposed();
        _activeConnectCancellation?.Cancel();
        await _connectionLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_activeConnector is null && !_killSwitch.IsActive && _activeProfileEngine is null)
            {
                await StopRouteMonitorAsync().ConfigureAwait(false);
                Set("disconnected", "No LifeLink VPN connection or kill-switch policy is active.");
                return;
            }

            var engineKind = _killSwitch.IsActive
                ? _killSwitch.GetPersistedEngineKind()
                : _activeProfileEngine ?? "ras";
            Set("disconnecting", "LifeLink is safely stopping the " + engineKind + " VPN tunnel and retaining the firewall lock until shutdown is confirmed…");
            await StopRouteMonitorAsync().ConfigureAwait(false);
            if (_activeConnector is not null)
            {
                await _activeConnector.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
                _activeConnector = null;
            }
            else if (_killSwitch.IsActive || _activeProfileEngine is not null)
            {
                var orphanedConnectionName = _killSwitch.GetPersistedConnectionName();
                if (_killSwitch.IsActive && string.IsNullOrWhiteSpace(orphanedConnectionName))
                    throw new IOException("The retained firewall lock does not contain a valid LifeLink connection identity. The kill switch was left installed for manual recovery.");

                switch (engineKind)
                {
                    case "ras":
                        await WindowsRasVpnConnector.DisconnectNamedConnectionAsync(
                            orphanedConnectionName, CancellationToken.None).ConfigureAwait(false);
                        break;
                    case "openvpn":
                        if (_openVpnEngine.Snapshot().Status == "disconnected")
                            await OpenVpnEngine.DisconnectPersistedSessionAsync(_appDataDirectory).ConfigureAwait(false);
                        else
                            await _openVpnEngine.DisconnectAsync().ConfigureAwait(false);
                        break;
                    case "wireguard":
                        await _wireGuardEngine.DisconnectAsync().ConfigureAwait(false);
                        break;
                    default:
                        throw new IOException("The retained LifeLink firewall lock has an unknown engine identity. Its rules were left installed for manual recovery.");
                }
            }
            if (_killSwitch.IsActive)
                await _killSwitch.DisableAsync(CancellationToken.None).ConfigureAwait(false);
            _activeProfileEngine = null;
            Set("disconnected", "Windows confirmed that the VPN tunnel stopped and its persistent firewall kill-switch policy was removed.");
        }
        catch (Exception ex)
        {
            Set("error", "LifeLink could not confirm VPN disconnection: " + ex.Message);
            throw;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    private static bool IsProfileEngineBusy(string status) =>
        status is "connecting" or "connected" or "disconnecting" or "error";

    private static string CreateProfileConnectionIdentity() =>
        "LifeLink-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6));

    private static async Task<IPAddress> ResolveSinglePublicIpv4Async(string host, int port, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host, out var literal))
        {
            if (literal.AddressFamily != AddressFamily.InterNetwork ||
                !VpnConnectorRegistry.IsSafePublicEndpoint(literal.ToString(), port))
                throw new UnauthorizedAccessException("The provider profile outer endpoint must be a public IPv4 address or public DNS hostname.");
            return literal;
        }

        if (!VpnConnectorRegistry.IsSafePublicEndpoint(host, port))
            throw new UnauthorizedAccessException("The provider profile outer endpoint hostname is invalid.");
        var resolved = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
        if (resolved.Length == 0 || resolved.Any(address => !VpnConnectorRegistry.IsSafePublicEndpoint(address.ToString(), port)))
            throw new UnauthorizedAccessException("The provider profile endpoint resolved to a non-public or unsupported network address.");
        var ipv4 = resolved.Where(address => address.AddressFamily == AddressFamily.InterNetwork)
            .Distinct().ToArray();
        if (ipv4.Length != 1)
            throw new NotSupportedException("LifeLink currently requires exactly one public IPv4 address for an imported VPN endpoint so the firewall can pin its outer tunnel safely.");
        return ipv4[0];
    }

    private void ProfileEngine_StatusChanged(string status, string message, bool connected)
    {
        if (_disposed) return;
        Set(status, message);
    }

    private void StartProfileProtectionMonitor(string engineKind)
    {
        _routeMonitorCancellation?.Cancel();
        _routeMonitorCancellation?.Dispose();
        _routeMonitorCancellation = new CancellationTokenSource();
        _routeMonitorTask = MonitorProfileProtectionAsync(engineKind, _routeMonitorCancellation.Token);
    }

    private async Task MonitorProfileProtectionAsync(string engineKind, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        var failures = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!await _killSwitch.VerifyProtectionAsync(cancellationToken).ConfigureAwait(false))
                {
                    if (++failures < 2) continue;
                    Set("error", "LifeLink can no longer verify its Windows firewall kill-switch rules. The tunnel may still be active; the firewall lock remains installed. Use Disconnect to confirm tunnel shutdown before removing the lock.");
                    return;
                }
                failures = 0;

                var snapshot = engineKind == "openvpn"
                    ? _openVpnEngine.Snapshot()
                    : _wireGuardEngine.Snapshot();
                if (snapshot.Status == "disconnected")
                {
                    Set("error", "The " + engineKind + " tunnel ended while its firewall lock remains active. Use Disconnect to verify shutdown and remove the lock safely.");
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Set("error", "LifeLink's imported VPN protection monitor failed: " + ex.Message +
                ". The persistent Windows firewall lock remains installed; do not assume the tunnel is still connected.");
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
        var consecutiveProtectionFailures = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!await _killSwitch.VerifyProtectionAsync(cancellationToken).ConfigureAwait(false))
                {
                    consecutiveProtectionFailures++;
                    if (consecutiveProtectionFailures < 2) continue;
                    Set("error", "LifeLink can no longer verify that every Windows firewall kill-switch rule is active. The tunnel may still be connected, but off-tunnel traffic protection is uncertain. The firewall lock remains installed; use Disconnect to retry safe cleanup.");
                    return;
                }
                consecutiveProtectionFailures = 0;

                if (await connector.IsConnectedAsync(cancellationToken).ConfigureAwait(false))
                {
                    consecutiveRouteFailures = 0;
                    continue;
                }

                // Ignore one transient PowerShell/RAS query failure. Two
                // consecutive failed checks are enough to mark route protection unknown.
                consecutiveRouteFailures++;
                if (consecutiveRouteFailures < 2) continue;
                Set("error", "LifeLink detected that the native VPN tunnel's verified IPv4 default route was lost for " +
                    country + ". Its Windows firewall kill-switch policy remains installed: public IPv4 traffic except the selected relay, all off-tunnel IPv6, and conventional DNS are blocked on wired/wireless interfaces. Use Disconnect to remove the policy after the tunnel is down.");
                return;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Set("error", "LifeLink's VPN route monitor failed: " + ex.Message +
                ". The Windows firewall kill-switch policy remains installed; do not assume the tunnel is still connected.");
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
        _activeConnectCancellation?.Cancel();
        _routeMonitorCancellation?.Cancel();
        _routeMonitorCancellation?.Dispose();
        _routeMonitorCancellation = null;
        _routeMonitorTask = null;
        _openVpnEngine.Dispose();
        _wireGuardEngine.Dispose();
        _connectionLock.Dispose();
    }
}
