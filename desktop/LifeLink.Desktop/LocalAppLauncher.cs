using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LifeLink.Desktop;

public sealed record LocalAppCard(string Id, string Name, string Category, string Detail, string Kind = "windows", bool IsPwa = false, string IconDataUri = "", [property: JsonPropertyName("startUrl")] string StartUrl = "");

internal sealed class LocalAppConfiguration
{
    [JsonPropertyName("apps")]
    public List<LocalAppDefinition> Apps { get; set; } = [];
}

internal sealed class LocalAppDefinition
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "";

    [JsonPropertyName("path")]
    public string Path { get; set; } = "";

    [JsonPropertyName("args")]
    public List<string> Args { get; set; } = [];

    [JsonPropertyName("packageId")]
    public string PackageId { get; set; } = "";

    [JsonPropertyName("distribution")]
    public string Distribution { get; set; } = "Ubuntu-24.04";
}

internal sealed record LocalLaunchResult(bool Success, string Message);

internal static class LocalAppLauncher
{
    private static readonly Regex IdPattern = new("^[a-zA-Z0-9._:-]{1,100}$", RegexOptions.Compiled);
    private static readonly Regex PackagePattern = new("^[A-Za-z0-9_]+(?:\\.[A-Za-z0-9_]+)+$", RegexOptions.Compiled);
    private static readonly Regex DistributionPattern = new("^[A-Za-z0-9._-]{1,80}$", RegexOptions.Compiled);
    private const string WaydroidSystemId = "system:waydroid";

