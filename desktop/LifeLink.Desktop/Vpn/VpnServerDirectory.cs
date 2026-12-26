namespace LifeLink.Desktop.Vpn;

internal interface IVpnServerDirectory
{
    string Name { get; }
    Task<IReadOnlyList<VpnEndpoint>> DiscoverAsync(CancellationToken cancellationToken);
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
