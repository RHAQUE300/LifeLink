using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace LifeLink.Desktop.Vpn;

/// <summary>
/// A validated, single-peer full-tunnel WireGuard profile. Secret-bearing
/// configuration bytes are deliberately not exposed as a public property and
/// are cleared when the profile is disposed.
/// </summary>
internal sealed class ParsedWireGuardProfile : IDisposable
{
    private byte[]? _configurationUtf8;
    private readonly byte[] _endpointLineUtf8;

    internal ParsedWireGuardProfile(
        byte[] configurationUtf8,
        string endpointHost,
        int endpointPort,
        string[] interfaceAddresses,
        string[] dnsServers,
        bool includesIpv6DefaultRoute,
        string endpointLine)
    {
        _configurationUtf8 = configurationUtf8;
        _endpointLineUtf8 = Encoding.UTF8.GetBytes(endpointLine);
        EndpointHost = endpointHost;
        EndpointPort = endpointPort;
        InterfaceAddresses = Array.AsReadOnly(interfaceAddresses);
        DnsServers = Array.AsReadOnly(dnsServers);
        IncludesIpv6DefaultRoute = includesIpv6DefaultRoute;
    }

    public string EndpointHost { get; }
    public int EndpointPort { get; }
    public IReadOnlyList<string> InterfaceAddresses { get; }
    public IReadOnlyList<string> DnsServers { get; }
    public bool IncludesIpv6DefaultRoute { get; }

