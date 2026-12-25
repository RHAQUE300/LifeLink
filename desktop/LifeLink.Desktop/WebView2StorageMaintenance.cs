using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace LifeLink.Desktop;

/// <summary>
/// Performs conservative maintenance against the LifeLink WebView2 profile.
/// Persistent site data, cookies, service workers, and storage databases are
/// deliberately excluded from automatic cleanup.
/// </summary>
internal static class WebView2StorageMaintenance
{
    internal static readonly TimeSpan MaintenanceInterval = TimeSpan.FromDays(7);
    internal static readonly TimeSpan HistoryRetention = TimeSpan.FromDays(90);
    internal static readonly TimeSpan RequiredIdleTime = TimeSpan.FromMinutes(5);

    private sealed record MaintenanceState(DateTime LastSuccessfulRunUtc);

    internal static bool IsDue(DateTime? lastSuccessfulRunUtc, DateTime nowUtc)
    {
        if (lastSuccessfulRunUtc is null) return true;
        return nowUtc - DateTime.SpecifyKind(lastSuccessfulRunUtc.Value, DateTimeKind.Utc) >= MaintenanceInterval;
    }

    internal static async Task RunAsync(CoreWebView2Profile profile, string statePath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(statePath);

        cancellationToken.ThrowIfCancellationRequested();

        // DiskCache is disposable and can be downloaded again. Do not clear
        // CacheStorage or ServiceWorkers: LifeLink and connected sites may rely
        // on their registrations and offline/application resources.
        await profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache);

        cancellationToken.ThrowIfCancellationRequested();

        // The time-range overload preserves recent history and removes only
        // entries older than the configured retention period.
        var now = DateTime.Now;
        await profile.ClearBrowsingDataAsync(
            CoreWebView2BrowsingDataKinds.BrowsingHistory,
            DateTime.MinValue,
            now.AddDays(-HistoryRetention.TotalDays));

        cancellationToken.ThrowIfCancellationRequested();

        var directory = Path.GetDirectoryName(statePath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var temporaryPath = statePath + ".tmp";
        var state = new MaintenanceState(DateTime.UtcNow);
        await File.WriteAllTextAsync(
            temporaryPath,
            JsonSerializer.Serialize(state),
            cancellationToken);

        File.Move(temporaryPath, statePath, overwrite: true);
    }

    internal static DateTime? ReadLastSuccessfulRun(string statePath)
    {
        try
        {
            if (!File.Exists(statePath)) return null;
            var state = JsonSerializer.Deserialize<MaintenanceState>(File.ReadAllText(statePath));
            return state?.LastSuccessfulRunUtc;
        }
        catch
        {
            // A damaged/missing maintenance marker must never block startup.
            return null;
        }
    }
}
