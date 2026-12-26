using System.Net;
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
/// omits protocol availability and SSTP's per-server hostname/port.
/// A row is returned only when the official page explicitly advertises MS-SSTP.
/// </summary>
internal sealed class VpnGateSstpDirectory : IVpnServerDirectory
{
    private const string DirectoryUrl = "https://www.vpngate.net/en/";
    private const int MaximumResponseBytes = 8 * 1024 * 1024;
    private static readonly HttpClient Client = CreateClient();

    public string Name => "VPN Gate (official MS-SSTP directory)";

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
            var text = WebUtility.HtmlDecode(Regex.Replace(row.Groups[1].Value, @"<[^>]+>", " "));
            text = Regex.Replace(text, @"\s+", " ").Trim();

            // Do not infer SSTP support from the generic VPN Gate CSV record.
            // The official HTML row must contain the MS-SSTP column's explicit
            // "SSTP Hostname" value, including any non-standard TCP port.
            var sstp = Regex.Match(text,
                @"SSTP\s*Hostname\s*:\s*(?<host>(?:[a-z0-9-]+\.)+[a-z]{2,})(?::(?<port>\d{1,5}))?",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!sstp.Success) continue;

            var server = Regex.Match(text,
                @"^(?<country>.+?)\s+(?<ddns>(?:[a-z0-9-]+\.)+[a-z]{2,})\s+(?<ip>(?:\d{1,3}\.){3}\d{1,3})\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!server.Success) continue;

            var host = sstp.Groups["host"].Value.TrimEnd('.');
            var port = sstp.Groups["port"].Success
                ? int.Parse(sstp.Groups["port"].Value, System.Globalization.CultureInfo.InvariantCulture)
                : 443;
            if (port is < 1 or > 65535 || !VpnConnectorRegistry.IsSafePublicEndpoint(host, port))
                continue;

            var country = server.Groups["country"].Value.Trim();
            var id = $"sstp:{host}:{port}";
            endpoints[id] = new VpnEndpoint(
                id, host, port, VpnProtocol.Sstp, "VPN Gate official server list",
                country, IsFree: true, OperatorVerified: false);
        }

        return endpoints.Values
            .OrderBy(endpoint => endpoint.Country, StringComparer.OrdinalIgnoreCase)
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
