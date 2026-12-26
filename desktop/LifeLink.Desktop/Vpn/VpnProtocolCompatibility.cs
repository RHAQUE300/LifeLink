using System.Collections.ObjectModel;
using System.Net;

namespace LifeLink.Desktop.Vpn;

/// <summary>Protocol identifiers understood by LifeLink's connector layer.</summary>
internal enum VpnProtocol
{
    WireGuard,
    SoftEther,
    Ikev2,
    Sstp,
    L2tpIpsec,
    OpenVpn
}

internal enum VpnCredentialKind { None, UsernamePassword, Certificate, PublicKey, PreSharedKey }

internal sealed record VpnEndpoint(
    string Id,
    string Host,
    int Port,
    VpnProtocol Protocol,
    string Source,
    string? Country = null,
    bool IsFree = false,
    bool OperatorVerified = false);

/// <summary>
/// Canonical, protocol-neutral representation. Secrets are deliberately held
/// separately from displayable metadata and must never be written to logs.
/// </summary>
internal sealed record VpnConnectionProfile(
    VpnEndpoint Endpoint,
    VpnCredentialKind CredentialKind,
    IReadOnlyDictionary<string, string> Parameters,
    string? Username = null,
    string? Secret = null);

internal sealed record VpnProtocolDescriptor(
    VpnProtocol Protocol,
    string DisplayName,
    IReadOnlySet<int> CommonPorts,
    IReadOnlySet<VpnCredentialKind> CredentialKinds,
    bool SupportsConfigurationImport);

internal interface IVpnProtocolConnector
{
    VpnProtocol Protocol { get; }
    Task ConnectAsync(VpnConnectionProfile profile, CancellationToken cancellationToken);
    Task DisconnectAsync(CancellationToken cancellationToken);
    Task<bool> IsConnectedAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Registry and compatibility boundary. A directory entry is never assumed
/// connectable merely because its address is reachable; an installed connector
/// must explicitly advertise support for its protocol.
/// </summary>
internal sealed class VpnConnectorRegistry
{
    private readonly Dictionary<VpnProtocol, IVpnProtocolConnector> _connectors = new();

    public static IReadOnlyList<VpnProtocolDescriptor> Catalog { get; } =
        new ReadOnlyCollection<VpnProtocolDescriptor>(new[]
        {
            Descriptor(VpnProtocol.WireGuard, "WireGuard", new[] { 51820 }, VpnCredentialKind.PublicKey),
            Descriptor(VpnProtocol.SoftEther, "SoftEther", new[] { 443, 992, 1194, 5555 }, VpnCredentialKind.UsernamePassword, VpnCredentialKind.Certificate),
            Descriptor(VpnProtocol.Ikev2, "IKEv2/IPsec", new[] { 500, 4500 }, VpnCredentialKind.Certificate, VpnCredentialKind.UsernamePassword),
            Descriptor(VpnProtocol.Sstp, "SSTP", new[] { 443 }, VpnCredentialKind.Certificate, VpnCredentialKind.UsernamePassword),
            Descriptor(VpnProtocol.L2tpIpsec, "L2TP/IPsec", new[] { 500, 1701, 4500 }, VpnCredentialKind.PreSharedKey, VpnCredentialKind.UsernamePassword),
            // Recognised only for migration/import diagnostics. There is
            // intentionally no connector implementation or runtime dependency.
            Descriptor(VpnProtocol.OpenVpn, "OpenVPN (unsupported)", new[] { 1194 }, VpnCredentialKind.Certificate, VpnCredentialKind.UsernamePassword)
        });

    public IReadOnlyCollection<VpnProtocol> AvailableProtocols => _connectors.Keys.ToArray();

    public void Register(IVpnProtocolConnector connector)
    {
        ArgumentNullException.ThrowIfNull(connector);
        if (connector.Protocol == VpnProtocol.OpenVpn)
            throw new NotSupportedException("LifeLink does not implement or launch the OpenVPN application or runtime.");
        if (!_connectors.TryAdd(connector.Protocol, connector))
            throw new InvalidOperationException($"A connector for {connector.Protocol} is already registered.");
    }

