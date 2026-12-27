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
    L2tpIpsec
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
    bool OperatorVerified = false,
    string? IpAddress = null);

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
    private readonly Dictionary<VpnProtocol, Func<VpnEndpoint, IVpnProtocolConnector>> _connectors = new();

    public static IReadOnlyList<VpnProtocolDescriptor> Catalog { get; } =
        new ReadOnlyCollection<VpnProtocolDescriptor>(new[]
        {
            new VpnProtocolDescriptor(VpnProtocol.WireGuard, "WireGuard", new[] { 51820 }.ToHashSet(),
                new[] { VpnCredentialKind.PublicKey }.ToHashSet(), SupportsConfigurationImport: true),
            Descriptor(VpnProtocol.SoftEther, "SoftEther", new[] { 443, 992, 1194, 5555 }, VpnCredentialKind.UsernamePassword, VpnCredentialKind.Certificate),
            Descriptor(VpnProtocol.Ikev2, "IKEv2/IPsec", new[] { 500, 4500 }, VpnCredentialKind.Certificate, VpnCredentialKind.UsernamePassword),
            Descriptor(VpnProtocol.Sstp, "SSTP", new[] { 443 }, VpnCredentialKind.Certificate, VpnCredentialKind.UsernamePassword),
            Descriptor(VpnProtocol.L2tpIpsec, "L2TP/IPsec", new[] { 500, 1701, 4500 }, VpnCredentialKind.PreSharedKey, VpnCredentialKind.UsernamePassword)
        });

    public IReadOnlyCollection<VpnProtocol> AvailableProtocols => _connectors.Keys.ToArray();

    public void Register(VpnProtocol protocol, Func<VpnEndpoint, IVpnProtocolConnector> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (!Catalog.Any(descriptor => descriptor.Protocol == protocol))
            throw new NotSupportedException($"LifeLink has no compatibility descriptor for {protocol}.");
        if (!_connectors.TryAdd(protocol, factory))
            throw new InvalidOperationException($"A connector for {protocol} is already registered.");
    }

    public bool CanConnect(VpnEndpoint endpoint) =>
        _connectors.ContainsKey(endpoint.Protocol);

    public IVpnProtocolConnector CreateConnector(VpnEndpoint endpoint)
    {
        if (!_connectors.TryGetValue(endpoint.Protocol, out var factory))
            throw new NotSupportedException($"LifeLink has no installed {endpoint.Protocol} connector.");
        var connector = factory(endpoint);
        if (connector.Protocol != endpoint.Protocol)
            throw new InvalidOperationException("A VPN connector factory returned a mismatched protocol implementation.");
        return connector;
    }

    public static bool TryParseProtocol(string? value, out VpnProtocol protocol)
    {
        var normalized = string.Concat((value ?? string.Empty).Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant));
        protocol = normalized switch
        {
            "wireguard" or "wg" => VpnProtocol.WireGuard,
            "softether" or "se" => VpnProtocol.SoftEther,
            "ikev2" or "ikev2ipsec" => VpnProtocol.Ikev2,
            "sstp" => VpnProtocol.Sstp,
            "l2tp" or "l2tpipsec" or "l2tp/ipsec" => VpnProtocol.L2tpIpsec,
            _ => (VpnProtocol)(-1)
        };
        return Enum.IsDefined(protocol);
    }

    public static bool IsSafePublicEndpoint(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host) || port is < 1 or > 65535) return false;
        host = host.Trim();
        if (Uri.CheckHostName(host) == UriHostNameType.Dns)
        {
            var normalized = host.TrimEnd('.').ToLowerInvariant();
            return normalized.Length <= 253 &&
                   normalized.Contains(".", StringComparison.Ordinal) &&
                   !normalized.Equals("localhost", StringComparison.Ordinal) &&
                   !normalized.EndsWith(".localhost", StringComparison.Ordinal) &&
                   !normalized.EndsWith(".local", StringComparison.Ordinal) &&
                   !normalized.EndsWith(".internal", StringComparison.Ordinal) &&
                   !normalized.EndsWith(".lan", StringComparison.Ordinal) &&
                   !normalized.EndsWith(".home.arpa", StringComparison.Ordinal);
        }

        if (!IPAddress.TryParse(host, out var address) || IPAddress.IsLoopback(address)) return false;
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] != 0 && b[0] != 10 && b[0] != 127 && b[0] < 224 &&
                   !(b[0] == 100 && b[1] is >= 64 and <= 127) &&
                   !(b[0] == 169 && b[1] == 254) &&
                   !(b[0] == 172 && b[1] is >= 16 and <= 31) &&
                   !(b[0] == 192 && b[1] == 168) &&
                   !(b[0] == 192 && b[1] == 0) &&
                   !(b[0] == 192 && b[1] == 2) &&
                   !(b[0] == 198 && b[1] is 18 or 19) &&
                   !(b[0] == 198 && b[1] == 51 && b[2] == 100) &&
                   !(b[0] == 203 && b[1] == 0 && b[2] == 113);
        }

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            // Accept only globally routable unicast space. This rejects
            // unspecified, loopback, ULA, link-local, multicast, IPv4-mapped,
            // documentation, Teredo and deprecated 6to4 addresses.
            return (b[0] & 0xE0) == 0x20 &&
                   !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8) &&
                   !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00) &&
                   !(b[0] == 0x20 && b[1] == 0x02);
        }

        return false;
    }

    private static VpnProtocolDescriptor Descriptor(VpnProtocol protocol, string name, int[] ports, params VpnCredentialKind[] credentials) =>
        new(protocol, name, ports.ToHashSet(), credentials.ToHashSet(), SupportsConfigurationImport: false);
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
        bool isFree = false,
        string? ipAddress = null)
    {
        if (!VpnConnectorRegistry.TryParseProtocol(protocolName, out var protocol))
            throw new NotSupportedException("The server advertises an unknown VPN protocol.");
        if (!VpnConnectorRegistry.IsSafePublicEndpoint(host, port))
            throw new ArgumentException("The server endpoint is invalid.", nameof(host));
        if (!string.IsNullOrWhiteSpace(ipAddress) &&
            !VpnConnectorRegistry.IsSafePublicEndpoint(ipAddress, port))
            throw new ArgumentException("The published relay IP address is invalid.", nameof(ipAddress));

        var descriptor = VpnConnectorRegistry.Catalog.Single(x => x.Protocol == protocol);
        if (protocol is not (VpnProtocol.Sstp or VpnProtocol.WireGuard) &&
            !descriptor.CommonPorts.Contains(port) && port is not (80 or 443 or 1194 or 51820))
            throw new ArgumentException("The advertised port is not recognised for this protocol.", nameof(port));
        if (!descriptor.CredentialKinds.Contains(credentialKind))
            throw new ArgumentException("The supplied authentication type is incompatible with this protocol.", nameof(credentialKind));

        return new VpnConnectionProfile(
            new VpnEndpoint($"{protocol}:{host}:{port}", host, port, protocol,
                string.IsNullOrWhiteSpace(source) ? "Unknown directory" : source.Trim(),
                country, isFree, IpAddress: ipAddress),
            credentialKind,
            new ReadOnlyDictionary<string, string>(
                (parameters ?? new Dictionary<string, string>()).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase)),
            username,
            secret);
    }
}
