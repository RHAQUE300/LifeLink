using System.IO;
using System.Runtime.InteropServices;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    internal static bool IsDue(DateTime? lastSuccessfulRunUtc, DateTime nowUtc)
    {
        if (lastSuccessfulRunUtc is null) return true;
        var lastRun = DateTime.SpecifyKind(lastSuccessfulRunUtc.Value, DateTimeKind.Utc);
        return nowUtc.ToUniversalTime() - lastRun >= MaintenanceInterval;
    }

    internal static bool IsSystemIdle(TimeSpan requiredIdle)
    {
        if (!OperatingSystem.IsWindows()) return false;

        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info)) return false;

        // Tick-count subtraction is intentionally unsigned to remain correct
        // when the 32-bit Windows tick counter wraps.
        var idleMilliseconds = unchecked((uint)Environment.TickCount - info.Time);
        return idleMilliseconds >= requiredIdle.TotalMilliseconds;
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

        // WebView2's time-range API removes only history entries older than
        // the retention boundary. Recent history remains available.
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


    internal static IReadOnlyDictionary<string, long> MeasureProfileStorage(string profilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profilePath);
        var locations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Disk Cache"] = Path.Combine(profilePath, "Cache"),
            ["Code Cache"] = Path.Combine(profilePath, "Code Cache"),
            ["Service Worker"] = Path.Combine(profilePath, "Service Worker"),
            ["Service Worker CacheStorage"] = Path.Combine(profilePath, "Service Worker", "CacheStorage"),
            ["Service Worker ScriptCache"] = Path.Combine(profilePath, "Service Worker", "ScriptCache"),
            ["Service Worker Database"] = Path.Combine(profilePath, "Service Worker", "Database"),
            ["IndexedDB"] = Path.Combine(profilePath, "IndexedDB"),
            ["Local Storage"] = Path.Combine(profilePath, "Local Storage")
        };
        return locations.ToDictionary(item => item.Key, item => MeasureDirectoryBytes(item.Value), StringComparer.OrdinalIgnoreCase);
    }

    private static long MeasureDirectoryBytes(string directory)
    {
        if (!Directory.Exists(directory)) return 0;
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                try { total = checked(total + new FileInfo(file).Length); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return total;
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