    public static IReadOnlyList<LocalAppCard> Load(string appDataDirectory)
    {
        var path = Path.Combine(appDataDirectory, "local-apps.json");
        if (!File.Exists(path))
        {
            var starter = new LocalAppConfiguration
            {
                Apps =
                [
                    new LocalAppDefinition
                    {
                        Id = "android:edge",
                        Name = "Microsoft Edge (Android)",
                        Kind = "waydroid",
                        PackageId = "com.microsoft.emmx",
                        Distribution = "Ubuntu-24.04"
                    },
                    new LocalAppDefinition
                    {
                        Id = "android:play-store",
                        Name = "Google Play Store",
                        Kind = "waydroid",
                        PackageId = "com.android.vending",
                        Distribution = "Ubuntu-24.04"
                    }
                ]
            };
            File.WriteAllText(path, JsonSerializer.Serialize(starter, new JsonSerializerOptions { WriteIndented = true }));
        }

        var cards = new List<LocalAppCard>();
        if (File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wsl.exe")))
            cards.Add(new LocalAppCard(WaydroidSystemId, "Waydroid", "Android · WSL",
                "Open the Android environment in its own window", "android", false));

        try
        {
            var json = File.ReadAllText(path);
            var config = JsonSerializer.Deserialize<LocalAppConfiguration>(json);
            foreach (var app in config?.Apps ?? [])
            {
                if (!IsValidDefinition(app)) continue;
                var category = app.Kind.Equals("waydroid", StringComparison.OrdinalIgnoreCase)
                    ? "Android · Waydroid"
                    : "Windows application";
                var detail = app.Kind.Equals("waydroid", StringComparison.OrdinalIgnoreCase)
                    ? app.PackageId
                    : app.Path;
                var kind = app.Kind.Equals("waydroid", StringComparison.OrdinalIgnoreCase)
                    ? "android"
                    : "windows";
                var iconDataUri = app.Kind.Equals("windows", StringComparison.OrdinalIgnoreCase)
                    ? AppIconExtractor.FromPath(Environment.ExpandEnvironmentVariables(app.Path))
                    : "";
                cards.Add(new LocalAppCard(app.Id, app.Name, category, detail, kind, false, iconDataUri));
            }
        }
        catch
        {
            // A malformed optional manifest should not prevent LifeLink from starting.
        }

        cards.AddRange(DeviceInventory.DiscoverStartMenuApps());
        return cards;
    }

    public static LocalLaunchResult Launch(string appId, string appDataDirectory)
    {
        if (appId.StartsWith("startapp:", StringComparison.Ordinal) ||
            appId.StartsWith("pwa:", StringComparison.Ordinal) ||
            appId.StartsWith("registryapp:", StringComparison.Ordinal))
            return DeviceInventory.LaunchStartMenuApp(appId);

        if (string.Equals(appId, WaydroidSystemId, StringComparison.Ordinal))
            return LaunchWaydroidUi("Ubuntu-24.04");

        var path = Path.Combine(appDataDirectory, "local-apps.json");
        if (!File.Exists(path)) return new(false, "The local app list has not been configured.");

        try
        {
            var config = JsonSerializer.Deserialize<LocalAppConfiguration>(File.ReadAllText(path));
            var app = (config?.Apps ?? []).FirstOrDefault(item => string.Equals(item.Id, appId, StringComparison.Ordinal));
            if (app is null || !IsValidDefinition(app))
                return new(false, "That local app is not present in the trusted device app list.");

            if (app.Kind.Equals("waydroid", StringComparison.OrdinalIgnoreCase))
                return LaunchWaydroidApp(app.PackageId, app.Distribution);

            if (app.Kind.Equals("windows", StringComparison.OrdinalIgnoreCase))
                return LaunchWindowsApp(app);

            return new(false, "The local app uses an unsupported launcher type.");
        }
        catch (Exception ex)
        {
            return new(false, "Could not launch the local app: " + ex.Message);
        }
    }

    private static bool IsValidDefinition(LocalAppDefinition app)
    {
        if (app is null || string.IsNullOrWhiteSpace(app.Id) || !IdPattern.IsMatch(app.Id) ||
            string.IsNullOrWhiteSpace(app.Name) || string.IsNullOrWhiteSpace(app.Kind)) return false;
        if (app.Kind.Equals("waydroid", StringComparison.OrdinalIgnoreCase))
            return !string.IsNullOrWhiteSpace(app.PackageId) &&
                !string.IsNullOrWhiteSpace(app.Distribution) &&
                PackagePattern.IsMatch(app.PackageId) && DistributionPattern.IsMatch(app.Distribution);
        if (app.Kind.Equals("windows", StringComparison.OrdinalIgnoreCase))
        {
            var expanded = Environment.ExpandEnvironmentVariables(app.Path);
            return Path.IsPathFullyQualified(expanded) && expanded.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    private static LocalLaunchResult LaunchWaydroidUi(string distribution)
    {
        try
        {
            var start = CreateWaydroidCommand(distribution,
                "waydroid session start >/dev/null 2>&1 & sleep 2; exec waydroid show-full-ui");
            Process.Start(start);
            return new(true, "Sent the Waydroid launch command to WSL. Its Android window should appear separately.");
        }
        catch (Exception ex)
        {
            return new(false, "Could not start Waydroid through WSL: " + ex.Message);
        }
    }

    private static LocalLaunchResult LaunchWaydroidApp(string packageId, string distribution)
    {
        try
        {
            var start = CreateWaydroidCommand(distribution,
                "waydroid session start >/dev/null 2>&1 & sleep 2; exec waydroid app launch \"$1\"",
                packageId);
            Process.Start(start);
            return new(true, "Sent the Android app launch command for " + packageId + " to WSL.");
        }
        catch (Exception ex)
        {
            return new(false, "Could not launch the Android app through Waydroid: " + ex.Message);
        }
    }

    private static ProcessStartInfo CreateWaydroidCommand(string distribution, string shellCommand, string? packageId = null)
    {
        // Keep the shell command constant. Package IDs are passed as a separate
        // positional argument and validated before reaching this method.
        var start = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        start.ArgumentList.Add("-d");
        start.ArgumentList.Add(distribution);
        start.ArgumentList.Add("--");
        start.ArgumentList.Add("bash");
        start.ArgumentList.Add("-lc");
        start.ArgumentList.Add(shellCommand);
        start.ArgumentList.Add("lifelink");
        if (packageId is not null) start.ArgumentList.Add(packageId);
        return start;
    }

    private static LocalLaunchResult LaunchWindowsApp(LocalAppDefinition app)
    {
        try
        {
            var executable = Environment.ExpandEnvironmentVariables(app.Path);
            if (!File.Exists(executable))
                return new(false, "The configured Windows app was not found: " + executable);

            var start = new ProcessStartInfo(executable) { UseShellExecute = true };
            foreach (var argument in (app.Args ?? []).Take(32))
                start.ArgumentList.Add(argument ?? "");
            Process.Start(start);
            return new(true, "Started " + app.Name + " as a Windows application.");
        }
        catch (Exception ex)
        {
            return new(false, "Could not launch the Windows app: " + ex.Message);
        }
    }
}
