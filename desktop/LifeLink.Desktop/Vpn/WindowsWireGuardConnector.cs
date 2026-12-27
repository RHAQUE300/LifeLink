using System.Security.Cryptography;
using System.Text;

namespace LifeLink.Desktop.Vpn;

/// <summary>
/// LifeLink's protocol adapter for the official WireGuard for Windows tunnel service.
/// The upstream application owns the service and driver; this class only observes
/// service, route and authenticated peer-handshake state.
/// </summary>
internal sealed class WindowsWireGuardConnector : IVpnProtocolConnector
{
    private readonly VpnEndpoint _endpoint;
    private readonly bool _requireIpv6DefaultRoute;

    public VpnProtocol Protocol => VpnProtocol.WireGuard;
    public string ConnectionName { get; }

    public WindowsWireGuardConnector(VpnEndpoint endpoint, bool requireIpv6DefaultRoute)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (endpoint.Protocol != VpnProtocol.WireGuard ||
            !VpnConnectorRegistry.IsSafePublicEndpoint(endpoint.IpAddress ?? endpoint.Host, endpoint.Port))
            throw new ArgumentException("The official WireGuard connector requires a validated public endpoint.", nameof(endpoint));

        _endpoint = endpoint;
        _requireIpv6DefaultRoute = requireIpv6DefaultRoute;
        var identity = (endpoint.IpAddress ?? endpoint.Host).Trim().ToLowerInvariant() + ":" +
                       endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        ConnectionName = "LifeLinkWG-" + Convert.ToHexString(digest.AsSpan(0, 6));
    }

    public async Task ConnectAsync(VpnConnectionProfile profile, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The official WireGuard tunnel service requires Windows.");
        if (profile.Endpoint.Protocol != VpnProtocol.WireGuard ||
            profile.CredentialKind != VpnCredentialKind.PublicKey ||
            profile.Endpoint.Port != _endpoint.Port ||
            !string.Equals(profile.Endpoint.IpAddress ?? profile.Endpoint.Host,
                _endpoint.IpAddress ?? _endpoint.Host, StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("The imported WireGuard profile does not match the validated endpoint.");

        // The official tunnel service is installed by the elevated firewall setup
        // before this connector is called. Wait for its full-tunnel route, then
        // generate traffic and require a fresh authenticated peer handshake.
        var handshakeNotBefore = DateTime.UtcNow.AddSeconds(-30);
        var deadline = DateTime.UtcNow.AddSeconds(180);
        var handshakeTriggerSent = false;
        Exception? lastHandshakeError = null;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = await WindowsWireGuardTunnelService.GetConnectionStateAsync(
                _requireIpv6DefaultRoute, cancellationToken).ConfigureAwait(false);

            if (state == 2)
                throw new IOException("The official WireGuard tunnel service stopped before a verified peer handshake.");
            if (state == 0)
            {
                if (!handshakeTriggerSent)
                {
                    await WindowsWireGuardTunnelService.TriggerInitialHandshakeAsync(cancellationToken)
                        .ConfigureAwait(false);
                    handshakeTriggerSent = true;
                }

                try
                {
                    var handshake = WindowsWireGuardTunnelService.ReadPublishedPeerHandshakeTimeUtc();
                    if (handshake is not null &&
                        handshake.Value >= handshakeNotBefore &&
                        handshake.Value <= DateTime.UtcNow.AddSeconds(5) &&
                        DateTime.UtcNow - handshake.Value <= TimeSpan.FromMinutes(3))
                    {
                        var verifiedState = await WindowsWireGuardTunnelService.GetConnectionStateAsync(
                            _requireIpv6DefaultRoute, cancellationToken).ConfigureAwait(false);
                        if (verifiedState == 0) return;
                        if (verifiedState == 2)
                            throw new IOException("The official WireGuard tunnel service stopped after its peer handshake.");
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastHandshakeError = ex;
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
        }

        var detail = lastHandshakeError is null ? string.Empty : " Last status error: " + lastHandshakeError.Message;
        throw new TimeoutException("The official WireGuard tunnel did not produce a fresh authenticated peer handshake and verified full-tunnel route within 180 seconds." + detail);
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return;
        var result = await WindowsWireGuardTunnelService.RunPowerShellRawAsync(
            WindowsWireGuardTunnelService.BuildStopScript(), cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new IOException("The official WireGuard tunnel service could not be safely removed. " + result.Output);
    }

    public async Task<bool> IsConnectedAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var state = await WindowsWireGuardTunnelService.GetConnectionStateAsync(
            _requireIpv6DefaultRoute, cancellationToken).ConfigureAwait(false);
        return state switch
        {
            0 => true,
            1 or 2 => false,
            _ => throw new IOException("Windows could not verify the official WireGuard tunnel service and full-tunnel route.")
        };
    }
}
