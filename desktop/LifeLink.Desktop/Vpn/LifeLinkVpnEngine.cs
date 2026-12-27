using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.IO;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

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
    private CancellationTokenSource? _routeMonitorCancellation;
    private Task? _routeMonitorTask;
    private string _status = "disconnected";
    private string _message = "LifeLink native VPN is ready.";
    private bool _disposed;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private CancellationTokenSource? _activeConnectCancellation;
    private DateTime? _connectedSinceUtc;

    public LifeLinkVpnEngine()
    {
        if (OperatingSystem.IsWindows())
        {
            _connectors.Register(VpnProtocol.Sstp, endpoint => new WindowsRasVpnConnector(endpoint));
            _connectors.Register(VpnProtocol.L2tpIpsec, endpoint => new WindowsRasVpnConnector(endpoint));
            _connectors.Register(VpnProtocol.WireGuard, endpoint =>
                new WindowsWireGuardConnector(endpoint, requireIpv6DefaultRoute: false));
        }
        _serverDirectory = new VpnServerDirectory(
            new IVpnServerDirectory[] { new VpnGateSstpDirectory() },
            _connectors);
        if (_killSwitch.IsActive)
            Set("error", "A previous LifeLink session left the Windows firewall kill switch active. Disconnect to remove that policy safely before reconnecting.");
    }

    /// <summary>
    /// Velopack invokes these fast lifecycle hooks before replacing or removing
    /// the per-machine application. The hook process is short-lived and may be
    /// unelevated, so the normal disconnect path requests elevation for machine
    /// firewall and WireGuard service cleanup.
    /// </summary>
    internal static void CleanupForInstallerLifecycle(string operation)
    {
        if (!OperatingSystem.IsWindows())
            return;

        var engine = new LifeLinkVpnEngine();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(24));
            engine.DisconnectAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(
                "LifeLink VPN cleanup before installer " + operation + " did not complete. " +
                "The Windows firewall lock is intentionally retained; installer lifecycle is being aborted to avoid removing " +
                "the application while a SYSTEM-owned VPN service or firewall policy may still be active.",
                ex);
            // Fail closed: Velopack must not continue an update/uninstall when
            // VPN teardown is unverified. The retained firewall lock is safer
            // than leaving an orphaned tunnel or deleting its recovery binary.
            throw;
        }
        finally
        {
            engine.Dispose();
        }
    }

    public event Action<string, string, bool>? StatusChanged;
    public event Action<long, long>? TrafficUpdated;
    public DateTime? ConnectedSinceUtc => _connectedSinceUtc;

    public (string Status, string Message, bool Connected) Snapshot() =>
        (_status, _message, _status == "connected");

    public async Task ConnectAsync(string host, string country, string protocol = "auto", CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Native LifeLink VPN connections are currently supported on Windows.");
        if (!VpnConnectorRegistry.IsSafePublicEndpoint(host, 443))
            throw new ArgumentException("The selected public VPN server address is invalid.", nameof(host));

        await _connectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        using var connectCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _activeConnectCancellation = connectCancellation;
        cancellationToken = connectCancellation.Token;
        Set("connecting", "LifeLink is selecting a compatible native Windows VPN protocol for " + country + "…");
        try
        {
            if (_killSwitch.IsActive && _activeConnector is null)
                throw new InvalidOperationException("A previous LifeLink firewall kill-switch policy is still active. Use Disconnect to remove it safely before starting another relay.");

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
                await DisconnectActiveConnectorUnderLockAsync(cancellationToken).ConfigureAwait(false);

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
                        await _killSwitch.EnableAsync(endpoint.IpAddress, rasConnector.ConnectionName,
                            rasConnector.Protocol, endpoint.Port, cancellationToken).ConfigureAwait(false);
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
                        " tunnel to " + country + ". Full IPv4 route verified; Windows firewall blocks public IPv4 and off-tunnel IPv6 on wired/wireless interfaces, and permits traffic to the selected relay only on this SSTP/L2TP outer transport; DNS is blocked to all other destinations. Other adapters and full DNS leak protection are not verified.");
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
                        await connector.DisconnectAsync(cancellationToken).ConfigureAwait(false);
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

    /// <summary>Connects a user-imported, single-peer WireGuard profile.</summary>
    public async Task ConnectWireGuardAsync(string configuration, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Imported native WireGuard profiles are currently supported on Windows.");

        using var parsed = WireGuardProfileParser.Parse(configuration);
        await _connectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        using var connectCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _activeConnectCancellation = connectCancellation;
        cancellationToken = connectCancellation.Token;
        WindowsWireGuardConnector? connector = null;
        byte[]? pinnedConfiguration = null;
        var wireGuardSetupAttempted = false;
        var wireGuardProfileWritten = false;
        var previousConnectorDisconnectAttempted = false;
        var previousConnectorDisconnected = false;
        var previousStatus = _status;
        try
        {
            Set("connecting", "LifeLink is validating the profile and preparing the official WireGuard for Windows tunnel service.");
            if (_killSwitch.IsActive && _activeConnector is null)
                throw new InvalidOperationException("A previous LifeLink firewall lock is still active. Use Disconnect to recover it before importing another profile.");

            // Resolve before installing the firewall lock, then pin the tunnel's
            // outer UDP endpoint to one validated public IPv4 address.
            using var dnsTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            dnsTimeout.CancelAfter(TimeSpan.FromSeconds(15));
            IPAddress[] answers;
            try
            {
                answers = await System.Net.Dns.GetHostAddressesAsync(parsed.EndpointHost, dnsTimeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("The WireGuard provider endpoint did not resolve within 15 seconds.");
            }

            if (answers.Length == 0 || answers.Any(address =>
                !VpnConnectorRegistry.IsSafePublicEndpoint(address.ToString(), parsed.EndpointPort)))
                throw new UnauthorizedAccessException("The WireGuard endpoint resolved to a non-public or unsupported address.");
            var pinnedAddress = answers
                .Where(address => address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                .OrderBy(address => Convert.ToHexString(address.GetAddressBytes()), StringComparer.Ordinal)
                .FirstOrDefault();
            if (pinnedAddress is null)
                throw new NotSupportedException("LifeLink's current firewall exception supports a public IPv4 WireGuard endpoint; this profile has no public IPv4 DNS answer.");

            pinnedConfiguration = parsed.CreatePinnedConfiguration(pinnedAddress);

            if (_activeConnector is not null)
            {
                previousConnectorDisconnectAttempted = true;
                await DisconnectActiveConnectorUnderLockAsync(cancellationToken).ConfigureAwait(false);
                previousConnectorDisconnected = true;
            }

            // Install/repair the official signed WireGuard for Windows package before
            // requesting its documented tunnel-service command. The vendor MSI is
            // staged with LifeLink's installed package and never opens its tray UI.
            await Task.Run(WireGuardDependencyInstaller.EnsureInstalled, cancellationToken).ConfigureAwait(false);

            WindowsWireGuardTunnelService.WriteProfile(pinnedConfiguration);
            wireGuardProfileWritten = true;
            var userSid = WindowsIdentity.GetCurrent().User?.Value;
            if (string.IsNullOrWhiteSpace(userSid))
                throw new UnauthorizedAccessException("Windows did not provide the current user's SID for secure WireGuard profile storage.");

            var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["wireGuardConfigPath"] = WindowsWireGuardTunnelService.ActiveConfigPath,
                ["requireIpv6DefaultRoute"] = parsed.IncludesIpv6DefaultRoute ? "true" : "false"
            };
            var profile = VpnProfileTranslator.Normalize(
                "WireGuard", pinnedAddress.ToString(), parsed.EndpointPort,
                "Imported WireGuard profile", parameters,
                VpnCredentialKind.PublicKey, country: "Imported profile",
                isFree: false, ipAddress: pinnedAddress.ToString());
            connector = new WindowsWireGuardConnector(
                profile.Endpoint, parsed.IncludesIpv6DefaultRoute);
            _activeConnector = connector;

            var executablePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executablePath))
                throw new IOException("Windows did not provide the LifeLink executable path required by the WireGuard service.");
            var expectedConfigSha256 = Convert.ToHexString(SHA256.HashData(pinnedConfiguration
                ?? throw new InvalidOperationException("The pinned WireGuard configuration is unavailable.")));
            var installScript = WindowsWireGuardTunnelService.BuildInstallScript(
                executablePath, WindowsWireGuardTunnelService.StagedConfigPath, userSid, expectedConfigSha256);
            wireGuardSetupAttempted = true;
            await _killSwitch.EnableAsync(
                pinnedAddress.ToString(), connector.ConnectionName, VpnProtocol.WireGuard,
                profile.Endpoint.Port, cancellationToken,
                installScript, WindowsWireGuardTunnelService.BuildStopScript()).ConfigureAwait(false);

            await connector.ConnectAsync(profile, cancellationToken).ConfigureAwait(false);
            StartRouteMonitor(connector, "imported WireGuard profile");
            Set("connected",
                "The official WireGuard for Windows tunnel service completed an authenticated peer handshake and its full-tunnel routes are active. The endpoint is pinned to " +
                pinnedAddress + "; Windows firewall protection remains scoped to wired/wireless adapters and limits the relay exception to the configured WireGuard UDP port; full DNS leak protection is not yet independently packet-verified.");
        }
        catch (Exception ex)
        {
            if (wireGuardSetupAttempted && _killSwitch.IsActive)
            {
                try
                {
                    await _killSwitch.DisableAsync(
                        cancellationToken, WindowsWireGuardTunnelService.BuildStopScript()).ConfigureAwait(false);
                    _activeConnector = null;
                }
                catch (Exception cleanupError)
                {
                    _activeConnector = connector;
                    Set("error", "WireGuard setup failed and safe tunnel teardown could not be confirmed. The firewall lock remains active; use Disconnect to recover. " + cleanupError.Message);
                    throw new AggregateException("LifeLink retained the WireGuard firewall lock because tunnel teardown could not be verified.", ex, cleanupError);
                }
            }
            else
            {
                if (previousConnectorDisconnected || wireGuardProfileWritten)
                    _activeConnector = null;
                // The elevated installer copies the profile into its protected ProgramData root.
                // The user-owned staging copy is deleted in finally below.
            }

            var previousConnectionStillActive =
                !previousConnectorDisconnectAttempted && !wireGuardProfileWritten && _activeConnector is not null;
            Set(previousConnectionStillActive ? previousStatus : "error",
                previousConnectionStillActive
                    ? "The new WireGuard profile could not be imported; the existing VPN connection was left unchanged. " + ex.Message
                    : "LifeLink could not connect the imported WireGuard profile: " + ex.Message);
            throw;
        }
        finally
        {
            if (pinnedConfiguration is not null)
                CryptographicOperations.ZeroMemory(pinnedConfiguration);
            if (wireGuardProfileWritten)
                WindowsWireGuardTunnelService.DeleteStagedProfile();
            _activeConnectCancellation = null;
            _connectionLock.Release();
        }
    }

    private async Task DisconnectActiveConnectorUnderLockAsync(CancellationToken cancellationToken)
    {
        await StopRouteMonitorAsync().ConfigureAwait(false);
        if (_activeConnector is WindowsWireGuardConnector)
        {
            await _killSwitch.DisableAsync(
                cancellationToken, WindowsWireGuardTunnelService.BuildStopScript()).ConfigureAwait(false);
            WindowsWireGuardTunnelService.DeleteStagedProfile();
            _activeConnector = null;
            return;
        }

        await _activeConnector!.DisconnectAsync(cancellationToken).ConfigureAwait(false);
        _activeConnector = null;
        if (_killSwitch.IsActive)
            await _killSwitch.DisableAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task DisconnectAsync() => DisconnectAsync(CancellationToken.None);

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        _activeConnectCancellation?.Cancel();
        await _connectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_activeConnector is null && !_killSwitch.IsActive)
            {
                await StopRouteMonitorAsync().ConfigureAwait(false);
                Set("disconnected", "No LifeLink VPN connection or kill-switch policy is active.");
                return;
            }

            Set("disconnecting", _activeConnector is null
                ? "LifeLink is removing a previously retained Windows firewall kill-switch policy…"
                : "LifeLink is asking Windows to disconnect the native VPN tunnel…");
            await StopRouteMonitorAsync().ConfigureAwait(false);
            if (_activeConnector is WindowsWireGuardConnector)
            {
                await _killSwitch.DisableAsync(
                    cancellationToken, WindowsWireGuardTunnelService.BuildStopScript()).ConfigureAwait(false);
                _activeConnector = null;
            }
            else if (_activeConnector is not null)
            {
                await _activeConnector.DisconnectAsync(cancellationToken).ConfigureAwait(false);
                _activeConnector = null;
                if (_killSwitch.IsActive)
                    await _killSwitch.DisableAsync(cancellationToken).ConfigureAwait(false);
            }
            else if (_killSwitch.IsActive)
            {
                var orphanedConnectionName = _killSwitch.GetPersistedConnectionName();
                if (string.IsNullOrWhiteSpace(orphanedConnectionName))
                    throw new IOException("The retained firewall lock does not contain a valid LifeLink VPN profile name. The kill switch was left installed for manual recovery.");
                if (orphanedConnectionName.StartsWith("LifeLinkWG-", StringComparison.Ordinal))
                    await _killSwitch.DisableAsync(
                        cancellationToken, WindowsWireGuardTunnelService.BuildStopScript()).ConfigureAwait(false);
                else
                {
                    await WindowsRasVpnConnector.DisconnectNamedConnectionAsync(
                        orphanedConnectionName, cancellationToken).ConfigureAwait(false);
                    if (_killSwitch.IsActive)
                        await _killSwitch.DisableAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            if (_killSwitch.IsActive)
                await _killSwitch.DisableAsync(cancellationToken).ConfigureAwait(false);
            Set("disconnected", "Windows confirmed the LifeLink VPN tunnel is disconnected and its firewall kill-switch policy has been removed.");
        }
        catch (Exception ex)
        {
            Set("error", "LifeLink could not confirm VPN disconnection: " + ex.Message);
            throw;
        }
        finally
        {
            WindowsWireGuardTunnelService.DeleteStagedProfile();
            _connectionLock.Release();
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
                    PublishTrafficCounters(connector);
                    continue;
                }

                // Ignore one transient PowerShell/RAS query failure. Two
                // consecutive failed checks are enough to mark route protection unknown.
                consecutiveRouteFailures++;
                if (consecutiveRouteFailures < 2) continue;
                Set("error", "LifeLink detected that the native VPN tunnel's verified IPv4 default route was lost for " +
                    country + ". Its Windows firewall kill-switch policy remains installed: public IPv4 traffic except the selected relay's permitted VPN transport, all off-tunnel IPv6, and DNS to every other destination are blocked on wired/wireless interfaces. Use Disconnect to remove the policy after the tunnel is down.");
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

    private void PublishTrafficCounters(IVpnProtocolConnector connector)
    {
        var interfaceAlias = connector switch
        {
            WindowsWireGuardConnector => WindowsWireGuardTunnelService.AdapterName,
            WindowsRasVpnConnector ras => ras.ConnectionName,
            _ => null
        };
        if (string.IsNullOrWhiteSpace(interfaceAlias)) return;
        try
        {
            var networkInterface = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(item => string.Equals(item.Name, interfaceAlias, StringComparison.OrdinalIgnoreCase));
            if (networkInterface is null) return;
            var statistics = networkInterface.GetIPStatistics();
            TrafficUpdated?.Invoke(Math.Max(0, statistics.BytesReceived), Math.Max(0, statistics.BytesSent));
        }
        catch
        {
            // Telemetry is informational; a transient counter query must never affect tunnel protection.
        }
    }

    private void Set(string status, string message)
    {
        if (status is "connecting" or "disconnected" or "error") _connectedSinceUtc = null;
        else if (status == "connected") _connectedSinceUtc ??= DateTime.UtcNow;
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
    }
}