    /// <summary>
    /// Builds the documented WireGuardNT binary configuration block. The caller
    /// must zero the returned buffer after sending it to the native adapter API.
    /// This method only emits full-tunnel routes accepted by the strict parser.
    /// </summary>
    public byte[] CreateNativeConfiguration(IPAddress pinnedEndpoint)
    {
        ArgumentNullException.ThrowIfNull(pinnedEndpoint);
        if (pinnedEndpoint.AddressFamily != AddressFamily.InterNetwork ||
            !VpnConnectorRegistry.IsSafePublicEndpoint(pinnedEndpoint.ToString(), EndpointPort))
            throw new ArgumentException("The WireGuard endpoint must be pinned to a validated public IPv4 address.", nameof(pinnedEndpoint));

        var source = _configurationUtf8 ?? throw new ObjectDisposedException(nameof(ParsedWireGuardProfile));
        var values = ParseNormalizedOptions(Encoding.UTF8.GetString(source));
        var privateKey = DecodeKey(values.Interface["PrivateKey"]);
        var publicKey = DecodeKey(values.Peer["PublicKey"]);
        var hasPresharedKey = values.Peer.TryGetValue("PresharedKey", out var presharedText);
        var presharedKey = hasPresharedKey ? DecodeKey(presharedText!) : new byte[32];
        var listenPort = ParseNativeInteger(values.Interface.GetValueOrDefault("ListenPort"), 0, 65535);
        var keepalive = ParseNativeInteger(values.Peer.GetValueOrDefault("PersistentKeepalive"), 0, 65535);
        var allowedIpCount = IncludesIpv6DefaultRoute ? 2 : 1;
        const int interfaceSize = 80;
        const int peerSize = 136;
        const int allowedIpSize = 24;
        var result = new byte[interfaceSize + peerSize + allowedIpCount * allowedIpSize];
        try
        {
            // WIREGUARD_INTERFACE (8-byte aligned; 80 bytes on Windows).
            var interfaceFlags = 2u | 8u; // HAS_PRIVATE_KEY | REPLACE_PEERS
            if (values.Interface.ContainsKey("ListenPort")) interfaceFlags |= 4u;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(0, 4), interfaceFlags);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(4, 2), (ushort)listenPort);
            privateKey.CopyTo(result, 6);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(70, 4), 1u);

            // WIREGUARD_PEER (8-byte aligned; 136 bytes on Windows).
            const int peerOffset = interfaceSize;
            var peerFlags = 1u | 8u | 32u; // HAS_PUBLIC_KEY | HAS_ENDPOINT | REPLACE_ALLOWED_IPS
            if (hasPresharedKey) peerFlags |= 2u;
            if (values.Peer.ContainsKey("PersistentKeepalive")) peerFlags |= 4u;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(peerOffset, 4), peerFlags);
            publicKey.CopyTo(result, peerOffset + 8);
            if (hasPresharedKey) presharedKey.CopyTo(result, peerOffset + 40);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(peerOffset + 72, 2), (ushort)keepalive);

            // SOCKADDR_INET IPv4 endpoint: family, network-order port, address, padding.
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(peerOffset + 76, 2), 2);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(peerOffset + 78, 2), (ushort)EndpointPort);
            pinnedEndpoint.GetAddressBytes().CopyTo(result, peerOffset + 80);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(peerOffset + 128, 4), (uint)allowedIpCount);

            // WIREGUARD_ALLOWED_IP entries. AF_INET=2 and AF_INET6=23.
            var allowedOffset = interfaceSize + peerSize;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(allowedOffset + 16, 2), 2);
            result[allowedOffset + 18] = 0; // IPv4 /0.
            if (IncludesIpv6DefaultRoute)
            {
                allowedOffset += allowedIpSize;
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(allowedOffset + 16, 2), 23);
                result[allowedOffset + 18] = 0; // IPv6 /0.
            }
            return result;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(result);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateKey);
            CryptographicOperations.ZeroMemory(publicKey);
            CryptographicOperations.ZeroMemory(presharedKey);
        }
    }

    private static (Dictionary<string, string> Interface, Dictionary<string, string> Peer) ParseNormalizedOptions(string configuration)
    {
        var interfaceValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var peerValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var current = interfaceValues;
        foreach (var line in configuration.Split('\\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Equals("[Peer]", StringComparison.OrdinalIgnoreCase)) { current = peerValues; continue; }
            if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.Equals("[Interface]", StringComparison.OrdinalIgnoreCase)) continue;
            var separator = trimmed.IndexOf('=');
            if (separator > 0) current[trimmed[..separator].Trim()] = trimmed[(separator + 1)..].Trim();
        }
        return (interfaceValues, peerValues);
    }

    private static byte[] DecodeKey(string value)
    {
        var key = Convert.FromBase64String(value);
        if (key.Length != 32 || key.All(item => item == 0))
        {
            CryptographicOperations.ZeroMemory(key);
            throw new FormatException("A WireGuard key no longer matches the validated 32-byte format.");
        }
        return key;
    }

    private static int ParseNativeInteger(string? value, int min, int max)
    {
        if (value is null) return 0;
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < min || parsed > max)
            throw new FormatException("A WireGuard numeric option is outside its validated range.");
        return parsed;
    }

    /// <summary>
    /// Returns a short-lived copy of the profile with the outer endpoint pinned
    /// to one validated public IPv4 address for the firewall exception.
    /// The caller must zero the returned bytes after securely writing them.
    /// </summary>
    public byte[] CreatePinnedConfiguration(IPAddress endpointAddress)
    {
        ArgumentNullException.ThrowIfNull(endpointAddress);
        if (endpointAddress.AddressFamily != AddressFamily.InterNetwork ||
            !VpnConnectorRegistry.IsSafePublicEndpoint(endpointAddress.ToString(), EndpointPort))
            throw new ArgumentException("The pinned WireGuard endpoint must be a public IPv4 address.", nameof(endpointAddress));

        var source = _configurationUtf8 ?? throw new ObjectDisposedException(nameof(ParsedWireGuardProfile));
        var replacement = Encoding.UTF8.GetBytes("Endpoint = " + endpointAddress + ":" +
            EndpointPort.ToString(CultureInfo.InvariantCulture));
        var index = FindSequence(source, _endpointLineUtf8);
        if (index < 0)
        {
            CryptographicOperations.ZeroMemory(replacement);
            throw new InvalidOperationException("The validated WireGuard endpoint was not present in its normalized profile.");
        }

        var result = new byte[source.Length - _endpointLineUtf8.Length + replacement.Length];
        Buffer.BlockCopy(source, 0, result, 0, index);
        Buffer.BlockCopy(replacement, 0, result, index, replacement.Length);
        var suffixOffset = index + _endpointLineUtf8.Length;
        Buffer.BlockCopy(source, suffixOffset, result, index + replacement.Length,
            source.Length - suffixOffset);
        CryptographicOperations.ZeroMemory(replacement);
        return result;
    }

    public void Dispose()
    {
        var configuration = Interlocked.Exchange(ref _configurationUtf8, null);
        if (configuration is not null)
            CryptographicOperations.ZeroMemory(configuration);
        CryptographicOperations.ZeroMemory(_endpointLineUtf8);
    }

    private static int FindSequence(byte[] source, byte[] value)
    {
        if (value.Length == 0 || source.Length < value.Length) return -1;
        for (var start = 0; start <= source.Length - value.Length; start++)
        {
            var match = true;
            for (var offset = 0; offset < value.Length; offset++)
            {
                if (source[start + offset] == value[offset]) continue;
                match = false;
                break;
            }
            if (match) return start;
        }
        return -1;
    }
}

