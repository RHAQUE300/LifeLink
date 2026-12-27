using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace LifeLink.Desktop.Vpn;

internal interface IVpnServerDirectory
{
    string Name { get; }
    Task<IReadOnlyList<VpnEndpoint>> DiscoverAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Reads VPN Gate's official server-list HTML because its compact CSV feed
/// omits protocol availability and SSTP's per-server hostname/port. Each
/// protocol is emitted only when that row explicitly advertises it.
/// </summary>
internal sealed class VpnGateSstpDirectory : IVpnServerDirectory
{
    private const string DirectoryUrl = "https://www.vpngate.net/en/";
    private const int MaximumResponseBytes = 8 * 1024 * 1024;
    private static readonly HttpClient Client = CreateClient();

    public string Name => "VPN Gate (official protocol directory)";

    public async Task<IReadOnlyList<VpnEndpoint>> DiscoverAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var response = await Client.GetAsync(DirectoryUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
            throw new InvalidDataException("The VPN Gate directory response exceeded the size limit.");

        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[32 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, timeout.Token).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > MaximumResponseBytes)
                throw new InvalidDataException("The VPN Gate directory response exceeded the size limit.");
            buffer.Write(chunk, 0, read);
        }

        var html = Encoding.UTF8.GetString(buffer.ToArray());
        return ParseHtml(html);
    }

    internal static IReadOnlyList<VpnEndpoint> ParseHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return Array.Empty<VpnEndpoint>();

        var endpoints = new Dictionary<string, VpnEndpoint>(StringComparer.OrdinalIgnoreCase);
        foreach (Match row in Regex.Matches(html, @"<tr\b[^>]*>(.*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            var rawRow = row.Groups[1].Value;
            var text = WebUtility.HtmlDecode(Regex.Replace(rawRow, @"<[^>]+>", " "));
            text = Regex.Replace(text, @"\s+", " ").Trim();

            var server = Regex.Match(text,
                @"^(?<country>.+?)\s+(?<ddns>(?:[a-z0-9-]+\.)+[a-z]{2,})\s+(?<ip>(?:\d{1,3}\.){3}\d{1,3})\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!server.Success) continue;

            var country = server.Groups["country"].Value.Trim();
            var ddns = server.Groups["ddns"].Value.TrimEnd('.');
            var ip = server.Groups["ip"].Value;
            if (!VpnConnectorRegistry.IsSafePublicEndpoint(ddns, 443) ||
                !VpnConnectorRegistry.IsSafePublicEndpoint(ip, 443))
                continue;

            // The L2TP column is explicit in the official table. Do not infer
            // availability merely because the same relay advertises SSTP.
            var supportsL2tp = Regex.IsMatch(text,
                @"L2TP/IPsec\s*Connect\s+guide",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (supportsL2tp)
            {
                const int l2tpPort = 500;
                var l2tpId = $"l2tp:{ddns}:{l2tpPort}";
                endpoints[l2tpId] = new VpnEndpoint(
                    l2tpId, ddns, l2tpPort, VpnProtocol.L2tpIpsec,
                    "VPN Gate official server list", country,
                    IsFree: true, OperatorVerified: false, IpAddress: ip);
            }

            // SSTP requires the exact per-server TLS hostname and TCP port
            // published in the MS-SSTP column, not the generic DDNS/IP pair.
            var sstp = Regex.Match(text,
                @"SSTP\s*Hostname\s*:\s*(?<host>(?:[a-z0-9-]+\.)+[a-z]{2,})(?::(?<port>\d{1,5}))?",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!sstp.Success) continue;

            var host = sstp.Groups["host"].Value.TrimEnd('.');
            var port = sstp.Groups["port"].Success
                ? int.Parse(sstp.Groups["port"].Value, System.Globalization.CultureInfo.InvariantCulture)
                : 443;
            if (port is < 1 or > 65535 || !VpnConnectorRegistry.IsSafePublicEndpoint(host, port))
                continue;

            var sstpId = $"sstp:{host}:{port}";
            endpoints[sstpId] = new VpnEndpoint(
                sstpId, host, port, VpnProtocol.Sstp,
                "VPN Gate official server list", country,
                IsFree: true, OperatorVerified: false, IpAddress: ip);
        }

        return endpoints.Values
            .OrderBy(endpoint => endpoint.Country, StringComparer.OrdinalIgnoreCase)
            .ThenBy(endpoint => endpoint.Protocol)
            .ThenBy(endpoint => endpoint.Host, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("LifeLink-VPN/1.0 (+https://github.com/RHAQUE300/LifeLink)");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html");
        return client;
    }
}

/// <summary>Aggregates only explicitly supported, protocol-labelled directories.</summary>
internal sealed class VpnServerDirectory
{
    private readonly IReadOnlyList<IVpnServerDirectory> _sources;
    private readonly VpnConnectorRegistry _connectors;

    public VpnServerDirectory(IEnumerable<IVpnServerDirectory> sources, VpnConnectorRegistry connectors)
    {
        _sources = sources.ToArray();
        _connectors = connectors;
    }

    public async Task<IReadOnlyList<VpnEndpoint>> DiscoverCompatibleAsync(CancellationToken cancellationToken)
    {
        var results = new List<VpnEndpoint>();
        foreach (var source in _sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var endpoints = await source.DiscoverAsync(cancellationToken).ConfigureAwait(false);
                results.AddRange(endpoints.Where(endpoint =>
                    VpnConnectorRegistry.IsSafePublicEndpoint(endpoint.Host, endpoint.Port) &&
                    _connectors.CanConnect(endpoint)));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch
            {
                // One unreliable public directory must not prevent other
                // independent directories from returning compatible servers.
            }
        }

        return results
            .GroupBy(endpoint => endpoint.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderByDescending(endpoint => endpoint.OperatorVerified)
            .ThenBy(endpoint => endpoint.Country, StringComparer.OrdinalIgnoreCase)
            .ThenBy(endpoint => endpoint.Host, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