    public bool CanConnect(VpnEndpoint endpoint) =>
        endpoint.Protocol != VpnProtocol.OpenVpn && _connectors.ContainsKey(endpoint.Protocol);

    public IVpnProtocolConnector GetConnector(VpnProtocol protocol) =>
        _connectors.TryGetValue(protocol, out var connector)
            ? connector
            : throw new NotSupportedException($"LifeLink has no installed {protocol} connector.");

    public static bool TryParseProtocol(string? value, out VpnProtocol protocol)
    {
        var normalized = (value ?? string.Empty).Trim().Replace("-", "").Replace("_", "").ToLowerInvariant();
        protocol = normalized switch
        {
            "wireguard" or "wg" => VpnProtocol.WireGuard,
            "softether" or "se" => VpnProtocol.SoftEther,
            "ikev2" or "ikev2ipsec" => VpnProtocol.Ikev2,
            "sstp" => VpnProtocol.Sstp,
            "l2tp" or "l2tpipsec" => VpnProtocol.L2tpIpsec,
            "openvpn" or "ovpn" => VpnProtocol.OpenVpn,
            _ => (VpnProtocol)(-1)
        };
        return Enum.IsDefined(protocol);
    }

    public static bool IsSafePublicEndpoint(string host, int port)
    {
        if (port is < 1 or > 65535) return false;
        if (Uri.CheckHostName(host) == UriHostNameType.Dns)
            return host.Length <= 253 && !host.EndsWith('.', StringComparison.Ordinal);
        return IPAddress.TryParse(host, out var address) &&
               !IPAddress.IsLoopback(address) &&
               !address.IsIPv6LinkLocal &&
               !address.IsIPv6Multicast &&
               !address.IsIPv4MappedToIPv6;
    }

    private static VpnProtocolDescriptor Descriptor(VpnProtocol protocol, string name, int[] ports, params VpnCredentialKind[] credentials) =>
        new(protocol, name, ports.ToHashSet(), credentials.ToHashSet(), SupportsConfigurationImport: true);
}

/// <summary>
/// Converts provider-specific metadata into a canonical endpoint/profile.
/// This is deliberately not a protocol tunnel translator: incompatible wire
/// protocols cannot be converted by rewriting a configuration file.
/// </summary>
internal static class VpnProfileTranslator
{
    public static VpnConnectionProfile Normalize(
        string protocolName,
        string host,
        int port,
        string source,
        IReadOnlyDictionary<string, string>? parameters = null,
        VpnCredentialKind credentialKind = VpnCredentialKind.None,
        string? username = null,
        string? secret = null,
        string? country = null,
        bool isFree = false)
    {
        if (!VpnConnectorRegistry.TryParseProtocol(protocolName, out var protocol))
            throw new NotSupportedException("The server advertises an unknown VPN protocol.");
        if (protocol == VpnProtocol.OpenVpn)
            throw new NotSupportedException("OpenVPN endpoints are intentionally excluded from LifeLink.");
        if (!VpnConnectorRegistry.IsSafePublicEndpoint(host, port))
            throw new ArgumentException("The server endpoint is invalid.", nameof(host));

        var descriptor = VpnConnectorRegistry.Catalog.Single(x => x.Protocol == protocol);
        if (!descriptor.CommonPorts.Contains(port) && port is not (80 or 443 or 1194 or 51820))
            throw new ArgumentException("The advertised port is not recognised for this protocol.", nameof(port));
        if (!descriptor.CredentialKinds.Contains(credentialKind))
            throw new ArgumentException("The supplied authentication type is incompatible with this protocol.", nameof(credentialKind));

        return new VpnConnectionProfile(
            new VpnEndpoint($"{protocol}:{host}:{port}", host, port, protocol,
                string.IsNullOrWhiteSpace(source) ? "Unknown directory" : source.Trim(),
                country, isFree),
            credentialKind,
            new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(parameters ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase)),
            username,
            secret);
    }
}
