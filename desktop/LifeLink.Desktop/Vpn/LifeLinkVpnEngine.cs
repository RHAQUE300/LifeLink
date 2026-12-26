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

        var result = await RunProcessAsync(
            Path.Combine(Environment.SystemDirectory, "rasdial.exe"),
            new[] { _entryName, PublicRelayUsername, PublicRelayPassword },
            cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new IOException("Windows could not establish the SSTP connection. " + SafeOutput(result.Output));

        if (!await IsConnectedAsync(cancellationToken).ConfigureAwait(false))
            throw new IOException("Windows did not confirm that the SSTP tunnel is connected.");
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return;
        var result = await RunProcessAsync(
            Path.Combine(Environment.SystemDirectory, "rasdial.exe"),
            new[] { _entryName, "/disconnect" },
            cancellationToken).ConfigureAwait(false);

        if (await IsConnectedAsync(cancellationToken).ConfigureAwait(false))
            throw new IOException("Windows still reports the LifeLink SSTP connection as active. " + SafeOutput(result.Output));
    }

    public async Task<bool> IsConnectedAsync(CancellationToken cancellationToken)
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

        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        var output = (await stdout.ConfigureAwait(false)) + Environment.NewLine + (await stderr.ConfigureAwait(false));
        return (process.ExitCode, output);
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
            Set("connected", "Windows confirmed that LifeLink's native SSTP tunnel is connected to " + country + ".");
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
    }
}