/// <summary>
/// Strict parser for a provider-supplied WireGuard profile. LifeLink initially
/// accepts one peer and full-tunnel IPv4 routing; hooks, custom tables and
/// unsupported options are rejected rather than silently ignored.
/// </summary>
internal static class WireGuardProfileParser
{
    private const int MaximumProfileBytes = 32 * 1024;
    private const int WireGuardKeyLength = 32;

    private static readonly HashSet<string> InterfaceOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "PrivateKey", "Address", "DNS", "ListenPort", "MTU"
    };

    private static readonly HashSet<string> PeerOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "PublicKey", "PresharedKey", "Endpoint", "AllowedIPs", "PersistentKeepalive"
    };

    public static ParsedWireGuardProfile Parse(string configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration))
            throw new ArgumentException("The WireGuard profile is empty.", nameof(configuration));
        if (configuration.Length > MaximumProfileBytes ||
            Encoding.UTF8.GetByteCount(configuration) > MaximumProfileBytes)
            throw new ArgumentException("The WireGuard profile exceeds the 32 KiB import limit.", nameof(configuration));
        if (configuration.IndexOf('\0') >= 0)
            throw new ArgumentException("The WireGuard profile contains an invalid null character.", nameof(configuration));

        var interfaceValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var peerValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;
        var interfaceSections = 0;
        var peerSections = 0;

        foreach (var rawLine in configuration.Replace("\r\n", "\n", StringComparison.Ordinal)
                     .Replace('\r', '\n').Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var comment = line.IndexOf('#');
            if (comment >= 0) line = line[..comment].Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                var section = line[1..^1].Trim();
                if (section.Equals("Interface", StringComparison.OrdinalIgnoreCase))
                {
                    if (++interfaceSections != 1)
                        throw new NotSupportedException("Only one WireGuard [Interface] section is supported.");
                    current = interfaceValues;
                }
                else if (section.Equals("Peer", StringComparison.OrdinalIgnoreCase))
                {
                    if (++peerSections != 1)
                        throw new NotSupportedException("Only one WireGuard [Peer] section is supported.");
                    current = peerValues;
                }
                else
                {
                    throw new NotSupportedException("The WireGuard profile contains an unsupported section.");
                }
                continue;
            }

            if (current is null)
                throw new FormatException("Every WireGuard option must belong to an [Interface] or [Peer] section.");
            var separator = line.IndexOf('=');
            if (separator <= 0)
                throw new FormatException("The WireGuard profile contains a malformed option.");
            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (key.Length == 0 || value.Length == 0)
                throw new FormatException("The WireGuard profile contains an empty option.");
            if (current == interfaceValues && !InterfaceOptions.Contains(key))
                throw new NotSupportedException("The WireGuard profile contains an unsupported interface option: " + key + ".");
            if (current == peerValues && !PeerOptions.Contains(key))
                throw new NotSupportedException("The WireGuard profile contains an unsupported peer option: " + key + ".");
            if (!current.TryAdd(key, value))
                throw new FormatException("The WireGuard profile contains a duplicate option: " + key + ".");
        }

        if (interfaceSections != 1 || peerSections != 1)
            throw new FormatException("The WireGuard profile must contain exactly one [Interface] and one [Peer] section.");

        var privateKey = Required(interfaceValues, "PrivateKey");
        var publicKey = Required(peerValues, "PublicKey");
        ValidateKey(privateKey, "interface private key");
        ValidateKey(publicKey, "peer public key");
        var presharedKey = Optional(peerValues, "PresharedKey");
        if (presharedKey is not null) ValidateKey(presharedKey, "peer preshared key");

        var interfaceAddresses = ParseInterfaceAddresses(Required(interfaceValues, "Address"));
        var dnsServers = ParseDnsServers(Optional(interfaceValues, "DNS"));
        var (endpointHost, endpointPort) = ParseEndpoint(Required(peerValues, "Endpoint"));
        var allowed = ParseAllowedIps(Required(peerValues, "AllowedIPs"));
        var includesIpv6Default = allowed.Contains("::/0", StringComparer.OrdinalIgnoreCase);
        if (!allowed.Contains("0.0.0.0/0", StringComparer.OrdinalIgnoreCase))
            throw new NotSupportedException("LifeLink's initial WireGuard connector requires full-tunnel IPv4 AllowedIPs (0.0.0.0/0).");

        var listenPort = ParseOptionalInteger(Optional(interfaceValues, "ListenPort"), "ListenPort", 0, 65535);
        var mtu = ParseOptionalInteger(Optional(interfaceValues, "MTU"), "MTU", 1280, 9000);
        var keepalive = ParseOptionalInteger(Optional(peerValues, "PersistentKeepalive"), "PersistentKeepalive", 0, 65535);

        var endpointLine = "Endpoint = " + endpointHost + ":" + endpointPort.ToString(CultureInfo.InvariantCulture);
        var builder = new StringBuilder();
        builder.AppendLine("[Interface]");
        builder.AppendLine("PrivateKey = " + privateKey);
        builder.AppendLine("Address = " + string.Join(", ", interfaceAddresses));
        if (dnsServers.Count > 0) builder.AppendLine("DNS = " + string.Join(", ", dnsServers));
        if (listenPort.HasValue) builder.AppendLine("ListenPort = " + listenPort.Value.ToString(CultureInfo.InvariantCulture));
        if (mtu.HasValue) builder.AppendLine("MTU = " + mtu.Value.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine();
        builder.AppendLine("[Peer]");
        builder.AppendLine("PublicKey = " + publicKey);
        if (presharedKey is not null) builder.AppendLine("PresharedKey = " + presharedKey);
        builder.AppendLine(endpointLine);
        builder.AppendLine("AllowedIPs = " + string.Join(", ", allowed));
        if (keepalive.HasValue) builder.AppendLine("PersistentKeepalive = " + keepalive.Value.ToString(CultureInfo.InvariantCulture));

        return new ParsedWireGuardProfile(
            Encoding.UTF8.GetBytes(builder.ToString()),
            endpointHost,
            endpointPort,
            interfaceAddresses.ToArray(),
            dnsServers.ToArray(),
            includesIpv6Default,
            endpointLine);
    }

    private static string Required(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new FormatException("The WireGuard profile is missing a required " + key + " option.");

    private static string? Optional(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value : null;

    private static void ValidateKey(string value, string description)
    {
        byte[] decoded;
        try { decoded = Convert.FromBase64String(value); }
        catch (FormatException) { throw new FormatException("The WireGuard " + description + " is not valid Base64."); }
        try
        {
            if (decoded.Length != WireGuardKeyLength || decoded.All(item => item == 0))
                throw new FormatException("The WireGuard " + description + " must decode to a non-zero 32-byte key.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(decoded);
        }
    }

    private static List<string> ParseInterfaceAddresses(string value)
    {
        var entries = ParseCsv(value);
        if (entries.Count is < 1 or > 4)
            throw new FormatException("The WireGuard Interface Address option must contain between one and four addresses.");
        var result = new List<string>();
        var families = new HashSet<AddressFamily>();
        foreach (var entry in entries)
        {
            var (address, prefix) = ParsePrefix(entry, "Interface Address");
            if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ||
                IPAddress.IsLoopback(address) || address.IsIPv6Multicast || address.IsIPv6LinkLocal ||
                (address.AddressFamily == AddressFamily.InterNetwork && address.GetAddressBytes()[0] >= 224))
                throw new ArgumentException("The WireGuard interface address is not a usable unicast address.");
            if (!families.Add(address.AddressFamily))
                throw new NotSupportedException("The initial WireGuard connector accepts at most one IPv4 and one IPv6 interface address.");
            result.Add(address + "/" + prefix.ToString(CultureInfo.InvariantCulture));
        }
        return result;
    }

    private static List<string> ParseDnsServers(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return new List<string>();
        var entries = ParseCsv(value);
        if (entries.Count > 4) throw new FormatException("The WireGuard DNS option contains too many servers.");
        var result = new List<string>();
        foreach (var entry in entries)
        {
            if (!IPAddress.TryParse(entry, out var address) ||
                address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ||
                IPAddress.IsLoopback(address) || address.IsIPv6Multicast || address.IsIPv6LinkLocal ||
                (address.AddressFamily == AddressFamily.InterNetwork && address.GetAddressBytes()[0] >= 224))
                throw new FormatException("The WireGuard DNS option must contain unicast IP addresses.");
            if (!result.Contains(address.ToString(), StringComparer.OrdinalIgnoreCase))
                result.Add(address.ToString());
        }
        return result;
    }

    private static List<string> ParseAllowedIps(string value)
    {
        var entries = ParseCsv(value);
        if (entries.Count == 0) throw new FormatException("The WireGuard peer must specify AllowedIPs.");
        var result = new List<string>();
        foreach (var entry in entries)
        {
            var (address, prefix) = ParsePrefix(entry, "AllowedIPs");
            var expected = address.AddressFamily == AddressFamily.InterNetwork
                ? prefix == 0 ? "0.0.0.0/0" : null
                : prefix == 0 ? "::/0" : null;
            if (expected is null)
                throw new NotSupportedException("LifeLink currently requires full-tunnel IPv4 and only optional full-tunnel IPv6 AllowedIPs.");
            if (!result.Contains(expected, StringComparer.OrdinalIgnoreCase)) result.Add(expected);
        }
        return result;
    }

    private static (IPAddress Address, int Prefix) ParsePrefix(string value, string option)
    {
        var separator = value.LastIndexOf('/');
        if (separator <= 0 || separator == value.Length - 1 ||
            !IPAddress.TryParse(value[..separator].Trim(), out var address) ||
            !int.TryParse(value[(separator + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var prefix))
            throw new FormatException("The WireGuard " + option + " option contains an invalid CIDR entry.");
        var maxPrefix = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (prefix < 0 || prefix > maxPrefix)
            throw new FormatException("The WireGuard " + option + " option contains an invalid prefix length.");
        return (address, prefix);
    }

    private static (string Host, int Port) ParseEndpoint(string value)
    {
        var separator = value.LastIndexOf(':');
        if (separator <= 0 || separator == value.Length - 1 || value.Contains('[') || value.Contains(']'))
            throw new FormatException("The initial WireGuard connector requires an IPv4 or DNS endpoint followed by a port.");
        var host = value[..separator].Trim().TrimEnd('.');
        if (!int.TryParse(value[(separator + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65535)
            throw new FormatException("The WireGuard endpoint port is invalid.");
        if (IPAddress.TryParse(host, out var address))
        {
            if (address.AddressFamily != AddressFamily.InterNetwork ||
                !VpnConnectorRegistry.IsSafePublicEndpoint(host, port))
                throw new ArgumentException("The WireGuard endpoint must be a public IPv4 address or DNS hostname.");
            return (address.ToString(), port);
        }
        if (!VpnConnectorRegistry.IsSafePublicEndpoint(host, port))
            throw new ArgumentException("The WireGuard endpoint must be a public IPv4 address or DNS hostname.");
        return (host, port);
    }

    private static int? ParseOptionalInteger(string? value, string option, int min, int max)
    {
        if (value is null) return null;
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ||
            parsed < min || parsed > max)
            throw new FormatException("The WireGuard " + option + " option is outside its supported range.");
        return parsed;
    }

    private static List<string> ParseCsv(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(item => item.Length > 0).ToList();
}
