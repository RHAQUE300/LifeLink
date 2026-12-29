using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;
using System.Text;
using System.Text.Json;

namespace LifeLink.Desktop;

internal sealed record BrowserProfileCard(
    string Id, string Browser, string Profile, string Account, string Email,
    int BookmarkCount, bool HasHistory, bool CanLaunch);

internal sealed record BrowserDataItem(
    string Title, string Url, string Folder, string Browser, string Profile,
    string Kind, long LastVisitedAt,
    string Username = "", string Password = "", string Domain = "",
    string Name = "", string Value = "", string Field = "",
    string ProfileId = "", string ProfileName = "", string Holder = "",
    string LastFour = "", string ExpiryMonth = "", string ExpiryYear = "",
    string CardNumber = "", string CookiePath = "/", bool Secure = false,
    bool HttpOnly = false, bool HostOnly = false, bool Session = false,
    string SameSite = "unspecified", long ExpirationDate = 0)
{
    public string Id { get; init; } = "";
    public long UpdatedAt { get; init; }
    public string Notes { get; init; } = "";
}

internal sealed record BrowserDataImportResult(
    IReadOnlyList<BrowserDataItem> Items, int ProfilesRead, IReadOnlyList<string> Warnings);

internal static class DeviceInventory
{
    private sealed record BrowserRoot(string Name, string Path, bool Firefox = false);
    private sealed record StartMenuApp(string Name, string AppId, string Id, string Kind = "windows", string ShortcutPath = "", string Browser = "", string StartUrl = "");
    private sealed record InstalledPwaShortcut(string Name, string Path, string Browser, string AppId, string StartUrl);
    private sealed record RegisteredApp(string Name, string Executable, string Id);

    private static readonly StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;

    private static string FirstAvailableIcon(params string[] candidates) =>
        candidates.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";

    public static IReadOnlyList<LocalAppCard> DiscoverStartMenuApps()
    {
        var cards = ReadStartMenuApps().Select(app =>
            new LocalAppCard(
                app.Id,
                app.Name,
                app.Kind.Equals("pwa", StringComparison.OrdinalIgnoreCase)
                    ? "Installed PWA"
                    : "Windows application",
                app.Kind.Equals("pwa", StringComparison.OrdinalIgnoreCase)
                    ? "Installed PWA · " + app.Browser + " · Start menu"
                    : "Installed in Windows · Start menu",
                app.Kind,
                app.Kind.Equals("pwa", StringComparison.OrdinalIgnoreCase),
                app.Kind.Equals("pwa", StringComparison.OrdinalIgnoreCase)
                    ? FirstAvailableIcon(AppIconExtractor.FromPath(app.ShortcutPath), AppIconExtractor.FromAppId(app.AppId))
                    : AppIconExtractor.FromAppId(app.AppId),
                app.StartUrl)).ToList();

        cards.AddRange(ReadRegisteredApplications().Select(app =>
            new LocalAppCard(app.Id, app.Name, "Windows application",
                "Installed desktop program · " + app.Executable, "windows", false,
                AppIconExtractor.FromPath(app.Executable))));

        return cards.GroupBy(card => card.Id, StringComparer.Ordinal)
            .Select(group => group.First()).Take(600).ToArray();
    }

    public static LocalLaunchResult LaunchStartMenuApp(string appId)
    {
        if (appId.StartsWith("registryapp:", StringComparison.Ordinal))
        {
            var registered = ReadRegisteredApplications().FirstOrDefault(item => item.Id == appId);
            if (registered is null)
                return new(false, "This installed program is no longer available. Refresh the device inventory.");
            try
            {
                if (!File.Exists(registered.Executable))
                    return new(false, "The installed program executable could not be found.");
                Process.Start(new ProcessStartInfo(registered.Executable)
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(registered.Executable) ?? Environment.CurrentDirectory
                });
                return new(true, "Started " + registered.Name + " as a Windows application.");
            }
            catch (Exception ex)
            {
                return new(false, "Windows could not launch " + registered.Name + ": " + ex.Message);
            }
        }

        var app = ReadStartMenuApps().FirstOrDefault(item => item.Id == appId);
        if (app is null)
            return new(false, "This installed app is no longer available in the Windows Start menu. Refresh the device inventory.");

        try
        {
            if (app.Kind.Equals("pwa", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(app.ShortcutPath) || !File.Exists(app.ShortcutPath))
                    return new(false, "This installed PWA shortcut is no longer available. Refresh the device inventory.");

                Process.Start(new ProcessStartInfo(app.ShortcutPath) { UseShellExecute = true });
                return new(true, "Opened " + app.Name + " as an installed " + app.Browser + " PWA.");
            }

            if (string.IsNullOrWhiteSpace(app.AppId))
                return new(false, "Windows did not provide a launch identity for this app.");

            // Explorer.exe lives in the Windows directory, not System32.
            // Resolve it explicitly instead of assuming Environment.SystemDirectory.
            var explorer = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "explorer.exe");
            if (!File.Exists(explorer))
                return new(false, "Windows Explorer could not be found, so Windows could not open this app.");

            var start = new ProcessStartInfo(explorer)
            {
                UseShellExecute = true,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows)
            };
            start.ArgumentList.Add(@"shell:AppsFolder\" + app.AppId);
            Process.Start(start);
            return new(true, "Opened " + app.Name + " from Windows.");
        }
        catch (Exception ex)
        {
            return new(false, "Windows could not launch " + app.Name + ": " + ex.Message);
        }
    }

    private static IReadOnlyList<StartMenuApp> ReadStartMenuApps()
    {
        var result = ReadWindowsStartApps().ToList();
        foreach (var shortcut in ReadInstalledPwaShortcuts())
        {
            var matchingIndex = result.FindIndex(item =>
                NormaliseAppName(item.Name).Equals(NormaliseAppName(shortcut.Name), StringComparison.Ordinal));
            var id = matchingIndex >= 0 ? result[matchingIndex].Id : "pwa:" + ShortHash(shortcut.Path);
            var startUrl = ResolveInstalledPwaStartUrl(shortcut.Browser, shortcut.AppId, shortcut.StartUrl);
            var app = new StartMenuApp(
                shortcut.Name,
                shortcut.AppId,
                id,
                "pwa",
                shortcut.Path,
                shortcut.Browser,
                startUrl);
            if (matchingIndex >= 0) result[matchingIndex] = app;
            else result.Add(app);
        }

        return result
            .GroupBy(item => item.Id, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Take(500)
            .ToArray();
    }

    private static IReadOnlyList<InstalledPwaShortcut> ReadInstalledPwaShortcuts()
    {
        if (!OperatingSystem.IsWindows()) return [];

        const string script = """
            $roots = @(
              "$env:APPDATA\Microsoft\Windows\Start Menu\Programs",
              "$env:ProgramData\Microsoft\Windows\Start Menu\Programs"
            )
            $shell = New-Object -ComObject WScript.Shell
            $files = foreach ($root in $roots) {
              if (Test-Path -LiteralPath $root) {
                Get-ChildItem -LiteralPath $root -Filter '*.lnk' -File -Recurse -ErrorAction SilentlyContinue |
                  Select-Object -First 800
              }
            }
            $items = foreach ($file in $files) {
              try {
                $shortcut = $shell.CreateShortcut($file.FullName)
                $target = [Environment]::ExpandEnvironmentVariables($shortcut.TargetPath)
                $arguments = [string]$shortcut.Arguments
                $appIdMatch = [regex]::Match($arguments, '(?i)(?:^|\s)--app-id=([a-p]{32})(?:\s|$)')
                if ($target -match '(?i)\\(msedge|chrome)_proxy\.exe
              } catch { }
            }
            @($items) | ConvertTo-Json -Compress
            """;

        try
        {
            var powershell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                @"WindowsPowerShell\v1.0\powershell.exe");
            if (!File.Exists(powershell)) powershell = "powershell.exe";
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = powershell,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    ArgumentList = { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script }
                }
            };

            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(10000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return [];
            }

            var output = outputTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output)) return [];
            using var document = JsonDocument.Parse(output);
            var entries = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().ToArray()
                : document.RootElement.ValueKind == JsonValueKind.Object
                    ? [document.RootElement]
                    : [];

            return entries
                .Select(entry => new InstalledPwaShortcut(
                    GetString(entry, "Name").Trim(),
                    GetString(entry, "Path"),
                    GetString(entry, "Browser"),
                    GetString(entry, "AppId"),
                    GetString(entry, "StartUrl")))
                .Where(item => !string.IsNullOrWhiteSpace(item.Name) &&
                    !string.IsNullOrWhiteSpace(item.Path) && File.Exists(item.Path) &&
                    IsUserFacingApp(item.Name))
                .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .Take(300)
                .ToArray();
        }
        catch
        {
            // PWA shortcut inspection is optional and must not block Windows app discovery.
            return [];
        }
    }

    private static string ResolveInstalledPwaStartUrl(string browser, string appId, string shortcutUrl)
    {
        if (IsSafeHttpUrl(shortcutUrl)) return new Uri(shortcutUrl).AbsoluteUri;
        if (!Regex.IsMatch(appId ?? "", "^[a-p]{32}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return "";
        var root = BrowserRoots().FirstOrDefault(item =>
            !item.Firefox && item.Name.Equals(browser, StringComparison.OrdinalIgnoreCase));
        if (root is null || !Directory.Exists(root.Path)) return "";
        try
        {
            foreach (var profilePath in ProfileDirectories(root).Take(20))
            {
                var appDirectory = Path.Combine(profilePath, "Web Applications", "_crx_" + appId);
                if (!Directory.Exists(appDirectory)) continue;
                string[] manifests;
                try { manifests = Directory.EnumerateFiles(appDirectory, "manifest.json", SearchOption.AllDirectories).Take(12).ToArray(); }
                catch { continue; }
                foreach (var manifestPath in manifests)
                {
                    try
                    {
                        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
                        var startUrl = GetString(manifest.RootElement, "start_url").Trim();
                        if (string.IsNullOrWhiteSpace(startUrl)) continue;
                        if (Uri.TryCreate(startUrl, UriKind.Absolute, out var absolute) && IsSafeHttpUrl(absolute.AbsoluteUri))
                            return absolute.AbsoluteUri;
                        var baseUrl = GetString(manifest.RootElement, "scope");
                        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
                        {
                            baseUrl = GetString(manifest.RootElement, "id");
                            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out baseUri)) continue;
                        }
                        if (Uri.TryCreate(baseUri, startUrl, out var resolved) && IsSafeHttpUrl(resolved.AbsoluteUri))
                            return resolved.AbsoluteUri;
                    }
                    catch { /* Ignore malformed or stale browser manifests. */ }
                }
            }
        }
        catch { /* Profile discovery is best-effort; keep the desktop launcher available. */ }
        return "";
    }

    private static bool IsUserFacingApp(string rawName)
    {
        var name = rawName.Trim();
        if (name.Length < 2 || name.StartsWith(".", StringComparison.Ordinal)) return false;

        var normalised = NormaliseAppName(name);
        if (normalised.Length == 0) return false;

        // Exclude Windows management surfaces, installers, maintenance entries,
        // runtimes, drivers and developer components from the everyday Apps shelf.
        string[] exactExclusions =
        [
            "settings", "control panel", "windows tools", "windows administrative tools",
            "windows security", "get help", "tips", "feedback hub", "quick assist",
            "task manager", "registry editor", "event viewer", "services",
            "computer management", "device manager", "disk cleanup", "defragment and optimize drives",
            "resource monitor", "performance monitor", "system configuration",
            "windows powershell", "powershell ise", "command prompt", "terminal (administrator)",
            "remote desktop connection", "odbc data sources", "print management",
            "windows memory diagnostic", "character map", "steps recorder"
        ];
        if (exactExclusions.Any(item => item.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return false;

        string[] excludedPhrases =
        [
            "visual c++", "redistributable", "runtime", "driver package", "device driver",
            "firmware", "language pack", "sdk", "software development kit",
            "update for", "security update", "hotfix", "setup", "installer",
            "uninstall", "repair tool", "crash handler", "webview2 runtime",
            "edge update", "chrome update", "windows app runtime"
        ];
        if (excludedPhrases.Any(item => name.Contains(item, StringComparison.OrdinalIgnoreCase)))
            return false;

        // These are useful apps despite being supplied by Microsoft/Windows.
        // The filter is intentionally not a blanket "hide Microsoft" rule.
        return true;
    }

    private static string NormaliseAppName(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static IReadOnlyList<StartMenuApp> ReadWindowsStartApps()
    {
        var result = new List<StartMenuApp>();
        try
        {
            var powershell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                @"WindowsPowerShell\v1.0\powershell.exe");
            if (!File.Exists(powershell)) powershell = "powershell.exe";
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = powershell,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    ArgumentList =
                    {
                        "-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
                        "Get-StartApps | Select-Object Name, AppID | ConvertTo-Json -Compress"
                    }
                }
            };
            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(7000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return result;
            }
            var output = outputTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output)) return result;

            using var document = JsonDocument.Parse(output);
            var entries = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().ToArray()
                : [document.RootElement];

            foreach (var entry in entries)
            {
                var name = GetString(entry, "Name");
                var appId = GetString(entry, "AppID");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(appId) ||
                    appId.Length > 240 || appId.Contains('/') || appId.Contains('\\') ||
                    !IsUserFacingApp(name)) continue;
                var id = "startapp:" + ShortHash(appId);
                if (result.Any(item => item.Id == id)) continue;
                result.Add(new StartMenuApp(name.Trim()[..Math.Min(100, name.Trim().Length)], appId, id));
                if (result.Count >= 200) break;
            }
        }
        catch
        {
            // Device discovery is optional and must never prevent LifeLink startup.
        }
        return result;
    }

    private static IReadOnlyList<RegisteredApp> ReadRegisteredApplications()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var result = new List<RegisteredApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var locations = new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Default)
        };

        foreach (var (hive, view) in locations)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;

                foreach (var keyName in uninstall.GetSubKeyNames().Take(2500))
                {
                    if (result.Count >= 500) break;
                    try
                    {
                        using var entry = uninstall.OpenSubKey(keyName);
                        if (entry is null || Convert.ToInt32(entry.GetValue("SystemComponent", 0)) == 1) continue;
                        var name = Convert.ToString(entry.GetValue("DisplayName"))?.Trim() ?? "";
                        if (string.IsNullOrWhiteSpace(name) || name.Length > 140 ||
                            !IsUserFacingApp(name)) continue;
                        var rawIcon = Convert.ToString(entry.GetValue("DisplayIcon")) ?? "";
                        var executable = ExtractExecutablePath(rawIcon);
                        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable)) continue;
                        var fileName = Path.GetFileName(executable);
                        if (fileName.Equals("msiexec.exe", IgnoreCase) ||
                            fileName.StartsWith("unins", IgnoreCase) ||
                            fileName.Contains("uninstall", IgnoreCase) ||
                            fileName.Equals("setup.exe", IgnoreCase)) continue;
                        if (seen.Contains(executable)) continue;
                        seen.Add(executable);
                        result.Add(new RegisteredApp(name, executable,
                            "registryapp:" + ShortHash(name + "|" + executable)));
                    }
                    catch { /* A single damaged registry entry must not stop discovery. */ }
                }
            }
            catch { /* Registry access is optional and can be restricted by policy. */ }
        }

        return result.OrderBy(app => app.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string ExtractExecutablePath(string rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue)) return "";
        var expanded = Environment.ExpandEnvironmentVariables(rawValue.Trim());
        var extension = expanded.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (extension < 0) return "";
        var candidate = expanded[..(extension + 4)].Trim().Trim('"');
        try
        {
            if (!Path.IsPathFullyQualified(candidate)) return "";
            return Path.GetFullPath(candidate);
        }
        catch { return ""; }
    }

    public static IReadOnlyList<BrowserProfileCard> DiscoverBrowserProfiles()
    {
        var result = new List<BrowserProfileCard>();
        foreach (var root in BrowserRoots())
        {
            if (!root.Firefox && !Directory.Exists(root.Path)) continue;
            try
            {
                foreach (var profilePath in ProfileDirectories(root))
                {
                    var profileName = root.Firefox
                        ? ReadFirefoxProfileName(root, profilePath)
                        : (new DirectoryInfo(profilePath).Name.Equals("User Data", IgnoreCase)
                            ? "Default"
                            : new DirectoryInfo(profilePath).Name);
                    var identity = ReadProfileIdentity(root, profilePath);
                    var bookmarksPath = Path.Combine(profilePath, root.Firefox ? "places.sqlite" : "Bookmarks");
                    var historyPath = Path.Combine(profilePath, root.Firefox ? "places.sqlite" : "History");
                    var bookmarkCount = root.Firefox ? -1 : CountChromiumBookmarks(bookmarksPath);
                    result.Add(new BrowserProfileCard(
                        "browser:" + ShortHash(root.Name + "|" + profilePath),
                        root.Name, profileName,
                        identity.Name, identity.Email,
                        bookmarkCount, File.Exists(historyPath),
                        false));
                }
            }
            catch
            {
                // A damaged or locked browser profile is simply skipped.
            }
        }
        return result.OrderBy(item => item.Browser).ThenBy(item => item.Profile).ToArray();
    }

    public static BrowserDataImportResult ImportBrowserData(
        IEnumerable<string> profileIds, bool includeProtectedData)
    {
        var requested = new HashSet<string>(
            (profileIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.Ordinal);
        var items = new List<BrowserDataItem>();
        var warnings = new List<string>();
        var profiles = 0;

        var detectedProfiles = DiscoverBrowserProfiles();
        foreach (var profile in detectedProfiles)
        {
            if (!requested.Contains(profile.Id)) continue;
            profiles++;
            var root = BrowserRoots().FirstOrDefault(item => item.Name == profile.Browser);
            if (root is null) continue;
            var profilePath = ResolveProfilePath(root, profile);
            if (string.IsNullOrWhiteSpace(profilePath)) continue;

            var bookmarkFolder = "Bookmarks · " + profile.Browser + " · " + profile.Profile;
            try
            {
                if (root.Firefox)
                    items.AddRange(ReadFirefoxBookmarks(profilePath, bookmarkFolder, profile));
                else
                    items.AddRange(ReadChromiumBookmarks(profilePath, bookmarkFolder, profile));
            }
            catch (Exception ex)
            {
                warnings.Add(profile.Browser + " · " + profile.Profile + ": bookmarks could not be read (" + ex.Message + ")");
            }

            if (!root.Firefox)
            {
                try
                {
                    items.AddRange(ReadChromiumDownloads(profilePath, profile));
                }
                catch (Exception ex)
                {
                    warnings.Add(profile.Browser + " · " + profile.Profile + ": downloads could not be read (" + ex.Message + ")");
                }
            }

            if (includeProtectedData)
            {
                // Read protected categories only while the encrypted LifeLink Vault
                // has explicitly requested them under an active import lease.
                if (!root.Firefox)
                {
                    try { items.AddRange(ReadChromiumPasswords(profilePath, root, profile, warnings)); }
                    catch (Exception ex) { warnings.Add(profile.Browser + " · " + profile.Profile + ": saved passwords could not be read (" + ex.Message + ")"); }
                    try { items.AddRange(ReadChromiumCookies(profilePath, root, profile, warnings)); }
                    catch (Exception ex) { warnings.Add(profile.Browser + " · " + profile.Profile + ": cookies could not be read (" + ex.Message + ")"); }
                    try { items.AddRange(ReadChromiumAutofill(profilePath, profile)); }
                    catch (Exception ex) { warnings.Add(profile.Browser + " · " + profile.Profile + ": autofill data could not be read (" + ex.Message + ")"); }
                    try { items.AddRange(ReadChromiumPayments(profilePath, root, profile, warnings)); }
                    catch (Exception ex) { warnings.Add(profile.Browser + " · " + profile.Profile + ": payment metadata could not be read (" + ex.Message + ")"); }
                }
                else
                {
                    // Firefox-family login and cookie values use NSS profile encryption.
                    // Do not silently claim they were imported: the user can import the
                    // browser's authorised CSV/cookie export through the vault UI.
                    if (File.Exists(Path.Combine(profilePath, "logins.json")))
                        warnings.Add(profile.Browser + " · " + profile.Profile + ": Firefox saved logins require an authorised password CSV export (NSS-encrypted logins are not decrypted by LifeLink).");
                    if (File.Exists(Path.Combine(profilePath, "cookies.sqlite")))
                        warnings.Add(profile.Browser + " · " + profile.Profile + ": Firefox cookies require an authorised cookie export; protected NSS cookie values are not decrypted by LifeLink.");
                    if (File.Exists(Path.Combine(profilePath, "formhistory.sqlite")))
                        warnings.Add(profile.Browser + " · " + profile.Profile + ": Firefox form history detected; export/import support is not yet available for this profile.");
                }

                try
                {
                    var history = ReadHistory(profilePath, root.Firefox, profile);
                    items.AddRange(history);
                    if (history.Count == 0 && profile.HasHistory)
                        warnings.Add(profile.Browser + " · " + profile.Profile + ": history was unavailable or contained no readable HTTP/HTTPS visits.");
                }
                catch (Exception ex)
                {
                    warnings.Add(profile.Browser + " · " + profile.Profile + ": history could not be read (" + ex.Message + ")");
                }
            }

            if (items.Count > 12000) break;
        }

        // Password-manager CSVs and Netscape cookie exports are written by the
        // browser only after the user explicitly exports them. Once present in
        // Downloads, LifeLink imports them automatically into the unlocked vault.
        if (includeProtectedData)
        {
            items.AddRange(ReadPasswordCsvExports(warnings, detectedProfiles));
            items.AddRange(ReadNetscapeCookieExports(warnings));
        }

        var unique = items
            .Where(item => IsSafeHttpUrl(item.Url))
            .GroupBy(item => item.Kind + "|" + item.Url + "|" + item.Folder + "|" + item.Title + "|" + item.Name + "|" + item.Username + "|" + item.Value + "|" + item.Password + "|" + item.ProfileId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.LastVisitedAt).First())
            .Take(12000)
            .ToArray();

        if (includeProtectedData && !OperatingSystem.IsWindows())
            warnings.Add("Browser history import is available only in LifeLink Desktop on Windows.");
        return new BrowserDataImportResult(unique, profiles, warnings.Distinct().Take(40).ToArray());
    }

    public static BrowserDataImportResult ImportDownloadedExports()
    {
        if (!OperatingSystem.IsWindows())
            return new BrowserDataImportResult([], 0, ["Downloaded browser export import is available only in LifeLink Desktop on Windows."]);
        var warnings = new List<string>();
        var items = new List<BrowserDataItem>();
        var detectedProfiles = DiscoverBrowserProfiles();
        items.AddRange(ReadPasswordCsvExports(warnings, detectedProfiles));
        items.AddRange(ReadNetscapeCookieExports(warnings));
        var unique = items.Where(item => IsSafeHttpUrl(item.Url))
            .GroupBy(item => item.Kind + "|" + item.Url + "|" + item.Folder + "|" + item.Title + "|" +
                             item.Name + "|" + item.Username + "|" + item.Value + "|" + item.Password + "|" + item.ProfileId,
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.UpdatedAt).First())
            .Take(12000).ToArray();
        return new BrowserDataImportResult(unique, 0, warnings.Distinct().Take(40).ToArray());
    }

    private static IEnumerable<BrowserRoot> BrowserRoots()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return
        [
            new("Microsoft Edge", Path.Combine(local, "Microsoft", "Edge", "User Data")),
            new("Google Chrome", Path.Combine(local, "Google", "Chrome", "User Data")),
            new("Brave", Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data")),
            new("Vivaldi", Path.Combine(local, "Vivaldi", "User Data")),
            new("Chromium", Path.Combine(local, "Chromium", "User Data")),
            new("Yandex Browser", Path.Combine(local, "Yandex", "YandexBrowser", "User Data")),
            new("Opera", Path.Combine(roaming, "Opera Software", "Opera Stable")),
            new("Opera GX", Path.Combine(roaming, "Opera Software", "Opera GX Stable")),
            new("Mozilla Firefox", Path.Combine(roaming, "Mozilla", "Firefox", "Profiles"), true),
            new("LibreWolf", Path.Combine(roaming, "librewolf", "Profiles"), true),
            new("Waterfox", Path.Combine(roaming, "Waterfox", "Profiles"), true),
            new("Floorp", Path.Combine(roaming, "Floorp", "Profiles"), true)
        ];
    }

    private static IEnumerable<string> ProfileDirectories(BrowserRoot root)
    {
        if (root.Firefox)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var iniDirectory = Directory.GetParent(root.Path)?.FullName;
            var profileIni = string.IsNullOrWhiteSpace(iniDirectory)
                ? ""
                : Path.Combine(iniDirectory, "profiles.ini");

            // Firefox-family browsers can keep profiles outside the default Profiles
            // directory. Read profiles.ini first, then include conventional folders.
            if (File.Exists(profileIni))
            {
                string? profilePath = null;
                var isRelative = true;
                // Declare the iterator buffer before the local function captures it.
                var yieldBuffer = new List<string>();
                void AddCurrent()
                {
                    if (string.IsNullOrWhiteSpace(profilePath)) return;
                    var resolved = isRelative && !string.IsNullOrWhiteSpace(iniDirectory)
                        ? Path.GetFullPath(Path.Combine(iniDirectory, profilePath))
                        : Path.GetFullPath(profilePath);
                    if (File.Exists(Path.Combine(resolved, "places.sqlite")) && seen.Add(resolved))
                        yieldBuffer.Add(resolved);
                }
                foreach (var rawLine in File.ReadLines(profileIni))
                {
                    var line = rawLine.Trim();
                    if (line.StartsWith("[Profile", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("[Install", StringComparison.OrdinalIgnoreCase))
                    {
                        AddCurrent();
                        profilePath = null;
                        isRelative = true;
                        continue;
                    }
                    var separator = line.IndexOf('=');
                    if (separator <= 0) continue;
                    var key = line[..separator].Trim();
                    var value = line[(separator + 1)..].Trim();
                    if (key.Equals("Path", StringComparison.OrdinalIgnoreCase)) profilePath = value;
                    else if (key.Equals("IsRelative", StringComparison.OrdinalIgnoreCase))
                        isRelative = value != "0";
                }
                AddCurrent();
                foreach (var resolved in yieldBuffer) yield return resolved;
            }

            if (!Directory.Exists(root.Path)) yield break;
            foreach (var directory in Directory.EnumerateDirectories(root.Path))
                if (File.Exists(Path.Combine(directory, "places.sqlite")) && seen.Add(directory))
                    yield return directory;
            yield break;
        }

        if (File.Exists(Path.Combine(root.Path, "Bookmarks")))
        {
            yield return root.Path;
            yield break;
        }
        if (!Directory.Exists(root.Path)) yield break;

        foreach (var directory in Directory.EnumerateDirectories(root.Path))
        {
            var name = new DirectoryInfo(directory).Name;
            if (name.Equals("Default", IgnoreCase) ||
                name.StartsWith("Profile ", IgnoreCase) ||
                name.Equals("Guest Profile", IgnoreCase))
            {
                if (File.Exists(Path.Combine(directory, "Bookmarks")) ||
                    File.Exists(Path.Combine(directory, "History")))
                    yield return directory;
            }
        }
    }

    private static string ResolveProfilePath(BrowserRoot root, BrowserProfileCard card)
    {
        foreach (var path in ProfileDirectories(root))
        {
            var id = "browser:" + ShortHash(root.Name + "|" + path);
            if (string.Equals(id, card.Id, StringComparison.Ordinal)) return path;
        }
        return "";
    }

    private static string ReadFirefoxProfileName(BrowserRoot root, string profilePath)
    {
        var fallback = new DirectoryInfo(profilePath).Name;
        try
        {
            var iniDirectory = Directory.GetParent(root.Path)?.FullName;
            if (string.IsNullOrWhiteSpace(iniDirectory)) return fallback;
            var profileIni = Path.Combine(iniDirectory, "profiles.ini");
            if (!File.Exists(profileIni)) return fallback;

            string? currentPath = null;
            string? currentName = null;
            var isRelative = true;
            string? MatchCurrent()
            {
                if (string.IsNullOrWhiteSpace(currentPath)) return null;
                var resolved = isRelative
                    ? Path.GetFullPath(Path.Combine(iniDirectory, currentPath))
                    : Path.GetFullPath(currentPath);
                return resolved.Equals(Path.GetFullPath(profilePath), StringComparison.OrdinalIgnoreCase)
                    ? currentName
                    : null;
            }

            foreach (var rawLine in File.ReadLines(profileIni))
            {
                var line = rawLine.Trim();
                if (line.StartsWith("[Profile", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("[Install", StringComparison.OrdinalIgnoreCase))
                {
                    var matched = MatchCurrent();
                    if (!string.IsNullOrWhiteSpace(matched)) return matched;
                    currentPath = null;
                    currentName = null;
                    isRelative = true;
                    continue;
                }

                var separator = line.IndexOf('=');
                if (separator <= 0) continue;
                var key = line[..separator].Trim();
                var value = line[(separator + 1)..].Trim();
                if (key.Equals("Path", StringComparison.OrdinalIgnoreCase)) currentPath = value;
                else if (key.Equals("Name", StringComparison.OrdinalIgnoreCase)) currentName = value;
                else if (key.Equals("IsRelative", StringComparison.OrdinalIgnoreCase)) isRelative = value != "0";
            }

            return MatchCurrent() is { Length: > 0 } name ? name : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static (string Name, string Email) ReadProfileIdentity(BrowserRoot root, string profilePath)
    {
        try
        {
            if (root.Firefox) return (ReadFirefoxProfileName(root, profilePath), "");
            var localState = Path.Combine(root.Path, "Local State");
            if (!File.Exists(localState)) return (new DirectoryInfo(profilePath).Name, "");
            using var document = JsonDocument.Parse(File.ReadAllText(localState));
            if (!document.RootElement.TryGetProperty("profile", out var profile) ||
                !profile.TryGetProperty("info_cache", out var cache)) return (new DirectoryInfo(profilePath).Name, "");
            var key = new DirectoryInfo(profilePath).Name;
            if (!cache.TryGetProperty(key, out var info)) return (key, "");
            var name = GetString(info, "name");
            var accountName = GetString(info, "gaia_name");
            var email = GetString(info, "user_name");
            return (!string.IsNullOrWhiteSpace(accountName) ? accountName : name, email);
        }
        catch { return (new DirectoryInfo(profilePath).Name, ""); }
    }

    private static int CountChromiumBookmarks(string file)
    {
        if (!File.Exists(file)) return 0;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var count = 0;
            void Walk(JsonElement node)
            {
                if (count >= 20000 || node.ValueKind != JsonValueKind.Object) return;
                if (GetString(node, "type") == "url") { count++; return; }
                if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                    foreach (var child in children.EnumerateArray()) Walk(child);
            }
            foreach (var property in document.RootElement.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.Object) Walk(property.Value);
            return count;
        }
        catch { return 0; }
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumBookmarks(
        string profilePath, string folder, BrowserProfileCard profile)
    {
        var file = Path.Combine(profilePath, "Bookmarks");
        if (!File.Exists(file)) return [];
        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var result = new List<BrowserDataItem>();
        void Walk(JsonElement node, string parent, int depth)
        {
            if (depth > 24 || result.Count >= 4000 || node.ValueKind != JsonValueKind.Object) return;
            var type = GetString(node, "type");
            if (type == "url")
            {
                var url = GetString(node, "url");
                if (IsSafeHttpUrl(url))
                    result.Add(new BrowserDataItem(
                        GetString(node, "name") is { Length: > 0 } name ? name : url,
                        url, parent, profile.Browser, profile.Profile, "bookmark", 0));
                return;
            }
            var label = GetString(node, "name");
            var next = string.IsNullOrWhiteSpace(label) ? parent : parent + " / " + label.Trim().Replace("\\", "/");
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                foreach (var child in children.EnumerateArray()) Walk(child, next, depth + 1);
        }

        if (document.RootElement.TryGetProperty("roots", out var roots) && roots.ValueKind == JsonValueKind.Object)
            foreach (var root in roots.EnumerateObject()) Walk(root.Value, folder, 0);
        return result;
    }

    private static IReadOnlyList<BrowserDataItem> ReadFirefoxBookmarks(
        string profilePath, string folder, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, "places.sqlite");
        const string sql = "SELECT p.url, COALESCE(b.title,p.title), COALESCE(parent.title,'Bookmarks') " +
                           "FROM moz_bookmarks b JOIN moz_places p ON p.id=b.fk " +
                           "LEFT JOIN moz_bookmarks parent ON parent.id=b.parent " +
                           "WHERE b.type=1 AND p.url LIKE 'http%' LIMIT 4000";
        var rows = QuerySqlite(database, sql, out _);
        return rows.Select(row => new BrowserDataItem(
            string.IsNullOrWhiteSpace(row.Text2) ? row.Text1 : row.Text2,
            row.Text1, folder + " / " + row.Text3,
            profile.Browser, profile.Profile, "bookmark", 0)).ToArray();
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumDownloads(
        string profilePath, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, "History");
        const string sql = "SELECT tab_url, target_path, start_time, total_bytes " +
                           "FROM downloads WHERE tab_url LIKE 'http%' AND target_path<>'' " +
                           "ORDER BY start_time DESC LIMIT 4000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var result = new List<BrowserDataItem>();
        foreach (var row in rows)
        {
            if (!IsSafeHttpUrl(row.Text1)) continue;
            long stamp = 0;
            try
            {
                stamp = new DateTimeOffset(
                    DateTime.FromFileTimeUtc(checked(row.Number * 10)))
                    .ToUnixTimeMilliseconds();
            }
            catch { }
            var fileName = Path.GetFileName(row.Text2);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = "Downloaded file";
            result.Add(new BrowserDataItem(
                fileName,
                row.Text1,
                "Downloads · " + profile.Browser + " · " + profile.Profile,
                profile.Browser,
                profile.Profile,
                "download",
                stamp));
        }
        return result;
    }

    private static string PasswordMatchKey(string url, string username)
    {
        if (string.IsNullOrWhiteSpace(username) || !IsSafeHttpUrl(url)) return "";
        try
        {
            var host = new Uri(url).IdnHost.Trim().TrimEnd('.').ToLowerInvariant();
            if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
            return host + "|" + username.Trim().ToLowerInvariant();
        }
        catch { return ""; }
    }

    // Password exports do not carry a reliable browser-profile ID. Match each
    // credential against the non-secret origin/username metadata in each
    // detected profile's Login Data database. No password decryption is used
    // for this mapping, and App-Bound Encryption remains untouched.
    private static Dictionary<string, List<BrowserProfileCard>> ReadPasswordProfileMatches(
        IReadOnlyList<BrowserProfileCard> profiles)
    {
        var matches = new Dictionary<string, List<BrowserProfileCard>>(StringComparer.OrdinalIgnoreCase);
        var roots = BrowserRoots().ToArray();
        foreach (var profile in profiles)
        {
            var root = roots.FirstOrDefault(item => item.Name.Equals(profile.Browser, StringComparison.OrdinalIgnoreCase));
            if (root is null || root.Firefox) continue;
            var profilePath = ResolveProfilePath(root, profile);
            if (string.IsNullOrWhiteSpace(profilePath)) continue;
            var database = Path.Combine(profilePath, "Login Data");
            const string sql = "SELECT origin_url, username_value FROM logins WHERE origin_url LIKE 'http%' AND username_value<>'' LIMIT 4000";
            var rows = QuerySqlite(database, sql, out var opened);
            if (!opened) continue;
            foreach (var row in rows)
            {
                var key = PasswordMatchKey(row.Text1, row.Text2);
                if (key.Length == 0) continue;
                if (!matches.TryGetValue(key, out var owners))
                    matches[key] = owners = [];
                if (!owners.Any(item => item.Id == profile.Id)) owners.Add(profile);
            }
        }
        return matches;
    }

    private static BrowserProfileCard? ResolvePasswordCsvProfile(
        string url, string username, string fileName,
        IReadOnlyList<BrowserProfileCard> profiles,
        IReadOnlyDictionary<string, List<BrowserProfileCard>> credentialMatches)
    {
        if (profiles.Count == 0) return null;
        var key = PasswordMatchKey(url, username);
        if (key.Length > 0 && credentialMatches.TryGetValue(key, out var owners))
        {
            if (owners.Count == 1) return owners[0];
            if (owners.Count > 1)
            {
                var hint = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
                var hinted = owners.Where(profile =>
                    hint.Contains(profile.Browser.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant(), StringComparison.Ordinal) ||
                    hint.Contains(profile.Profile.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant(), StringComparison.Ordinal))
                    .ToArray();
                if (hinted.Length == 1) return hinted[0];
            }
        }

        // A browser may put a profile/browser hint in the export filename.
        var fileHint = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        var fileMatches = profiles.Where(profile =>
        {
            var browserHint = profile.Browser.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
            var profileHint = profile.Profile.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
            return (browserHint.Length >= 4 && fileHint.Replace(" ", "", StringComparison.Ordinal).Contains(browserHint, StringComparison.Ordinal)) ||
                   (profileHint.Length >= 5 && fileHint.Replace(" ", "", StringComparison.Ordinal).Contains(profileHint, StringComparison.Ordinal));
        }).ToArray();
        if (fileMatches.Length == 1) return fileMatches[0];
        if (profiles.Count == 1) return profiles[0];

        // If an export cannot be tied to a unique profile, keep it inside a
        // real browser profile rather than manufacturing a "CSV import" tile.
        return profiles.FirstOrDefault(profile =>
                   profile.Browser.Equals("Microsoft Edge", StringComparison.OrdinalIgnoreCase) &&
                   profile.Profile.Equals("Default", StringComparison.OrdinalIgnoreCase))
               ?? profiles.FirstOrDefault(profile =>
                   profile.Profile.Equals("Default", StringComparison.OrdinalIgnoreCase))
               ?? profiles[0];
    }

    private static IReadOnlyList<BrowserDataItem> ReadPasswordCsvExports(
        List<string> warnings, IReadOnlyList<BrowserProfileCard>? detectedProfiles = null)
    {
        if (!OperatingSystem.IsWindows()) return [];
        var downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!Directory.Exists(downloads)) return [];

        var results = new List<BrowserDataItem>();
        var profiles = detectedProfiles ?? DiscoverBrowserProfiles();
        var credentialMatches = ReadPasswordProfileMatches(profiles);
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(downloads, "*.csv", SearchOption.TopDirectoryOnly)
                .OrderByDescending(path => File.GetLastWriteTimeUtc(path))
                .Take(40)
                .ToArray();
        }
        catch (Exception ex)
        {
            warnings.Add("Password export CSV scan could not read Downloads (" + ex.Message + ")");
            return results;
        }

        foreach (var file in files)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length <= 0 || info.Length > 20 * 1024 * 1024 ||
                    DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromSeconds(3))
                    continue;

                var rows = ParseCsvRows(File.ReadAllText(file));
                if (rows.Count < 2) continue;
                var headers = rows[0].Select(NormaliseCsvHeader).ToArray();
                var urlIndex = FindCsvColumn(headers, "url", "website", "origin", "loginuri", "signonrealm");
                var userIndex = FindCsvColumn(headers, "username", "user", "loginusername", "userid", "login");
                var passwordIndex = FindCsvColumn(headers, "password", "pass");
                var nameIndex = FindCsvColumn(headers, "name", "title", "sitename");
                var notesIndex = FindCsvColumn(headers, "notes", "note", "comment");
                if (urlIndex < 0 || userIndex < 0 || passwordIndex < 0) continue;

                var changedAt = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                var fileName = Path.GetFileName(file);
                var importedFromFile = 0;
                for (var rowIndex = 1; rowIndex < rows.Count && importedFromFile < 10000; rowIndex++)
                {
                    var row = rows[rowIndex];
                    var url = CsvValue(row, urlIndex).Trim();
                    if (!IsSafeHttpUrl(url)) continue;
                    var username = CsvValue(row, userIndex);
                    var password = CsvValue(row, passwordIndex);
                    if (string.IsNullOrEmpty(username) && string.IsNullOrEmpty(password)) continue;
                    var title = nameIndex >= 0 ? CsvValue(row, nameIndex) : "";
                    if (string.IsNullOrWhiteSpace(title)) title = new Uri(url).Host;
                    var notes = notesIndex >= 0 ? CsvValue(row, notesIndex) : "";
                    var owner = ResolvePasswordCsvProfile(url, username, fileName, profiles, credentialMatches);
                    var browser = owner?.Browser ?? "";
                    var profileName = owner?.Profile ?? "";
                    var folder = owner is null
                        ? "Unassigned password exports"
                        : "Passwords · " + browser + " · " + profileName;
                    results.Add(new BrowserDataItem(
                        title, url, folder,
                        browser, profileName, "credential", 0,
                        username, password)
                    {
                        Id = "password-csv-" + ShortHash(Path.GetFullPath(file).ToLowerInvariant() +
                            "|" + rowIndex + "|" + url + "|" + username),
                        ProfileId = owner?.Id ?? "",
                        ProfileName = profileName,
                        UpdatedAt = changedAt,
                        Notes = notes
                    });
                    importedFromFile++;
                }
                if (importedFromFile > 0)
                    warnings.Add("Automatically imported " + importedFromFile +
                        " password record(s) from " + fileName +
                        " into the encrypted LifeLink vault. The plaintext export remains in Downloads.");
            }
            catch (IOException)
            {
                // A browser may still be writing an export; the next background
                // profile scan will pick it up when the file is complete.
            }
            catch (Exception ex)
            {
                warnings.Add("A password export CSV could not be imported (" +
                    Path.GetFileName(file) + ": " + ex.Message + ")");
            }
        }
        return results;
    }

    private static IReadOnlyList<BrowserDataItem> ReadNetscapeCookieExports(List<string> warnings)
    {
        if (!OperatingSystem.IsWindows()) return [];
        var downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!Directory.Exists(downloads)) return [];

        var results = new List<BrowserDataItem>();
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(downloads, "*.txt", SearchOption.TopDirectoryOnly)
                .Where(path => Path.GetFileName(path).Contains("cookie", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(path => File.GetLastWriteTimeUtc(path))
                .Take(25)
                .ToArray();
        }
        catch { return results; }

        foreach (var file in files)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length <= 0 || info.Length > 12 * 1024 * 1024 ||
                    DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromSeconds(3))
                    continue;
                var lines = File.ReadAllLines(file);
                if (!lines.Any(line => line.Contains("Netscape HTTP Cookie File", StringComparison.OrdinalIgnoreCase) ||
                                       line.StartsWith("#HttpOnly_", StringComparison.Ordinal)))
                    continue;

                var fileName = Path.GetFileName(file);
                var changedAt = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                var importedFromFile = 0;
                for (var lineIndex = 0; lineIndex < lines.Length && importedFromFile < 10000; lineIndex++)
                {
                    var line = lines[lineIndex];
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var httpOnly = line.StartsWith("#HttpOnly_", StringComparison.Ordinal);
                    if (httpOnly) line = line["#HttpOnly_".Length..];
                    else if (line.StartsWith('#')) continue;

                    var columns = line.Split('\t');
                    if (columns.Length < 7) continue;
                    var rawDomain = columns[0].Trim();
                    var domain = rawDomain.TrimStart('.');
                    var path = string.IsNullOrWhiteSpace(columns[2]) ? "/" : columns[2];
                    var secure = columns[3].Equals("TRUE", StringComparison.OrdinalIgnoreCase);
                    var expiry = long.TryParse(columns[4], out var parsedExpiry) ? Math.Max(0, parsedExpiry) : 0;
                    var name = columns[5];
                    var value = string.Join("\t", columns.Skip(6));
                    if (string.IsNullOrWhiteSpace(name) || domain.Length == 0 ||
                        !System.Text.RegularExpressions.Regex.IsMatch(domain, "^[a-z0-9.-]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        continue;

                    var url = (secure ? "https://" : "http://") + domain + "/";
                    results.Add(new BrowserDataItem(
                        name, url, "Imported cookies · " + fileName,
                        "Cookie export", fileName, "cookie", 0,
                        Domain: rawDomain, Name: name, Value: value, CookiePath: path,
                        Secure: secure, HttpOnly: httpOnly, HostOnly: !rawDomain.StartsWith('.'),
                        Session: expiry <= 0, SameSite: "unspecified", ExpirationDate: expiry)
                    {
                        Id = "cookie-export-" + ShortHash(Path.GetFullPath(file).ToLowerInvariant() +
                            "|" + lineIndex + "|" + domain + "|" + path + "|" + name),
                        UpdatedAt = changedAt
                    });
                    importedFromFile++;
                }
                if (importedFromFile > 0)
                    warnings.Add("Automatically imported " + importedFromFile +
                        " cookie record(s) from " + fileName +
                        " into the encrypted LifeLink vault. The plaintext export remains in Downloads.");
            }
            catch (IOException)
            {
                // Retry on the next scan after the export file has finished writing.
            }
            catch (Exception ex)
            {
                warnings.Add("A cookie export could not be imported (" +
                    Path.GetFileName(file) + ": " + ex.Message + ")");
            }
        }
        return results;
    }

    private static List<string[]> ParseCsvRows(string csv)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < csv.Length; index++)
        {
            var character = csv[index];
            if (quoted)
            {
                if (character == '"' && index + 1 < csv.Length && csv[index + 1] == '"')
                {
                    field.Append('"');
                    index++;
                }
                else if (character == '"') quoted = false;
                else field.Append(character);
            }
            else if (character == '"') quoted = true;
            else if (character == ',')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (character == '\n')
            {
                row.Add(field.ToString());
                rows.Add(row.ToArray());
                row.Clear();
                field.Clear();
            }
            else if (character != '\r') field.Append(character);
        }
        if (quoted) throw new FormatException("The CSV contains an unfinished quoted field.");
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row.ToArray());
        }
        return rows;
    }

    private static string NormaliseCsvHeader(string value) =>
        new string((value ?? "").Trim().TrimStart('\uFEFF').Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static int FindCsvColumn(IReadOnlyList<string> headers, params string[] aliases)
    {
        for (var index = 0; index < headers.Count; index++)
            if (aliases.Contains(headers[index], StringComparer.OrdinalIgnoreCase)) return index;
        return -1;
    }

    private static string CsvValue(IReadOnlyList<string> row, int index) =>
        index >= 0 && index < row.Count ? row[index] ?? "" : "";

    private static IReadOnlyList<BrowserDataItem> ReadHistory(
        string profilePath, bool firefox, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, firefox ? "places.sqlite" : "History");
        var sql = firefox
            ? "SELECT url, COALESCE(title,url), last_visit_date, visit_count FROM moz_places WHERE url LIKE 'http%' ORDER BY last_visit_date DESC LIMIT 4000"
            : "SELECT url, COALESCE(title,url), last_visit_time, visit_count FROM urls WHERE url LIKE 'http%' ORDER BY last_visit_time DESC LIMIT 4000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var result = new List<BrowserDataItem>();
        foreach (var row in rows)
        {
            if (!IsSafeHttpUrl(row.Text1)) continue;
            long stamp = 0;
            try
            {
                stamp = firefox
                    ? DateTimeOffset.FromUnixTimeMilliseconds(row.Number / 1000).ToUnixTimeMilliseconds()
                    : new DateTimeOffset(DateTime.FromFileTimeUtc(checked(row.Number * 10))).ToUnixTimeMilliseconds();
            }
            catch { }
            result.Add(new BrowserDataItem(
                string.IsNullOrWhiteSpace(row.Text2) ? row.Text1 : row.Text2,
                row.Text1,
                "History · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "history", stamp));
        }
        return result;
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumPasswords(
        string profilePath, BrowserRoot root, BrowserProfileCard profile, List<string> warnings)
    {
        var database = Path.Combine(profilePath, "Login Data");
        const string sql = "SELECT origin_url, username_value, date_created, " +
            "CASE WHEN length(encrypted_value)>0 THEN hex(encrypted_value) ELSE hex(password_value) END " +
            "FROM logins WHERE origin_url LIKE 'http%' AND (length(encrypted_value)>0 OR length(password_value)>0) LIMIT 4000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var key = ReadChromiumEncryptionKey(profilePath, root);
        var results = new List<BrowserDataItem>();
        var locked = 0;
        foreach (var row in rows)
        {
            if (!IsSafeHttpUrl(row.Text1)) continue;
            var encrypted = ParseHex(row.Text3);
            var password = DecryptChromiumSecret(encrypted, key);
            if (password is null) { locked++; continue; }
            var stamp = ChromiumTimeToUnix(row.Number);
            results.Add(new BrowserDataItem(
                string.IsNullOrWhiteSpace(row.Text2) ? new Uri(row.Text1).Host : row.Text2,
                row.Text1, "Passwords · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "credential", stamp,
                row.Text2, password));
        }
        if (locked > 0)
            warnings.Add(profile.Browser + " · " + profile.Profile + ": " + locked +
                " password(s) are protected by App-Bound Encryption or an unsupported key format; export them from the browser to import.");
        return results;
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumCookies(
        string profilePath, BrowserRoot root, BrowserProfileCard profile, List<string> warnings)
    {
        var database = Path.Combine(profilePath, "Network", "Cookies");
        if (!File.Exists(database)) database = Path.Combine(profilePath, "Cookies");
        const string sql = "SELECT host_key, name, expires_utc, " +
            "CASE WHEN length(encrypted_value)>0 THEN 'enc:'||hex(encrypted_value) ELSE 'plain:'||value END, " +
            "path, is_secure, is_httponly, is_persistent, samesite " +
            "FROM cookies WHERE length(encrypted_value)>0 OR value<>'' LIMIT 5000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var key = ReadChromiumEncryptionKey(profilePath, root);
        var results = new List<BrowserDataItem>();
        var locked = 0;
        var appBoundLocked = 0;
        foreach (var row in rows)
        {
            var host = row.Text1.TrimStart('.');
            if (host.Length == 0 || host.Contains('/') || host.Contains(' ')) continue;
            var url = "https://" + host + "/";
            var value = row.Text3.StartsWith("plain:", StringComparison.Ordinal)
                ? row.Text3[6..]
                : row.Text3.StartsWith("enc:", StringComparison.Ordinal)
                    ? DecryptChromiumSecret(ParseHex(row.Text3[4..]), key)
                    : null;
            if (value is null) { locked++; if (row.Text3.StartsWith("enc:", StringComparison.Ordinal)) { var encrypted = ParseHex(row.Text3[4..]); if (encrypted.Length >= 3 && Encoding.ASCII.GetString(encrypted, 0, 3) == "v20") appBoundLocked++; } continue; }
            results.Add(new BrowserDataItem(
                row.Text2, url, "Cookies · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "cookie", ChromiumTimeToUnix(row.Number),
                "", "", host, row.Text2, value,
                "", "", "", "", "", "", "", "",
                row.Text5.Length == 0 ? "/" : row.Text5,
                row.Text6 == "1", row.Text7 == "1", !row.Text1.StartsWith(".", StringComparison.Ordinal),
                row.Text8 != "1", row.Text9 switch { "1" => "no_restriction", "2" => "lax", "3" => "strict", _ => "unspecified" },
                row.Number > 0 ? ChromiumTimeToUnix(row.Number) / 1000 : 0));
        }
        if (locked > 0)
            warnings.Add(profile.Browser + " · " + profile.Profile + ": " + locked +
                " cookie value(s) could not be decrypted; " + appBoundLocked +
                " use Chromium App-Bound Encryption (v20). This build imports Chromium v10/v11 AES-GCM values when the profile's DPAPI-wrapped key is available, plus legacy DPAPI-protected values. It intentionally skips v20 values because they require the originating browser's authorised protection context; use a trusted, user-initiated exporter that produces a Netscape cookie file if you need to import them.");
        return results;
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumAutofill(
        string profilePath, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, "Web Data");
        const string sql =
            "SELECT name, value, date_created, date_last_used FROM autofill WHERE value<>'' " +
            "UNION ALL SELECT 'NAME_FIRST',first_name,0,0 FROM autofill_profile_names WHERE first_name<>'' " +
            "UNION ALL SELECT 'NAME_MIDDLE',middle_name,0,0 FROM autofill_profile_names WHERE middle_name<>'' " +
            "UNION ALL SELECT 'NAME_LAST',last_name,0,0 FROM autofill_profile_names WHERE last_name<>'' " +
            "UNION ALL SELECT 'EMAIL_ADDRESS',email,0,0 FROM autofill_profile_emails WHERE email<>'' " +
            "UNION ALL SELECT 'COMPANY_NAME',company_name,0,0 FROM autofill_profiles WHERE company_name<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_LINE1',street_address,0,0 FROM autofill_profiles WHERE street_address<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_CITY',city,0,0 FROM autofill_profiles WHERE city<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_STATE',state,0,0 FROM autofill_profiles WHERE state<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_ZIP',zipcode,0,0 FROM autofill_profiles WHERE zipcode<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_COUNTRY',country_code,0,0 FROM autofill_profiles WHERE country_code<>'' " +
            "UNION ALL SELECT 'PHONE_HOME_WHOLE_NUMBER',number,0,0 FROM autofill_profile_phones WHERE number<>'' LIMIT 4000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var results = new List<BrowserDataItem>();
        foreach (var row in rows)
        {
            var value = row.Text2;
            if (string.IsNullOrWhiteSpace(value) || value.Length > 8000) continue;
            var field = MapChromiumAutofillField(row.Text1);
            if (field.Length == 0) continue;
            results.Add(new BrowserDataItem(
                row.Text1, "https://autofill.invalid/", "Autofill · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "autofill", ChromiumTimeToUnix(row.Number),
                "", "", "", row.Text1, value, field,
                "autofill-" + ShortHash(profile.Browser + "|" + profile.Profile),
                profile.Browser + " · " + profile.Profile));
        }
        return results;
    }

    private static string MapChromiumAutofillField(string name)
    {
        var key = name.Trim().ToUpperInvariant();
        if (key.Contains("EMAIL")) return "email";
        if (key.Contains("PHONE") || key.Contains("TEL")) return "tel";
        if (key.Contains("FIRST")) return "given-name";
        if (key.Contains("MIDDLE")) return "additional-name";
        if (key.Contains("LAST")) return "family-name";
        if (key.Contains("FULL") && key.Contains("NAME")) return "name";
        if (key.Contains("COMPANY") || key.Contains("ORGANIZATION")) return "organization";
        if (key.Contains("LINE1") || key.Contains("ADDRESS_HOME_STREET")) return "address-line1";
        if (key.Contains("LINE2") || key.Contains("APARTMENT")) return "address-line2";
        if (key.Contains("CITY")) return "address-level2";
        if (key.Contains("STATE")) return "address-level1";
        if (key.Contains("ZIP") || key.Contains("POSTAL")) return "postal-code";
        if (key.Contains("COUNTRY")) return "country-name";
        if (key.Contains("NAME")) return "name";
        return "";
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumPayments(
        string profilePath, BrowserRoot root, BrowserProfileCard profile, List<string> warnings)
    {
        var database = Path.Combine(profilePath, "Web Data");
        const string sql = "SELECT name_on_card, COALESCE(origin,''), expiration_month, " +
            "CAST(expiration_year AS TEXT), hex(card_number_encrypted) FROM credit_cards LIMIT 1000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var key = ReadChromiumEncryptionKey(profilePath, root);
        var results = new List<BrowserDataItem>();
        var locked = 0;
        foreach (var row in rows)
        {
            var cardNumber = DecryptChromiumSecret(ParseHex(row.Text4), key) ?? "";
            if (cardNumber.Length > 0 && !cardNumber.All(char.IsDigit)) cardNumber = "";
            if (row.Text4.Length > 0 && cardNumber.Length == 0) locked++;
            results.Add(new BrowserDataItem(
                string.IsNullOrWhiteSpace(row.Text1) ? "Saved payment card" : row.Text1,
                "https://payments.invalid/", "Payments · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "payment", 0,
                "", "", "", "expiry", "",
                "", "", "", row.Text1,
                cardNumber.Length >= 4 ? cardNumber[^4..] : "",
                row.Number.ToString(), row.Text3, cardNumber));
        }
        // Also retain server-synced masked cards. Chromium intentionally stores
        // these without a full PAN, so only the masked metadata is imported.
        const string maskedSql = "SELECT name_on_card, COALESCE(network,''), exp_month, " +
            "CAST(exp_year AS TEXT), COALESCE(last_four,'') FROM masked_credit_cards LIMIT 1000";
        var maskedRows = QuerySqlite(database, maskedSql, out _);
        foreach (var row in maskedRows)
            results.Add(new BrowserDataItem(
                string.IsNullOrWhiteSpace(row.Text1) ? "Masked payment card" : row.Text1,
                "https://payments.invalid/", "Payments · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "payment", 0,
                "", "", "", "expiry", "",
                "", "", "", row.Text1, row.Text5,
                row.Number.ToString(), row.Text3, ""));
        if (locked > 0)
            warnings.Add(profile.Browser + " · " + profile.Profile + ": " + locked +
                " saved card number(s) could not be decrypted by the current Windows/browser protection context; cardholder and expiry metadata were still imported.");
        return results;
    }

    private static byte[]? ReadChromiumEncryptionKey(string profilePath, BrowserRoot root)
    {
        var candidates = new[]
        {
            Path.Combine(profilePath, "Local State"),
            Path.Combine(Directory.GetParent(profilePath)?.FullName ?? "", "Local State"),
            Path.Combine(root.Path, "Local State"),
            Path.Combine(Directory.GetParent(root.Path)?.FullName ?? "", "Local State")
        };
        foreach (var file in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!File.Exists(file)) continue;
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                var encoded = document.RootElement.GetProperty("os_crypt").GetProperty("encrypted_key").GetString();
                if (string.IsNullOrWhiteSpace(encoded)) continue;
                var wrapped = Convert.FromBase64String(encoded);
                if (wrapped.Length <= 5 || Encoding.ASCII.GetString(wrapped, 0, 5) != "DPAPI") continue;
                return DpapiUnprotect(wrapped[5..]);
            }
            catch { }
        }
        return null;
    }

    private static string? DecryptChromiumSecret(byte[] encrypted, byte[]? key)
    {
        try
        {
            if (encrypted.Length == 0) return "";
            var prefix = encrypted.Length >= 3 ? Encoding.ASCII.GetString(encrypted, 0, 3) : "";
            if (prefix is "v10" or "v11")
            {
                if (key is null || encrypted.Length < 31) return null;
                var nonce = encrypted.AsSpan(3, 12).ToArray();
                var cipher = encrypted.AsSpan(15, encrypted.Length - 31).ToArray();
                var tag = encrypted.AsSpan(encrypted.Length - 16, 16).ToArray();
                var plain = new byte[cipher.Length];
                using var aes = new AesGcm(key, 16);
                aes.Decrypt(nonce, cipher, tag, plain);
                return Encoding.UTF8.GetString(plain);
            }
            if (prefix == "v20") return null; // Chromium App-Bound Encryption.
            return Encoding.UTF8.GetString(DpapiUnprotect(encrypted));
        }
        catch { return null; }
    }

    private static byte[] ParseHex(string value)
    {
        try { return string.IsNullOrWhiteSpace(value) ? [] : Convert.FromHexString(value); }
        catch { return []; }
    }

    private static long ChromiumTimeToUnix(long value)
    {
        try
        {
            if (value <= 0) return 0;
            return new DateTimeOffset(DateTime.FromFileTimeUtc(checked(value * 10))).ToUnixTimeMilliseconds();
        }
        catch { return 0; }
    }

    private static byte[] DpapiUnprotect(byte[] input)
    {
        var source = new DataBlob { Size = input.Length, Data = Marshal.AllocHGlobal(input.Length) };
        Marshal.Copy(input, 0, source.Data, input.Length);
        DataBlob output = default;
        try
        {
            if (!CryptUnprotectData(ref source, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref output))
                throw new CryptographicException(Marshal.GetLastWin32Error());
            var bytes = new byte[output.Size];
            Marshal.Copy(output.Data, bytes, 0, output.Size);
            return bytes;
        }
        finally
        {
            if (source.Data != IntPtr.Zero) Marshal.FreeHGlobal(source.Data);
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob input, IntPtr description, IntPtr optionalEntropy, IntPtr reserved,
        IntPtr prompt, int flags, ref DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private sealed record SqlRow(string Text1, string Text2, long Number, string Text3,
        string Text4 = "", string Text5 = "", string Text6 = "", string Text7 = "",
        string Text8 = "", string Text9 = "");

    private static IReadOnlyList<SqlRow> QuerySqlite(string path, string sql, out bool opened)
    {
        opened = false;
        var rows = new List<SqlRow>();
        if (!OperatingSystem.IsWindows() || !File.Exists(path)) return rows;
        IntPtr database = IntPtr.Zero, statement = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(path, out database, 0x00000001, IntPtr.Zero) != 0 || database == IntPtr.Zero)
                return rows;
            opened = true;
            if (sqlite3_prepare_v2(database, sql, -1, out statement, IntPtr.Zero) != 0 || statement == IntPtr.Zero)
                return rows;
            while (rows.Count < 4000 && sqlite3_step(statement) == 100)
            {
                rows.Add(new SqlRow(
                    ColumnText(statement, 0),
                    ColumnText(statement, 1),
                    sqlite3_column_int64(statement, 2),
                    ColumnText(statement, 3),
                    ColumnText(statement, 4),
                    ColumnText(statement, 5),
                    ColumnText(statement, 6),
                    ColumnText(statement, 7),
                    ColumnText(statement, 8),
                    ColumnText(statement, 9)));
            }
        }
        catch (DllNotFoundException) { opened = false; }
        catch (EntryPointNotFoundException) { opened = false; }
        catch { }
        finally
        {
            if (statement != IntPtr.Zero) try { sqlite3_finalize(statement); } catch { }
            if (database != IntPtr.Zero) try { sqlite3_close(database); } catch { }
        }
        return rows;
    }

    private static string ColumnText(IntPtr statement, int column)
    {
        var pointer = sqlite3_column_text(statement, column);
        return pointer == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(pointer) ?? "";
    }

    private static string GetString(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object) return "";
        foreach (var item in element.EnumerateObject())
            if (item.Name.Equals(property, IgnoreCase))
                return item.Value.ValueKind == JsonValueKind.String ? item.Value.GetString() ?? "" : item.Value.ToString();
        return "";
    }

    private static bool IsSafeHttpUrl(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 4096 &&
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
        string.IsNullOrEmpty(uri.UserInfo) &&
        !string.IsNullOrWhiteSpace(uri.Host);

    private static string ShortHash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant()[..24];

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_open_v2")]
    private static extern int sqlite3_open_v2(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string filename, out IntPtr database,
        int flags, IntPtr vfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_prepare_v2")]
    private static extern int sqlite3_prepare_v2(
        IntPtr database, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql,
        int byteCount, out IntPtr statement, IntPtr tail);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_step")]
    private static extern int sqlite3_step(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_column_text")]
    private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_column_int64")]
    private static extern long sqlite3_column_int64(IntPtr statement, int column);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_finalize")]
    private static extern int sqlite3_finalize(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_close")]
    private static extern int sqlite3_close(IntPtr database);
}
 -and $appIdMatch.Success) {
                  $browser = if ($target -match '(?i)msedge_proxy\.exe
              } catch { }
            }
            @($items) | ConvertTo-Json -Compress
            """;

        try
        {
            var powershell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                @"WindowsPowerShell\v1.0\powershell.exe");
            if (!File.Exists(powershell)) powershell = "powershell.exe";
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = powershell,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    ArgumentList = { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script }
                }
            };

            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(10000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return [];
            }

            var output = outputTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output)) return [];
            using var document = JsonDocument.Parse(output);
            var entries = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().ToArray()
                : document.RootElement.ValueKind == JsonValueKind.Object
                    ? [document.RootElement]
                    : [];

            return entries
                .Select(entry => new InstalledPwaShortcut(
                    GetString(entry, "Name").Trim(),
                    GetString(entry, "Path"),
                    GetString(entry, "Browser")))
                .Where(item => !string.IsNullOrWhiteSpace(item.Name) &&
                    !string.IsNullOrWhiteSpace(item.Path) && File.Exists(item.Path) &&
                    IsUserFacingApp(item.Name))
                .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .Take(300)
                .ToArray();
        }
        catch
        {
            // PWA shortcut inspection is optional and must not block Windows app discovery.
            return [];
        }
    }

    private static bool IsUserFacingApp(string rawName)
    {
        var name = rawName.Trim();
        if (name.Length < 2 || name.StartsWith(".", StringComparison.Ordinal)) return false;

        var normalised = NormaliseAppName(name);
        if (normalised.Length == 0) return false;

        // Exclude Windows management surfaces, installers, maintenance entries,
        // runtimes, drivers and developer components from the everyday Apps shelf.
        string[] exactExclusions =
        [
            "settings", "control panel", "windows tools", "windows administrative tools",
            "windows security", "get help", "tips", "feedback hub", "quick assist",
            "task manager", "registry editor", "event viewer", "services",
            "computer management", "device manager", "disk cleanup", "defragment and optimize drives",
            "resource monitor", "performance monitor", "system configuration",
            "windows powershell", "powershell ise", "command prompt", "terminal (administrator)",
            "remote desktop connection", "odbc data sources", "print management",
            "windows memory diagnostic", "character map", "steps recorder"
        ];
        if (exactExclusions.Any(item => item.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return false;

        string[] excludedPhrases =
        [
            "visual c++", "redistributable", "runtime", "driver package", "device driver",
            "firmware", "language pack", "sdk", "software development kit",
            "update for", "security update", "hotfix", "setup", "installer",
            "uninstall", "repair tool", "crash handler", "webview2 runtime",
            "edge update", "chrome update", "windows app runtime"
        ];
        if (excludedPhrases.Any(item => name.Contains(item, StringComparison.OrdinalIgnoreCase)))
            return false;

        // These are useful apps despite being supplied by Microsoft/Windows.
        // The filter is intentionally not a blanket "hide Microsoft" rule.
        return true;
    }

    private static string NormaliseAppName(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static IReadOnlyList<StartMenuApp> ReadWindowsStartApps()
    {
        var result = new List<StartMenuApp>();
        try
        {
            var powershell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                @"WindowsPowerShell\v1.0\powershell.exe");
            if (!File.Exists(powershell)) powershell = "powershell.exe";
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = powershell,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    ArgumentList =
                    {
                        "-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
                        "Get-StartApps | Select-Object Name, AppID | ConvertTo-Json -Compress"
                    }
                }
            };
            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(7000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return result;
            }
            var output = outputTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output)) return result;

            using var document = JsonDocument.Parse(output);
            var entries = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().ToArray()
                : [document.RootElement];

            foreach (var entry in entries)
            {
                var name = GetString(entry, "Name");
                var appId = GetString(entry, "AppID");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(appId) ||
                    appId.Length > 240 || appId.Contains('/') || appId.Contains('\\') ||
                    !IsUserFacingApp(name)) continue;
                var id = "startapp:" + ShortHash(appId);
                if (result.Any(item => item.Id == id)) continue;
                result.Add(new StartMenuApp(name.Trim()[..Math.Min(100, name.Trim().Length)], appId, id));
                if (result.Count >= 200) break;
            }
        }
        catch
        {
            // Device discovery is optional and must never prevent LifeLink startup.
        }
        return result;
    }

    private static IReadOnlyList<RegisteredApp> ReadRegisteredApplications()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var result = new List<RegisteredApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var locations = new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Default)
        };

        foreach (var (hive, view) in locations)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;

                foreach (var keyName in uninstall.GetSubKeyNames().Take(2500))
                {
                    if (result.Count >= 500) break;
                    try
                    {
                        using var entry = uninstall.OpenSubKey(keyName);
                        if (entry is null || Convert.ToInt32(entry.GetValue("SystemComponent", 0)) == 1) continue;
                        var name = Convert.ToString(entry.GetValue("DisplayName"))?.Trim() ?? "";
                        if (string.IsNullOrWhiteSpace(name) || name.Length > 140 ||
                            !IsUserFacingApp(name)) continue;
                        var rawIcon = Convert.ToString(entry.GetValue("DisplayIcon")) ?? "";
                        var executable = ExtractExecutablePath(rawIcon);
                        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable)) continue;
                        var fileName = Path.GetFileName(executable);
                        if (fileName.Equals("msiexec.exe", IgnoreCase) ||
                            fileName.StartsWith("unins", IgnoreCase) ||
                            fileName.Contains("uninstall", IgnoreCase) ||
                            fileName.Equals("setup.exe", IgnoreCase)) continue;
                        if (seen.Contains(executable)) continue;
                        seen.Add(executable);
                        result.Add(new RegisteredApp(name, executable,
                            "registryapp:" + ShortHash(name + "|" + executable)));
                    }
                    catch { /* A single damaged registry entry must not stop discovery. */ }
                }
            }
            catch { /* Registry access is optional and can be restricted by policy. */ }
        }

        return result.OrderBy(app => app.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string ExtractExecutablePath(string rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue)) return "";
        var expanded = Environment.ExpandEnvironmentVariables(rawValue.Trim());
        var extension = expanded.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (extension < 0) return "";
        var candidate = expanded[..(extension + 4)].Trim().Trim('"');
        try
        {
            if (!Path.IsPathFullyQualified(candidate)) return "";
            return Path.GetFullPath(candidate);
        }
        catch { return ""; }
    }

    public static IReadOnlyList<BrowserProfileCard> DiscoverBrowserProfiles()
    {
        var result = new List<BrowserProfileCard>();
        foreach (var root in BrowserRoots())
        {
            if (!root.Firefox && !Directory.Exists(root.Path)) continue;
            try
            {
                foreach (var profilePath in ProfileDirectories(root))
                {
                    var profileName = root.Firefox
                        ? ReadFirefoxProfileName(root, profilePath)
                        : (new DirectoryInfo(profilePath).Name.Equals("User Data", IgnoreCase)
                            ? "Default"
                            : new DirectoryInfo(profilePath).Name);
                    var identity = ReadProfileIdentity(root, profilePath);
                    var bookmarksPath = Path.Combine(profilePath, root.Firefox ? "places.sqlite" : "Bookmarks");
                    var historyPath = Path.Combine(profilePath, root.Firefox ? "places.sqlite" : "History");
                    var bookmarkCount = root.Firefox ? -1 : CountChromiumBookmarks(bookmarksPath);
                    result.Add(new BrowserProfileCard(
                        "browser:" + ShortHash(root.Name + "|" + profilePath),
                        root.Name, profileName,
                        identity.Name, identity.Email,
                        bookmarkCount, File.Exists(historyPath),
                        false));
                }
            }
            catch
            {
                // A damaged or locked browser profile is simply skipped.
            }
        }
        return result.OrderBy(item => item.Browser).ThenBy(item => item.Profile).ToArray();
    }

    public static BrowserDataImportResult ImportBrowserData(
        IEnumerable<string> profileIds, bool includeProtectedData)
    {
        var requested = new HashSet<string>(
            (profileIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.Ordinal);
        var items = new List<BrowserDataItem>();
        var warnings = new List<string>();
        var profiles = 0;

        var detectedProfiles = DiscoverBrowserProfiles();
        foreach (var profile in detectedProfiles)
        {
            if (!requested.Contains(profile.Id)) continue;
            profiles++;
            var root = BrowserRoots().FirstOrDefault(item => item.Name == profile.Browser);
            if (root is null) continue;
            var profilePath = ResolveProfilePath(root, profile);
            if (string.IsNullOrWhiteSpace(profilePath)) continue;

            var bookmarkFolder = "Bookmarks · " + profile.Browser + " · " + profile.Profile;
            try
            {
                if (root.Firefox)
                    items.AddRange(ReadFirefoxBookmarks(profilePath, bookmarkFolder, profile));
                else
                    items.AddRange(ReadChromiumBookmarks(profilePath, bookmarkFolder, profile));
            }
            catch (Exception ex)
            {
                warnings.Add(profile.Browser + " · " + profile.Profile + ": bookmarks could not be read (" + ex.Message + ")");
            }

            if (!root.Firefox)
            {
                try
                {
                    items.AddRange(ReadChromiumDownloads(profilePath, profile));
                }
                catch (Exception ex)
                {
                    warnings.Add(profile.Browser + " · " + profile.Profile + ": downloads could not be read (" + ex.Message + ")");
                }
            }

            if (includeProtectedData)
            {
                // Read protected categories only while the encrypted LifeLink Vault
                // has explicitly requested them under an active import lease.
                if (!root.Firefox)
                {
                    try { items.AddRange(ReadChromiumPasswords(profilePath, root, profile, warnings)); }
                    catch (Exception ex) { warnings.Add(profile.Browser + " · " + profile.Profile + ": saved passwords could not be read (" + ex.Message + ")"); }
                    try { items.AddRange(ReadChromiumCookies(profilePath, root, profile, warnings)); }
                    catch (Exception ex) { warnings.Add(profile.Browser + " · " + profile.Profile + ": cookies could not be read (" + ex.Message + ")"); }
                    try { items.AddRange(ReadChromiumAutofill(profilePath, profile)); }
                    catch (Exception ex) { warnings.Add(profile.Browser + " · " + profile.Profile + ": autofill data could not be read (" + ex.Message + ")"); }
                    try { items.AddRange(ReadChromiumPayments(profilePath, root, profile, warnings)); }
                    catch (Exception ex) { warnings.Add(profile.Browser + " · " + profile.Profile + ": payment metadata could not be read (" + ex.Message + ")"); }
                }
                else
                {
                    // Firefox-family login and cookie values use NSS profile encryption.
                    // Do not silently claim they were imported: the user can import the
                    // browser's authorised CSV/cookie export through the vault UI.
                    if (File.Exists(Path.Combine(profilePath, "logins.json")))
                        warnings.Add(profile.Browser + " · " + profile.Profile + ": Firefox saved logins require an authorised password CSV export (NSS-encrypted logins are not decrypted by LifeLink).");
                    if (File.Exists(Path.Combine(profilePath, "cookies.sqlite")))
                        warnings.Add(profile.Browser + " · " + profile.Profile + ": Firefox cookies require an authorised cookie export; protected NSS cookie values are not decrypted by LifeLink.");
                    if (File.Exists(Path.Combine(profilePath, "formhistory.sqlite")))
                        warnings.Add(profile.Browser + " · " + profile.Profile + ": Firefox form history detected; export/import support is not yet available for this profile.");
                }

                try
                {
                    var history = ReadHistory(profilePath, root.Firefox, profile);
                    items.AddRange(history);
                    if (history.Count == 0 && profile.HasHistory)
                        warnings.Add(profile.Browser + " · " + profile.Profile + ": history was unavailable or contained no readable HTTP/HTTPS visits.");
                }
                catch (Exception ex)
                {
                    warnings.Add(profile.Browser + " · " + profile.Profile + ": history could not be read (" + ex.Message + ")");
                }
            }

            if (items.Count > 12000) break;
        }

        // Password-manager CSVs and Netscape cookie exports are written by the
        // browser only after the user explicitly exports them. Once present in
        // Downloads, LifeLink imports them automatically into the unlocked vault.
        if (includeProtectedData)
        {
            items.AddRange(ReadPasswordCsvExports(warnings, detectedProfiles));
            items.AddRange(ReadNetscapeCookieExports(warnings));
        }

        var unique = items
            .Where(item => IsSafeHttpUrl(item.Url))
            .GroupBy(item => item.Kind + "|" + item.Url + "|" + item.Folder + "|" + item.Title + "|" + item.Name + "|" + item.Username + "|" + item.Value + "|" + item.Password + "|" + item.ProfileId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.LastVisitedAt).First())
            .Take(12000)
            .ToArray();

        if (includeProtectedData && !OperatingSystem.IsWindows())
            warnings.Add("Browser history import is available only in LifeLink Desktop on Windows.");
        return new BrowserDataImportResult(unique, profiles, warnings.Distinct().Take(40).ToArray());
    }

    public static BrowserDataImportResult ImportDownloadedExports()
    {
        if (!OperatingSystem.IsWindows())
            return new BrowserDataImportResult([], 0, ["Downloaded browser export import is available only in LifeLink Desktop on Windows."]);
        var warnings = new List<string>();
        var items = new List<BrowserDataItem>();
        var detectedProfiles = DiscoverBrowserProfiles();
        items.AddRange(ReadPasswordCsvExports(warnings, detectedProfiles));
        items.AddRange(ReadNetscapeCookieExports(warnings));
        var unique = items.Where(item => IsSafeHttpUrl(item.Url))
            .GroupBy(item => item.Kind + "|" + item.Url + "|" + item.Folder + "|" + item.Title + "|" +
                             item.Name + "|" + item.Username + "|" + item.Value + "|" + item.Password + "|" + item.ProfileId,
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.UpdatedAt).First())
            .Take(12000).ToArray();
        return new BrowserDataImportResult(unique, 0, warnings.Distinct().Take(40).ToArray());
    }

    private static IEnumerable<BrowserRoot> BrowserRoots()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return
        [
            new("Microsoft Edge", Path.Combine(local, "Microsoft", "Edge", "User Data")),
            new("Google Chrome", Path.Combine(local, "Google", "Chrome", "User Data")),
            new("Brave", Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data")),
            new("Vivaldi", Path.Combine(local, "Vivaldi", "User Data")),
            new("Chromium", Path.Combine(local, "Chromium", "User Data")),
            new("Yandex Browser", Path.Combine(local, "Yandex", "YandexBrowser", "User Data")),
            new("Opera", Path.Combine(roaming, "Opera Software", "Opera Stable")),
            new("Opera GX", Path.Combine(roaming, "Opera Software", "Opera GX Stable")),
            new("Mozilla Firefox", Path.Combine(roaming, "Mozilla", "Firefox", "Profiles"), true),
            new("LibreWolf", Path.Combine(roaming, "librewolf", "Profiles"), true),
            new("Waterfox", Path.Combine(roaming, "Waterfox", "Profiles"), true),
            new("Floorp", Path.Combine(roaming, "Floorp", "Profiles"), true)
        ];
    }

    private static IEnumerable<string> ProfileDirectories(BrowserRoot root)
    {
        if (root.Firefox)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var iniDirectory = Directory.GetParent(root.Path)?.FullName;
            var profileIni = string.IsNullOrWhiteSpace(iniDirectory)
                ? ""
                : Path.Combine(iniDirectory, "profiles.ini");

            // Firefox-family browsers can keep profiles outside the default Profiles
            // directory. Read profiles.ini first, then include conventional folders.
            if (File.Exists(profileIni))
            {
                string? profilePath = null;
                var isRelative = true;
                // Declare the iterator buffer before the local function captures it.
                var yieldBuffer = new List<string>();
                void AddCurrent()
                {
                    if (string.IsNullOrWhiteSpace(profilePath)) return;
                    var resolved = isRelative && !string.IsNullOrWhiteSpace(iniDirectory)
                        ? Path.GetFullPath(Path.Combine(iniDirectory, profilePath))
                        : Path.GetFullPath(profilePath);
                    if (File.Exists(Path.Combine(resolved, "places.sqlite")) && seen.Add(resolved))
                        yieldBuffer.Add(resolved);
                }
                foreach (var rawLine in File.ReadLines(profileIni))
                {
                    var line = rawLine.Trim();
                    if (line.StartsWith("[Profile", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("[Install", StringComparison.OrdinalIgnoreCase))
                    {
                        AddCurrent();
                        profilePath = null;
                        isRelative = true;
                        continue;
                    }
                    var separator = line.IndexOf('=');
                    if (separator <= 0) continue;
                    var key = line[..separator].Trim();
                    var value = line[(separator + 1)..].Trim();
                    if (key.Equals("Path", StringComparison.OrdinalIgnoreCase)) profilePath = value;
                    else if (key.Equals("IsRelative", StringComparison.OrdinalIgnoreCase))
                        isRelative = value != "0";
                }
                AddCurrent();
                foreach (var resolved in yieldBuffer) yield return resolved;
            }

            if (!Directory.Exists(root.Path)) yield break;
            foreach (var directory in Directory.EnumerateDirectories(root.Path))
                if (File.Exists(Path.Combine(directory, "places.sqlite")) && seen.Add(directory))
                    yield return directory;
            yield break;
        }

        if (File.Exists(Path.Combine(root.Path, "Bookmarks")))
        {
            yield return root.Path;
            yield break;
        }
        if (!Directory.Exists(root.Path)) yield break;

        foreach (var directory in Directory.EnumerateDirectories(root.Path))
        {
            var name = new DirectoryInfo(directory).Name;
            if (name.Equals("Default", IgnoreCase) ||
                name.StartsWith("Profile ", IgnoreCase) ||
                name.Equals("Guest Profile", IgnoreCase))
            {
                if (File.Exists(Path.Combine(directory, "Bookmarks")) ||
                    File.Exists(Path.Combine(directory, "History")))
                    yield return directory;
            }
        }
    }

    private static string ResolveProfilePath(BrowserRoot root, BrowserProfileCard card)
    {
        foreach (var path in ProfileDirectories(root))
        {
            var id = "browser:" + ShortHash(root.Name + "|" + path);
            if (string.Equals(id, card.Id, StringComparison.Ordinal)) return path;
        }
        return "";
    }

    private static string ReadFirefoxProfileName(BrowserRoot root, string profilePath)
    {
        var fallback = new DirectoryInfo(profilePath).Name;
        try
        {
            var iniDirectory = Directory.GetParent(root.Path)?.FullName;
            if (string.IsNullOrWhiteSpace(iniDirectory)) return fallback;
            var profileIni = Path.Combine(iniDirectory, "profiles.ini");
            if (!File.Exists(profileIni)) return fallback;

            string? currentPath = null;
            string? currentName = null;
            var isRelative = true;
            string? MatchCurrent()
            {
                if (string.IsNullOrWhiteSpace(currentPath)) return null;
                var resolved = isRelative
                    ? Path.GetFullPath(Path.Combine(iniDirectory, currentPath))
                    : Path.GetFullPath(currentPath);
                return resolved.Equals(Path.GetFullPath(profilePath), StringComparison.OrdinalIgnoreCase)
                    ? currentName
                    : null;
            }

            foreach (var rawLine in File.ReadLines(profileIni))
            {
                var line = rawLine.Trim();
                if (line.StartsWith("[Profile", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("[Install", StringComparison.OrdinalIgnoreCase))
                {
                    var matched = MatchCurrent();
                    if (!string.IsNullOrWhiteSpace(matched)) return matched;
                    currentPath = null;
                    currentName = null;
                    isRelative = true;
                    continue;
                }

                var separator = line.IndexOf('=');
                if (separator <= 0) continue;
                var key = line[..separator].Trim();
                var value = line[(separator + 1)..].Trim();
                if (key.Equals("Path", StringComparison.OrdinalIgnoreCase)) currentPath = value;
                else if (key.Equals("Name", StringComparison.OrdinalIgnoreCase)) currentName = value;
                else if (key.Equals("IsRelative", StringComparison.OrdinalIgnoreCase)) isRelative = value != "0";
            }

            return MatchCurrent() is { Length: > 0 } name ? name : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static (string Name, string Email) ReadProfileIdentity(BrowserRoot root, string profilePath)
    {
        try
        {
            if (root.Firefox) return (ReadFirefoxProfileName(root, profilePath), "");
            var localState = Path.Combine(root.Path, "Local State");
            if (!File.Exists(localState)) return (new DirectoryInfo(profilePath).Name, "");
            using var document = JsonDocument.Parse(File.ReadAllText(localState));
            if (!document.RootElement.TryGetProperty("profile", out var profile) ||
                !profile.TryGetProperty("info_cache", out var cache)) return (new DirectoryInfo(profilePath).Name, "");
            var key = new DirectoryInfo(profilePath).Name;
            if (!cache.TryGetProperty(key, out var info)) return (key, "");
            var name = GetString(info, "name");
            var accountName = GetString(info, "gaia_name");
            var email = GetString(info, "user_name");
            return (!string.IsNullOrWhiteSpace(accountName) ? accountName : name, email);
        }
        catch { return (new DirectoryInfo(profilePath).Name, ""); }
    }

    private static int CountChromiumBookmarks(string file)
    {
        if (!File.Exists(file)) return 0;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var count = 0;
            void Walk(JsonElement node)
            {
                if (count >= 20000 || node.ValueKind != JsonValueKind.Object) return;
                if (GetString(node, "type") == "url") { count++; return; }
                if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                    foreach (var child in children.EnumerateArray()) Walk(child);
            }
            foreach (var property in document.RootElement.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.Object) Walk(property.Value);
            return count;
        }
        catch { return 0; }
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumBookmarks(
        string profilePath, string folder, BrowserProfileCard profile)
    {
        var file = Path.Combine(profilePath, "Bookmarks");
        if (!File.Exists(file)) return [];
        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var result = new List<BrowserDataItem>();
        void Walk(JsonElement node, string parent, int depth)
        {
            if (depth > 24 || result.Count >= 4000 || node.ValueKind != JsonValueKind.Object) return;
            var type = GetString(node, "type");
            if (type == "url")
            {
                var url = GetString(node, "url");
                if (IsSafeHttpUrl(url))
                    result.Add(new BrowserDataItem(
                        GetString(node, "name") is { Length: > 0 } name ? name : url,
                        url, parent, profile.Browser, profile.Profile, "bookmark", 0));
                return;
            }
            var label = GetString(node, "name");
            var next = string.IsNullOrWhiteSpace(label) ? parent : parent + " / " + label.Trim().Replace("\\", "/");
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                foreach (var child in children.EnumerateArray()) Walk(child, next, depth + 1);
        }

        if (document.RootElement.TryGetProperty("roots", out var roots) && roots.ValueKind == JsonValueKind.Object)
            foreach (var root in roots.EnumerateObject()) Walk(root.Value, folder, 0);
        return result;
    }

    private static IReadOnlyList<BrowserDataItem> ReadFirefoxBookmarks(
        string profilePath, string folder, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, "places.sqlite");
        const string sql = "SELECT p.url, COALESCE(b.title,p.title), COALESCE(parent.title,'Bookmarks') " +
                           "FROM moz_bookmarks b JOIN moz_places p ON p.id=b.fk " +
                           "LEFT JOIN moz_bookmarks parent ON parent.id=b.parent " +
                           "WHERE b.type=1 AND p.url LIKE 'http%' LIMIT 4000";
        var rows = QuerySqlite(database, sql, out _);
        return rows.Select(row => new BrowserDataItem(
            string.IsNullOrWhiteSpace(row.Text2) ? row.Text1 : row.Text2,
            row.Text1, folder + " / " + row.Text3,
            profile.Browser, profile.Profile, "bookmark", 0)).ToArray();
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumDownloads(
        string profilePath, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, "History");
        const string sql = "SELECT tab_url, target_path, start_time, total_bytes " +
                           "FROM downloads WHERE tab_url LIKE 'http%' AND target_path<>'' " +
                           "ORDER BY start_time DESC LIMIT 4000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var result = new List<BrowserDataItem>();
        foreach (var row in rows)
        {
            if (!IsSafeHttpUrl(row.Text1)) continue;
            long stamp = 0;
            try
            {
                stamp = new DateTimeOffset(
                    DateTime.FromFileTimeUtc(checked(row.Number * 10)))
                    .ToUnixTimeMilliseconds();
            }
            catch { }
            var fileName = Path.GetFileName(row.Text2);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = "Downloaded file";
            result.Add(new BrowserDataItem(
                fileName,
                row.Text1,
                "Downloads · " + profile.Browser + " · " + profile.Profile,
                profile.Browser,
                profile.Profile,
                "download",
                stamp));
        }
        return result;
    }

    private static string PasswordMatchKey(string url, string username)
    {
        if (string.IsNullOrWhiteSpace(username) || !IsSafeHttpUrl(url)) return "";
        try
        {
            var host = new Uri(url).IdnHost.Trim().TrimEnd('.').ToLowerInvariant();
            if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
            return host + "|" + username.Trim().ToLowerInvariant();
        }
        catch { return ""; }
    }

    // Password exports do not carry a reliable browser-profile ID. Match each
    // credential against the non-secret origin/username metadata in each
    // detected profile's Login Data database. No password decryption is used
    // for this mapping, and App-Bound Encryption remains untouched.
    private static Dictionary<string, List<BrowserProfileCard>> ReadPasswordProfileMatches(
        IReadOnlyList<BrowserProfileCard> profiles)
    {
        var matches = new Dictionary<string, List<BrowserProfileCard>>(StringComparer.OrdinalIgnoreCase);
        var roots = BrowserRoots().ToArray();
        foreach (var profile in profiles)
        {
            var root = roots.FirstOrDefault(item => item.Name.Equals(profile.Browser, StringComparison.OrdinalIgnoreCase));
            if (root is null || root.Firefox) continue;
            var profilePath = ResolveProfilePath(root, profile);
            if (string.IsNullOrWhiteSpace(profilePath)) continue;
            var database = Path.Combine(profilePath, "Login Data");
            const string sql = "SELECT origin_url, username_value FROM logins WHERE origin_url LIKE 'http%' AND username_value<>'' LIMIT 4000";
            var rows = QuerySqlite(database, sql, out var opened);
            if (!opened) continue;
            foreach (var row in rows)
            {
                var key = PasswordMatchKey(row.Text1, row.Text2);
                if (key.Length == 0) continue;
                if (!matches.TryGetValue(key, out var owners))
                    matches[key] = owners = [];
                if (!owners.Any(item => item.Id == profile.Id)) owners.Add(profile);
            }
        }
        return matches;
    }

    private static BrowserProfileCard? ResolvePasswordCsvProfile(
        string url, string username, string fileName,
        IReadOnlyList<BrowserProfileCard> profiles,
        IReadOnlyDictionary<string, List<BrowserProfileCard>> credentialMatches)
    {
        if (profiles.Count == 0) return null;
        var key = PasswordMatchKey(url, username);
        if (key.Length > 0 && credentialMatches.TryGetValue(key, out var owners))
        {
            if (owners.Count == 1) return owners[0];
            if (owners.Count > 1)
            {
                var hint = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
                var hinted = owners.Where(profile =>
                    hint.Contains(profile.Browser.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant(), StringComparison.Ordinal) ||
                    hint.Contains(profile.Profile.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant(), StringComparison.Ordinal))
                    .ToArray();
                if (hinted.Length == 1) return hinted[0];
            }
        }

        // A browser may put a profile/browser hint in the export filename.
        var fileHint = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        var fileMatches = profiles.Where(profile =>
        {
            var browserHint = profile.Browser.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
            var profileHint = profile.Profile.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
            return (browserHint.Length >= 4 && fileHint.Replace(" ", "", StringComparison.Ordinal).Contains(browserHint, StringComparison.Ordinal)) ||
                   (profileHint.Length >= 5 && fileHint.Replace(" ", "", StringComparison.Ordinal).Contains(profileHint, StringComparison.Ordinal));
        }).ToArray();
        if (fileMatches.Length == 1) return fileMatches[0];
        if (profiles.Count == 1) return profiles[0];

        // If an export cannot be tied to a unique profile, keep it inside a
        // real browser profile rather than manufacturing a "CSV import" tile.
        return profiles.FirstOrDefault(profile =>
                   profile.Browser.Equals("Microsoft Edge", StringComparison.OrdinalIgnoreCase) &&
                   profile.Profile.Equals("Default", StringComparison.OrdinalIgnoreCase))
               ?? profiles.FirstOrDefault(profile =>
                   profile.Profile.Equals("Default", StringComparison.OrdinalIgnoreCase))
               ?? profiles[0];
    }

    private static IReadOnlyList<BrowserDataItem> ReadPasswordCsvExports(
        List<string> warnings, IReadOnlyList<BrowserProfileCard>? detectedProfiles = null)
    {
        if (!OperatingSystem.IsWindows()) return [];
        var downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!Directory.Exists(downloads)) return [];

        var results = new List<BrowserDataItem>();
        var profiles = detectedProfiles ?? DiscoverBrowserProfiles();
        var credentialMatches = ReadPasswordProfileMatches(profiles);
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(downloads, "*.csv", SearchOption.TopDirectoryOnly)
                .OrderByDescending(path => File.GetLastWriteTimeUtc(path))
                .Take(40)
                .ToArray();
        }
        catch (Exception ex)
        {
            warnings.Add("Password export CSV scan could not read Downloads (" + ex.Message + ")");
            return results;
        }

        foreach (var file in files)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length <= 0 || info.Length > 20 * 1024 * 1024 ||
                    DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromSeconds(3))
                    continue;

                var rows = ParseCsvRows(File.ReadAllText(file));
                if (rows.Count < 2) continue;
                var headers = rows[0].Select(NormaliseCsvHeader).ToArray();
                var urlIndex = FindCsvColumn(headers, "url", "website", "origin", "loginuri", "signonrealm");
                var userIndex = FindCsvColumn(headers, "username", "user", "loginusername", "userid", "login");
                var passwordIndex = FindCsvColumn(headers, "password", "pass");
                var nameIndex = FindCsvColumn(headers, "name", "title", "sitename");
                var notesIndex = FindCsvColumn(headers, "notes", "note", "comment");
                if (urlIndex < 0 || userIndex < 0 || passwordIndex < 0) continue;

                var changedAt = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                var fileName = Path.GetFileName(file);
                var importedFromFile = 0;
                for (var rowIndex = 1; rowIndex < rows.Count && importedFromFile < 10000; rowIndex++)
                {
                    var row = rows[rowIndex];
                    var url = CsvValue(row, urlIndex).Trim();
                    if (!IsSafeHttpUrl(url)) continue;
                    var username = CsvValue(row, userIndex);
                    var password = CsvValue(row, passwordIndex);
                    if (string.IsNullOrEmpty(username) && string.IsNullOrEmpty(password)) continue;
                    var title = nameIndex >= 0 ? CsvValue(row, nameIndex) : "";
                    if (string.IsNullOrWhiteSpace(title)) title = new Uri(url).Host;
                    var notes = notesIndex >= 0 ? CsvValue(row, notesIndex) : "";
                    var owner = ResolvePasswordCsvProfile(url, username, fileName, profiles, credentialMatches);
                    var browser = owner?.Browser ?? "";
                    var profileName = owner?.Profile ?? "";
                    var folder = owner is null
                        ? "Unassigned password exports"
                        : "Passwords · " + browser + " · " + profileName;
                    results.Add(new BrowserDataItem(
                        title, url, folder,
                        browser, profileName, "credential", 0,
                        username, password)
                    {
                        Id = "password-csv-" + ShortHash(Path.GetFullPath(file).ToLowerInvariant() +
                            "|" + rowIndex + "|" + url + "|" + username),
                        ProfileId = owner?.Id ?? "",
                        ProfileName = profileName,
                        UpdatedAt = changedAt,
                        Notes = notes
                    });
                    importedFromFile++;
                }
                if (importedFromFile > 0)
                    warnings.Add("Automatically imported " + importedFromFile +
                        " password record(s) from " + fileName +
                        " into the encrypted LifeLink vault. The plaintext export remains in Downloads.");
            }
            catch (IOException)
            {
                // A browser may still be writing an export; the next background
                // profile scan will pick it up when the file is complete.
            }
            catch (Exception ex)
            {
                warnings.Add("A password export CSV could not be imported (" +
                    Path.GetFileName(file) + ": " + ex.Message + ")");
            }
        }
        return results;
    }

    private static IReadOnlyList<BrowserDataItem> ReadNetscapeCookieExports(List<string> warnings)
    {
        if (!OperatingSystem.IsWindows()) return [];
        var downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!Directory.Exists(downloads)) return [];

        var results = new List<BrowserDataItem>();
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(downloads, "*.txt", SearchOption.TopDirectoryOnly)
                .Where(path => Path.GetFileName(path).Contains("cookie", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(path => File.GetLastWriteTimeUtc(path))
                .Take(25)
                .ToArray();
        }
        catch { return results; }

        foreach (var file in files)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length <= 0 || info.Length > 12 * 1024 * 1024 ||
                    DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromSeconds(3))
                    continue;
                var lines = File.ReadAllLines(file);
                if (!lines.Any(line => line.Contains("Netscape HTTP Cookie File", StringComparison.OrdinalIgnoreCase) ||
                                       line.StartsWith("#HttpOnly_", StringComparison.Ordinal)))
                    continue;

                var fileName = Path.GetFileName(file);
                var changedAt = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                var importedFromFile = 0;
                for (var lineIndex = 0; lineIndex < lines.Length && importedFromFile < 10000; lineIndex++)
                {
                    var line = lines[lineIndex];
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var httpOnly = line.StartsWith("#HttpOnly_", StringComparison.Ordinal);
                    if (httpOnly) line = line["#HttpOnly_".Length..];
                    else if (line.StartsWith('#')) continue;

                    var columns = line.Split('\t');
                    if (columns.Length < 7) continue;
                    var rawDomain = columns[0].Trim();
                    var domain = rawDomain.TrimStart('.');
                    var path = string.IsNullOrWhiteSpace(columns[2]) ? "/" : columns[2];
                    var secure = columns[3].Equals("TRUE", StringComparison.OrdinalIgnoreCase);
                    var expiry = long.TryParse(columns[4], out var parsedExpiry) ? Math.Max(0, parsedExpiry) : 0;
                    var name = columns[5];
                    var value = string.Join("\t", columns.Skip(6));
                    if (string.IsNullOrWhiteSpace(name) || domain.Length == 0 ||
                        !System.Text.RegularExpressions.Regex.IsMatch(domain, "^[a-z0-9.-]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        continue;

                    var url = (secure ? "https://" : "http://") + domain + "/";
                    results.Add(new BrowserDataItem(
                        name, url, "Imported cookies · " + fileName,
                        "Cookie export", fileName, "cookie", 0,
                        Domain: rawDomain, Name: name, Value: value, CookiePath: path,
                        Secure: secure, HttpOnly: httpOnly, HostOnly: !rawDomain.StartsWith('.'),
                        Session: expiry <= 0, SameSite: "unspecified", ExpirationDate: expiry)
                    {
                        Id = "cookie-export-" + ShortHash(Path.GetFullPath(file).ToLowerInvariant() +
                            "|" + lineIndex + "|" + domain + "|" + path + "|" + name),
                        UpdatedAt = changedAt
                    });
                    importedFromFile++;
                }
                if (importedFromFile > 0)
                    warnings.Add("Automatically imported " + importedFromFile +
                        " cookie record(s) from " + fileName +
                        " into the encrypted LifeLink vault. The plaintext export remains in Downloads.");
            }
            catch (IOException)
            {
                // Retry on the next scan after the export file has finished writing.
            }
            catch (Exception ex)
            {
                warnings.Add("A cookie export could not be imported (" +
                    Path.GetFileName(file) + ": " + ex.Message + ")");
            }
        }
        return results;
    }

    private static List<string[]> ParseCsvRows(string csv)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < csv.Length; index++)
        {
            var character = csv[index];
            if (quoted)
            {
                if (character == '"' && index + 1 < csv.Length && csv[index + 1] == '"')
                {
                    field.Append('"');
                    index++;
                }
                else if (character == '"') quoted = false;
                else field.Append(character);
            }
            else if (character == '"') quoted = true;
            else if (character == ',')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (character == '\n')
            {
                row.Add(field.ToString());
                rows.Add(row.ToArray());
                row.Clear();
                field.Clear();
            }
            else if (character != '\r') field.Append(character);
        }
        if (quoted) throw new FormatException("The CSV contains an unfinished quoted field.");
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row.ToArray());
        }
        return rows;
    }

    private static string NormaliseCsvHeader(string value) =>
        new string((value ?? "").Trim().TrimStart('\uFEFF').Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static int FindCsvColumn(IReadOnlyList<string> headers, params string[] aliases)
    {
        for (var index = 0; index < headers.Count; index++)
            if (aliases.Contains(headers[index], StringComparer.OrdinalIgnoreCase)) return index;
        return -1;
    }

    private static string CsvValue(IReadOnlyList<string> row, int index) =>
        index >= 0 && index < row.Count ? row[index] ?? "" : "";

    private static IReadOnlyList<BrowserDataItem> ReadHistory(
        string profilePath, bool firefox, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, firefox ? "places.sqlite" : "History");
        var sql = firefox
            ? "SELECT url, COALESCE(title,url), last_visit_date, visit_count FROM moz_places WHERE url LIKE 'http%' ORDER BY last_visit_date DESC LIMIT 4000"
            : "SELECT url, COALESCE(title,url), last_visit_time, visit_count FROM urls WHERE url LIKE 'http%' ORDER BY last_visit_time DESC LIMIT 4000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var result = new List<BrowserDataItem>();
        foreach (var row in rows)
        {
            if (!IsSafeHttpUrl(row.Text1)) continue;
            long stamp = 0;
            try
            {
                stamp = firefox
                    ? DateTimeOffset.FromUnixTimeMilliseconds(row.Number / 1000).ToUnixTimeMilliseconds()
                    : new DateTimeOffset(DateTime.FromFileTimeUtc(checked(row.Number * 10))).ToUnixTimeMilliseconds();
            }
            catch { }
            result.Add(new BrowserDataItem(
                string.IsNullOrWhiteSpace(row.Text2) ? row.Text1 : row.Text2,
                row.Text1,
                "History · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "history", stamp));
        }
        return result;
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumPasswords(
        string profilePath, BrowserRoot root, BrowserProfileCard profile, List<string> warnings)
    {
        var database = Path.Combine(profilePath, "Login Data");
        const string sql = "SELECT origin_url, username_value, date_created, " +
            "CASE WHEN length(encrypted_value)>0 THEN hex(encrypted_value) ELSE hex(password_value) END " +
            "FROM logins WHERE origin_url LIKE 'http%' AND (length(encrypted_value)>0 OR length(password_value)>0) LIMIT 4000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var key = ReadChromiumEncryptionKey(profilePath, root);
        var results = new List<BrowserDataItem>();
        var locked = 0;
        foreach (var row in rows)
        {
            if (!IsSafeHttpUrl(row.Text1)) continue;
            var encrypted = ParseHex(row.Text3);
            var password = DecryptChromiumSecret(encrypted, key);
            if (password is null) { locked++; continue; }
            var stamp = ChromiumTimeToUnix(row.Number);
            results.Add(new BrowserDataItem(
                string.IsNullOrWhiteSpace(row.Text2) ? new Uri(row.Text1).Host : row.Text2,
                row.Text1, "Passwords · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "credential", stamp,
                row.Text2, password));
        }
        if (locked > 0)
            warnings.Add(profile.Browser + " · " + profile.Profile + ": " + locked +
                " password(s) are protected by App-Bound Encryption or an unsupported key format; export them from the browser to import.");
        return results;
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumCookies(
        string profilePath, BrowserRoot root, BrowserProfileCard profile, List<string> warnings)
    {
        var database = Path.Combine(profilePath, "Network", "Cookies");
        if (!File.Exists(database)) database = Path.Combine(profilePath, "Cookies");
        const string sql = "SELECT host_key, name, expires_utc, " +
            "CASE WHEN length(encrypted_value)>0 THEN 'enc:'||hex(encrypted_value) ELSE 'plain:'||value END, " +
            "path, is_secure, is_httponly, is_persistent, samesite " +
            "FROM cookies WHERE length(encrypted_value)>0 OR value<>'' LIMIT 5000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var key = ReadChromiumEncryptionKey(profilePath, root);
        var results = new List<BrowserDataItem>();
        var locked = 0;
        var appBoundLocked = 0;
        foreach (var row in rows)
        {
            var host = row.Text1.TrimStart('.');
            if (host.Length == 0 || host.Contains('/') || host.Contains(' ')) continue;
            var url = "https://" + host + "/";
            var value = row.Text3.StartsWith("plain:", StringComparison.Ordinal)
                ? row.Text3[6..]
                : row.Text3.StartsWith("enc:", StringComparison.Ordinal)
                    ? DecryptChromiumSecret(ParseHex(row.Text3[4..]), key)
                    : null;
            if (value is null) { locked++; if (row.Text3.StartsWith("enc:", StringComparison.Ordinal)) { var encrypted = ParseHex(row.Text3[4..]); if (encrypted.Length >= 3 && Encoding.ASCII.GetString(encrypted, 0, 3) == "v20") appBoundLocked++; } continue; }
            results.Add(new BrowserDataItem(
                row.Text2, url, "Cookies · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "cookie", ChromiumTimeToUnix(row.Number),
                "", "", host, row.Text2, value,
                "", "", "", "", "", "", "", "",
                row.Text5.Length == 0 ? "/" : row.Text5,
                row.Text6 == "1", row.Text7 == "1", !row.Text1.StartsWith(".", StringComparison.Ordinal),
                row.Text8 != "1", row.Text9 switch { "1" => "no_restriction", "2" => "lax", "3" => "strict", _ => "unspecified" },
                row.Number > 0 ? ChromiumTimeToUnix(row.Number) / 1000 : 0));
        }
        if (locked > 0)
            warnings.Add(profile.Browser + " · " + profile.Profile + ": " + locked +
                " cookie value(s) could not be decrypted; " + appBoundLocked +
                " use Chromium App-Bound Encryption (v20). This build imports Chromium v10/v11 AES-GCM values when the profile's DPAPI-wrapped key is available, plus legacy DPAPI-protected values. It intentionally skips v20 values because they require the originating browser's authorised protection context; use a trusted, user-initiated exporter that produces a Netscape cookie file if you need to import them.");
        return results;
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumAutofill(
        string profilePath, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, "Web Data");
        const string sql =
            "SELECT name, value, date_created, date_last_used FROM autofill WHERE value<>'' " +
            "UNION ALL SELECT 'NAME_FIRST',first_name,0,0 FROM autofill_profile_names WHERE first_name<>'' " +
            "UNION ALL SELECT 'NAME_MIDDLE',middle_name,0,0 FROM autofill_profile_names WHERE middle_name<>'' " +
            "UNION ALL SELECT 'NAME_LAST',last_name,0,0 FROM autofill_profile_names WHERE last_name<>'' " +
            "UNION ALL SELECT 'EMAIL_ADDRESS',email,0,0 FROM autofill_profile_emails WHERE email<>'' " +
            "UNION ALL SELECT 'COMPANY_NAME',company_name,0,0 FROM autofill_profiles WHERE company_name<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_LINE1',street_address,0,0 FROM autofill_profiles WHERE street_address<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_CITY',city,0,0 FROM autofill_profiles WHERE city<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_STATE',state,0,0 FROM autofill_profiles WHERE state<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_ZIP',zipcode,0,0 FROM autofill_profiles WHERE zipcode<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_COUNTRY',country_code,0,0 FROM autofill_profiles WHERE country_code<>'' " +
            "UNION ALL SELECT 'PHONE_HOME_WHOLE_NUMBER',number,0,0 FROM autofill_profile_phones WHERE number<>'' LIMIT 4000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var results = new List<BrowserDataItem>();
        foreach (var row in rows)
        {
            var value = row.Text2;
            if (string.IsNullOrWhiteSpace(value) || value.Length > 8000) continue;
            var field = MapChromiumAutofillField(row.Text1);
            if (field.Length == 0) continue;
            results.Add(new BrowserDataItem(
                row.Text1, "https://autofill.invalid/", "Autofill · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "autofill", ChromiumTimeToUnix(row.Number),
                "", "", "", row.Text1, value, field,
                "autofill-" + ShortHash(profile.Browser + "|" + profile.Profile),
                profile.Browser + " · " + profile.Profile));
        }
        return results;
    }

    private static string MapChromiumAutofillField(string name)
    {
        var key = name.Trim().ToUpperInvariant();
        if (key.Contains("EMAIL")) return "email";
        if (key.Contains("PHONE") || key.Contains("TEL")) return "tel";
        if (key.Contains("FIRST")) return "given-name";
        if (key.Contains("MIDDLE")) return "additional-name";
        if (key.Contains("LAST")) return "family-name";
        if (key.Contains("FULL") && key.Contains("NAME")) return "name";
        if (key.Contains("COMPANY") || key.Contains("ORGANIZATION")) return "organization";
        if (key.Contains("LINE1") || key.Contains("ADDRESS_HOME_STREET")) return "address-line1";
        if (key.Contains("LINE2") || key.Contains("APARTMENT")) return "address-line2";
        if (key.Contains("CITY")) return "address-level2";
        if (key.Contains("STATE")) return "address-level1";
        if (key.Contains("ZIP") || key.Contains("POSTAL")) return "postal-code";
        if (key.Contains("COUNTRY")) return "country-name";
        if (key.Contains("NAME")) return "name";
        return "";
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumPayments(
        string profilePath, BrowserRoot root, BrowserProfileCard profile, List<string> warnings)
    {
        var database = Path.Combine(profilePath, "Web Data");
        const string sql = "SELECT name_on_card, COALESCE(origin,''), expiration_month, " +
            "CAST(expiration_year AS TEXT), hex(card_number_encrypted) FROM credit_cards LIMIT 1000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var key = ReadChromiumEncryptionKey(profilePath, root);
        var results = new List<BrowserDataItem>();
        var locked = 0;
        foreach (var row in rows)
        {
            var cardNumber = DecryptChromiumSecret(ParseHex(row.Text4), key) ?? "";
            if (cardNumber.Length > 0 && !cardNumber.All(char.IsDigit)) cardNumber = "";
            if (row.Text4.Length > 0 && cardNumber.Length == 0) locked++;
            results.Add(new BrowserDataItem(
                string.IsNullOrWhiteSpace(row.Text1) ? "Saved payment card" : row.Text1,
                "https://payments.invalid/", "Payments · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "payment", 0,
                "", "", "", "expiry", "",
                "", "", "", row.Text1,
                cardNumber.Length >= 4 ? cardNumber[^4..] : "",
                row.Number.ToString(), row.Text3, cardNumber));
        }
        // Also retain server-synced masked cards. Chromium intentionally stores
        // these without a full PAN, so only the masked metadata is imported.
        const string maskedSql = "SELECT name_on_card, COALESCE(network,''), exp_month, " +
            "CAST(exp_year AS TEXT), COALESCE(last_four,'') FROM masked_credit_cards LIMIT 1000";
        var maskedRows = QuerySqlite(database, maskedSql, out _);
        foreach (var row in maskedRows)
            results.Add(new BrowserDataItem(
                string.IsNullOrWhiteSpace(row.Text1) ? "Masked payment card" : row.Text1,
                "https://payments.invalid/", "Payments · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "payment", 0,
                "", "", "", "expiry", "",
                "", "", "", row.Text1, row.Text5,
                row.Number.ToString(), row.Text3, ""));
        if (locked > 0)
            warnings.Add(profile.Browser + " · " + profile.Profile + ": " + locked +
                " saved card number(s) could not be decrypted by the current Windows/browser protection context; cardholder and expiry metadata were still imported.");
        return results;
    }

    private static byte[]? ReadChromiumEncryptionKey(string profilePath, BrowserRoot root)
    {
        var candidates = new[]
        {
            Path.Combine(profilePath, "Local State"),
            Path.Combine(Directory.GetParent(profilePath)?.FullName ?? "", "Local State"),
            Path.Combine(root.Path, "Local State"),
            Path.Combine(Directory.GetParent(root.Path)?.FullName ?? "", "Local State")
        };
        foreach (var file in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!File.Exists(file)) continue;
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                var encoded = document.RootElement.GetProperty("os_crypt").GetProperty("encrypted_key").GetString();
                if (string.IsNullOrWhiteSpace(encoded)) continue;
                var wrapped = Convert.FromBase64String(encoded);
                if (wrapped.Length <= 5 || Encoding.ASCII.GetString(wrapped, 0, 5) != "DPAPI") continue;
                return DpapiUnprotect(wrapped[5..]);
            }
            catch { }
        }
        return null;
    }

    private static string? DecryptChromiumSecret(byte[] encrypted, byte[]? key)
    {
        try
        {
            if (encrypted.Length == 0) return "";
            var prefix = encrypted.Length >= 3 ? Encoding.ASCII.GetString(encrypted, 0, 3) : "";
            if (prefix is "v10" or "v11")
            {
                if (key is null || encrypted.Length < 31) return null;
                var nonce = encrypted.AsSpan(3, 12).ToArray();
                var cipher = encrypted.AsSpan(15, encrypted.Length - 31).ToArray();
                var tag = encrypted.AsSpan(encrypted.Length - 16, 16).ToArray();
                var plain = new byte[cipher.Length];
                using var aes = new AesGcm(key, 16);
                aes.Decrypt(nonce, cipher, tag, plain);
                return Encoding.UTF8.GetString(plain);
            }
            if (prefix == "v20") return null; // Chromium App-Bound Encryption.
            return Encoding.UTF8.GetString(DpapiUnprotect(encrypted));
        }
        catch { return null; }
    }

    private static byte[] ParseHex(string value)
    {
        try { return string.IsNullOrWhiteSpace(value) ? [] : Convert.FromHexString(value); }
        catch { return []; }
    }

    private static long ChromiumTimeToUnix(long value)
    {
        try
        {
            if (value <= 0) return 0;
            return new DateTimeOffset(DateTime.FromFileTimeUtc(checked(value * 10))).ToUnixTimeMilliseconds();
        }
        catch { return 0; }
    }

    private static byte[] DpapiUnprotect(byte[] input)
    {
        var source = new DataBlob { Size = input.Length, Data = Marshal.AllocHGlobal(input.Length) };
        Marshal.Copy(input, 0, source.Data, input.Length);
        DataBlob output = default;
        try
        {
            if (!CryptUnprotectData(ref source, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref output))
                throw new CryptographicException(Marshal.GetLastWin32Error());
            var bytes = new byte[output.Size];
            Marshal.Copy(output.Data, bytes, 0, output.Size);
            return bytes;
        }
        finally
        {
            if (source.Data != IntPtr.Zero) Marshal.FreeHGlobal(source.Data);
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob input, IntPtr description, IntPtr optionalEntropy, IntPtr reserved,
        IntPtr prompt, int flags, ref DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private sealed record SqlRow(string Text1, string Text2, long Number, string Text3,
        string Text4 = "", string Text5 = "", string Text6 = "", string Text7 = "",
        string Text8 = "", string Text9 = "");

    private static IReadOnlyList<SqlRow> QuerySqlite(string path, string sql, out bool opened)
    {
        opened = false;
        var rows = new List<SqlRow>();
        if (!OperatingSystem.IsWindows() || !File.Exists(path)) return rows;
        IntPtr database = IntPtr.Zero, statement = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(path, out database, 0x00000001, IntPtr.Zero) != 0 || database == IntPtr.Zero)
                return rows;
            opened = true;
            if (sqlite3_prepare_v2(database, sql, -1, out statement, IntPtr.Zero) != 0 || statement == IntPtr.Zero)
                return rows;
            while (rows.Count < 4000 && sqlite3_step(statement) == 100)
            {
                rows.Add(new SqlRow(
                    ColumnText(statement, 0),
                    ColumnText(statement, 1),
                    sqlite3_column_int64(statement, 2),
                    ColumnText(statement, 3),
                    ColumnText(statement, 4),
                    ColumnText(statement, 5),
                    ColumnText(statement, 6),
                    ColumnText(statement, 7),
                    ColumnText(statement, 8),
                    ColumnText(statement, 9)));
            }
        }
        catch (DllNotFoundException) { opened = false; }
        catch (EntryPointNotFoundException) { opened = false; }
        catch { }
        finally
        {
            if (statement != IntPtr.Zero) try { sqlite3_finalize(statement); } catch { }
            if (database != IntPtr.Zero) try { sqlite3_close(database); } catch { }
        }
        return rows;
    }

    private static string ColumnText(IntPtr statement, int column)
    {
        var pointer = sqlite3_column_text(statement, column);
        return pointer == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(pointer) ?? "";
    }

    private static string GetString(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object) return "";
        foreach (var item in element.EnumerateObject())
            if (item.Name.Equals(property, IgnoreCase))
                return item.Value.ValueKind == JsonValueKind.String ? item.Value.GetString() ?? "" : item.Value.ToString();
        return "";
    }

    private static bool IsSafeHttpUrl(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 4096 &&
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
        string.IsNullOrEmpty(uri.UserInfo) &&
        !string.IsNullOrWhiteSpace(uri.Host);

    private static string ShortHash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant()[..24];

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_open_v2")]
    private static extern int sqlite3_open_v2(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string filename, out IntPtr database,
        int flags, IntPtr vfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_prepare_v2")]
    private static extern int sqlite3_prepare_v2(
        IntPtr database, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql,
        int byteCount, out IntPtr statement, IntPtr tail);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_step")]
    private static extern int sqlite3_step(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_column_text")]
    private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_column_int64")]
    private static extern long sqlite3_column_int64(IntPtr statement, int column);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_finalize")]
    private static extern int sqlite3_finalize(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_close")]
    private static extern int sqlite3_close(IntPtr database);
}
) { 'Microsoft Edge' } else { 'Google Chrome' }
                  $appUrlMatch = [regex]::Match($arguments, '(?i)(?:^|\s)--app-url=(?:"([^"]+)"|(\S+))')
                  $appUrl = if ($appUrlMatch.Groups[1].Success) { $appUrlMatch.Groups[1].Value } else { $appUrlMatch.Groups[2].Value }
                  [pscustomobject]@{ Name = $file.BaseName; Path = $file.FullName; Browser = $browser; AppId = $appIdMatch.Groups[1].Value; StartUrl = $appUrl }
                }
              } catch { }
            }
            @($items) | ConvertTo-Json -Compress
            """;

        try
        {
            var powershell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                @"WindowsPowerShell\v1.0\powershell.exe");
            if (!File.Exists(powershell)) powershell = "powershell.exe";
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = powershell,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    ArgumentList = { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script }
                }
            };

            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(10000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return [];
            }

            var output = outputTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output)) return [];
            using var document = JsonDocument.Parse(output);
            var entries = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().ToArray()
                : document.RootElement.ValueKind == JsonValueKind.Object
                    ? [document.RootElement]
                    : [];

            return entries
                .Select(entry => new InstalledPwaShortcut(
                    GetString(entry, "Name").Trim(),
                    GetString(entry, "Path"),
                    GetString(entry, "Browser")))
                .Where(item => !string.IsNullOrWhiteSpace(item.Name) &&
                    !string.IsNullOrWhiteSpace(item.Path) && File.Exists(item.Path) &&
                    IsUserFacingApp(item.Name))
                .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .Take(300)
                .ToArray();
        }
        catch
        {
            // PWA shortcut inspection is optional and must not block Windows app discovery.
            return [];
        }
    }

    private static bool IsUserFacingApp(string rawName)
    {
        var name = rawName.Trim();
        if (name.Length < 2 || name.StartsWith(".", StringComparison.Ordinal)) return false;

        var normalised = NormaliseAppName(name);
        if (normalised.Length == 0) return false;

        // Exclude Windows management surfaces, installers, maintenance entries,
        // runtimes, drivers and developer components from the everyday Apps shelf.
        string[] exactExclusions =
        [
            "settings", "control panel", "windows tools", "windows administrative tools",
            "windows security", "get help", "tips", "feedback hub", "quick assist",
            "task manager", "registry editor", "event viewer", "services",
            "computer management", "device manager", "disk cleanup", "defragment and optimize drives",
            "resource monitor", "performance monitor", "system configuration",
            "windows powershell", "powershell ise", "command prompt", "terminal (administrator)",
            "remote desktop connection", "odbc data sources", "print management",
            "windows memory diagnostic", "character map", "steps recorder"
        ];
        if (exactExclusions.Any(item => item.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return false;

        string[] excludedPhrases =
        [
            "visual c++", "redistributable", "runtime", "driver package", "device driver",
            "firmware", "language pack", "sdk", "software development kit",
            "update for", "security update", "hotfix", "setup", "installer",
            "uninstall", "repair tool", "crash handler", "webview2 runtime",
            "edge update", "chrome update", "windows app runtime"
        ];
        if (excludedPhrases.Any(item => name.Contains(item, StringComparison.OrdinalIgnoreCase)))
            return false;

        // These are useful apps despite being supplied by Microsoft/Windows.
        // The filter is intentionally not a blanket "hide Microsoft" rule.
        return true;
    }

    private static string NormaliseAppName(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static IReadOnlyList<StartMenuApp> ReadWindowsStartApps()
    {
        var result = new List<StartMenuApp>();
        try
        {
            var powershell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                @"WindowsPowerShell\v1.0\powershell.exe");
            if (!File.Exists(powershell)) powershell = "powershell.exe";
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = powershell,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    ArgumentList =
                    {
                        "-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
                        "Get-StartApps | Select-Object Name, AppID | ConvertTo-Json -Compress"
                    }
                }
            };
            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(7000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return result;
            }
            var output = outputTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output)) return result;

            using var document = JsonDocument.Parse(output);
            var entries = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().ToArray()
                : [document.RootElement];

            foreach (var entry in entries)
            {
                var name = GetString(entry, "Name");
                var appId = GetString(entry, "AppID");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(appId) ||
                    appId.Length > 240 || appId.Contains('/') || appId.Contains('\\') ||
                    !IsUserFacingApp(name)) continue;
                var id = "startapp:" + ShortHash(appId);
                if (result.Any(item => item.Id == id)) continue;
                result.Add(new StartMenuApp(name.Trim()[..Math.Min(100, name.Trim().Length)], appId, id));
                if (result.Count >= 200) break;
            }
        }
        catch
        {
            // Device discovery is optional and must never prevent LifeLink startup.
        }
        return result;
    }

    private static IReadOnlyList<RegisteredApp> ReadRegisteredApplications()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var result = new List<RegisteredApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var locations = new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Default)
        };

        foreach (var (hive, view) in locations)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;

                foreach (var keyName in uninstall.GetSubKeyNames().Take(2500))
                {
                    if (result.Count >= 500) break;
                    try
                    {
                        using var entry = uninstall.OpenSubKey(keyName);
                        if (entry is null || Convert.ToInt32(entry.GetValue("SystemComponent", 0)) == 1) continue;
                        var name = Convert.ToString(entry.GetValue("DisplayName"))?.Trim() ?? "";
                        if (string.IsNullOrWhiteSpace(name) || name.Length > 140 ||
                            !IsUserFacingApp(name)) continue;
                        var rawIcon = Convert.ToString(entry.GetValue("DisplayIcon")) ?? "";
                        var executable = ExtractExecutablePath(rawIcon);
                        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable)) continue;
                        var fileName = Path.GetFileName(executable);
                        if (fileName.Equals("msiexec.exe", IgnoreCase) ||
                            fileName.StartsWith("unins", IgnoreCase) ||
                            fileName.Contains("uninstall", IgnoreCase) ||
                            fileName.Equals("setup.exe", IgnoreCase)) continue;
                        if (seen.Contains(executable)) continue;
                        seen.Add(executable);
                        result.Add(new RegisteredApp(name, executable,
                            "registryapp:" + ShortHash(name + "|" + executable)));
                    }
                    catch { /* A single damaged registry entry must not stop discovery. */ }
                }
            }
            catch { /* Registry access is optional and can be restricted by policy. */ }
        }

        return result.OrderBy(app => app.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string ExtractExecutablePath(string rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue)) return "";
        var expanded = Environment.ExpandEnvironmentVariables(rawValue.Trim());
        var extension = expanded.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (extension < 0) return "";
        var candidate = expanded[..(extension + 4)].Trim().Trim('"');
        try
        {
            if (!Path.IsPathFullyQualified(candidate)) return "";
            return Path.GetFullPath(candidate);
        }
        catch { return ""; }
    }

    public static IReadOnlyList<BrowserProfileCard> DiscoverBrowserProfiles()
    {
        var result = new List<BrowserProfileCard>();
        foreach (var root in BrowserRoots())
        {
            if (!root.Firefox && !Directory.Exists(root.Path)) continue;
            try
            {
                foreach (var profilePath in ProfileDirectories(root))
                {
                    var profileName = root.Firefox
                        ? ReadFirefoxProfileName(root, profilePath)
                        : (new DirectoryInfo(profilePath).Name.Equals("User Data", IgnoreCase)
                            ? "Default"
                            : new DirectoryInfo(profilePath).Name);
                    var identity = ReadProfileIdentity(root, profilePath);
                    var bookmarksPath = Path.Combine(profilePath, root.Firefox ? "places.sqlite" : "Bookmarks");
                    var historyPath = Path.Combine(profilePath, root.Firefox ? "places.sqlite" : "History");
                    var bookmarkCount = root.Firefox ? -1 : CountChromiumBookmarks(bookmarksPath);
                    result.Add(new BrowserProfileCard(
                        "browser:" + ShortHash(root.Name + "|" + profilePath),
                        root.Name, profileName,
                        identity.Name, identity.Email,
                        bookmarkCount, File.Exists(historyPath),
                        false));
                }
            }
            catch
            {
                // A damaged or locked browser profile is simply skipped.
            }
        }
        return result.OrderBy(item => item.Browser).ThenBy(item => item.Profile).ToArray();
    }

    public static BrowserDataImportResult ImportBrowserData(
        IEnumerable<string> profileIds, bool includeProtectedData)
    {
        var requested = new HashSet<string>(
            (profileIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.Ordinal);
        var items = new List<BrowserDataItem>();
        var warnings = new List<string>();
        var profiles = 0;

        var detectedProfiles = DiscoverBrowserProfiles();
        foreach (var profile in detectedProfiles)
        {
            if (!requested.Contains(profile.Id)) continue;
            profiles++;
            var root = BrowserRoots().FirstOrDefault(item => item.Name == profile.Browser);
            if (root is null) continue;
            var profilePath = ResolveProfilePath(root, profile);
            if (string.IsNullOrWhiteSpace(profilePath)) continue;

            var bookmarkFolder = "Bookmarks · " + profile.Browser + " · " + profile.Profile;
            try
            {
                if (root.Firefox)
                    items.AddRange(ReadFirefoxBookmarks(profilePath, bookmarkFolder, profile));
                else
                    items.AddRange(ReadChromiumBookmarks(profilePath, bookmarkFolder, profile));
            }
            catch (Exception ex)
            {
                warnings.Add(profile.Browser + " · " + profile.Profile + ": bookmarks could not be read (" + ex.Message + ")");
            }

            if (!root.Firefox)
            {
                try
                {
                    items.AddRange(ReadChromiumDownloads(profilePath, profile));
                }
                catch (Exception ex)
                {
                    warnings.Add(profile.Browser + " · " + profile.Profile + ": downloads could not be read (" + ex.Message + ")");
                }
            }

            if (includeProtectedData)
            {
                // Read protected categories only while the encrypted LifeLink Vault
                // has explicitly requested them under an active import lease.
                if (!root.Firefox)
                {
                    try { items.AddRange(ReadChromiumPasswords(profilePath, root, profile, warnings)); }
                    catch (Exception ex) { warnings.Add(profile.Browser + " · " + profile.Profile + ": saved passwords could not be read (" + ex.Message + ")"); }
                    try { items.AddRange(ReadChromiumCookies(profilePath, root, profile, warnings)); }
                    catch (Exception ex) { warnings.Add(profile.Browser + " · " + profile.Profile + ": cookies could not be read (" + ex.Message + ")"); }
                    try { items.AddRange(ReadChromiumAutofill(profilePath, profile)); }
                    catch (Exception ex) { warnings.Add(profile.Browser + " · " + profile.Profile + ": autofill data could not be read (" + ex.Message + ")"); }
                    try { items.AddRange(ReadChromiumPayments(profilePath, root, profile, warnings)); }
                    catch (Exception ex) { warnings.Add(profile.Browser + " · " + profile.Profile + ": payment metadata could not be read (" + ex.Message + ")"); }
                }
                else
                {
                    // Firefox-family login and cookie values use NSS profile encryption.
                    // Do not silently claim they were imported: the user can import the
                    // browser's authorised CSV/cookie export through the vault UI.
                    if (File.Exists(Path.Combine(profilePath, "logins.json")))
                        warnings.Add(profile.Browser + " · " + profile.Profile + ": Firefox saved logins require an authorised password CSV export (NSS-encrypted logins are not decrypted by LifeLink).");
                    if (File.Exists(Path.Combine(profilePath, "cookies.sqlite")))
                        warnings.Add(profile.Browser + " · " + profile.Profile + ": Firefox cookies require an authorised cookie export; protected NSS cookie values are not decrypted by LifeLink.");
                    if (File.Exists(Path.Combine(profilePath, "formhistory.sqlite")))
                        warnings.Add(profile.Browser + " · " + profile.Profile + ": Firefox form history detected; export/import support is not yet available for this profile.");
                }

                try
                {
                    var history = ReadHistory(profilePath, root.Firefox, profile);
                    items.AddRange(history);
                    if (history.Count == 0 && profile.HasHistory)
                        warnings.Add(profile.Browser + " · " + profile.Profile + ": history was unavailable or contained no readable HTTP/HTTPS visits.");
                }
                catch (Exception ex)
                {
                    warnings.Add(profile.Browser + " · " + profile.Profile + ": history could not be read (" + ex.Message + ")");
                }
            }

            if (items.Count > 12000) break;
        }

        // Password-manager CSVs and Netscape cookie exports are written by the
        // browser only after the user explicitly exports them. Once present in
        // Downloads, LifeLink imports them automatically into the unlocked vault.
        if (includeProtectedData)
        {
            items.AddRange(ReadPasswordCsvExports(warnings, detectedProfiles));
            items.AddRange(ReadNetscapeCookieExports(warnings));
        }

        var unique = items
            .Where(item => IsSafeHttpUrl(item.Url))
            .GroupBy(item => item.Kind + "|" + item.Url + "|" + item.Folder + "|" + item.Title + "|" + item.Name + "|" + item.Username + "|" + item.Value + "|" + item.Password + "|" + item.ProfileId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.LastVisitedAt).First())
            .Take(12000)
            .ToArray();

        if (includeProtectedData && !OperatingSystem.IsWindows())
            warnings.Add("Browser history import is available only in LifeLink Desktop on Windows.");
        return new BrowserDataImportResult(unique, profiles, warnings.Distinct().Take(40).ToArray());
    }

    public static BrowserDataImportResult ImportDownloadedExports()
    {
        if (!OperatingSystem.IsWindows())
            return new BrowserDataImportResult([], 0, ["Downloaded browser export import is available only in LifeLink Desktop on Windows."]);
        var warnings = new List<string>();
        var items = new List<BrowserDataItem>();
        var detectedProfiles = DiscoverBrowserProfiles();
        items.AddRange(ReadPasswordCsvExports(warnings, detectedProfiles));
        items.AddRange(ReadNetscapeCookieExports(warnings));
        var unique = items.Where(item => IsSafeHttpUrl(item.Url))
            .GroupBy(item => item.Kind + "|" + item.Url + "|" + item.Folder + "|" + item.Title + "|" +
                             item.Name + "|" + item.Username + "|" + item.Value + "|" + item.Password + "|" + item.ProfileId,
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.UpdatedAt).First())
            .Take(12000).ToArray();
        return new BrowserDataImportResult(unique, 0, warnings.Distinct().Take(40).ToArray());
    }

    private static IEnumerable<BrowserRoot> BrowserRoots()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return
        [
            new("Microsoft Edge", Path.Combine(local, "Microsoft", "Edge", "User Data")),
            new("Google Chrome", Path.Combine(local, "Google", "Chrome", "User Data")),
            new("Brave", Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data")),
            new("Vivaldi", Path.Combine(local, "Vivaldi", "User Data")),
            new("Chromium", Path.Combine(local, "Chromium", "User Data")),
            new("Yandex Browser", Path.Combine(local, "Yandex", "YandexBrowser", "User Data")),
            new("Opera", Path.Combine(roaming, "Opera Software", "Opera Stable")),
            new("Opera GX", Path.Combine(roaming, "Opera Software", "Opera GX Stable")),
            new("Mozilla Firefox", Path.Combine(roaming, "Mozilla", "Firefox", "Profiles"), true),
            new("LibreWolf", Path.Combine(roaming, "librewolf", "Profiles"), true),
            new("Waterfox", Path.Combine(roaming, "Waterfox", "Profiles"), true),
            new("Floorp", Path.Combine(roaming, "Floorp", "Profiles"), true)
        ];
    }

    private static IEnumerable<string> ProfileDirectories(BrowserRoot root)
    {
        if (root.Firefox)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var iniDirectory = Directory.GetParent(root.Path)?.FullName;
            var profileIni = string.IsNullOrWhiteSpace(iniDirectory)
                ? ""
                : Path.Combine(iniDirectory, "profiles.ini");

            // Firefox-family browsers can keep profiles outside the default Profiles
            // directory. Read profiles.ini first, then include conventional folders.
            if (File.Exists(profileIni))
            {
                string? profilePath = null;
                var isRelative = true;
                // Declare the iterator buffer before the local function captures it.
                var yieldBuffer = new List<string>();
                void AddCurrent()
                {
                    if (string.IsNullOrWhiteSpace(profilePath)) return;
                    var resolved = isRelative && !string.IsNullOrWhiteSpace(iniDirectory)
                        ? Path.GetFullPath(Path.Combine(iniDirectory, profilePath))
                        : Path.GetFullPath(profilePath);
                    if (File.Exists(Path.Combine(resolved, "places.sqlite")) && seen.Add(resolved))
                        yieldBuffer.Add(resolved);
                }
                foreach (var rawLine in File.ReadLines(profileIni))
                {
                    var line = rawLine.Trim();
                    if (line.StartsWith("[Profile", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("[Install", StringComparison.OrdinalIgnoreCase))
                    {
                        AddCurrent();
                        profilePath = null;
                        isRelative = true;
                        continue;
                    }
                    var separator = line.IndexOf('=');
                    if (separator <= 0) continue;
                    var key = line[..separator].Trim();
                    var value = line[(separator + 1)..].Trim();
                    if (key.Equals("Path", StringComparison.OrdinalIgnoreCase)) profilePath = value;
                    else if (key.Equals("IsRelative", StringComparison.OrdinalIgnoreCase))
                        isRelative = value != "0";
                }
                AddCurrent();
                foreach (var resolved in yieldBuffer) yield return resolved;
            }

            if (!Directory.Exists(root.Path)) yield break;
            foreach (var directory in Directory.EnumerateDirectories(root.Path))
                if (File.Exists(Path.Combine(directory, "places.sqlite")) && seen.Add(directory))
                    yield return directory;
            yield break;
        }

        if (File.Exists(Path.Combine(root.Path, "Bookmarks")))
        {
            yield return root.Path;
            yield break;
        }
        if (!Directory.Exists(root.Path)) yield break;

        foreach (var directory in Directory.EnumerateDirectories(root.Path))
        {
            var name = new DirectoryInfo(directory).Name;
            if (name.Equals("Default", IgnoreCase) ||
                name.StartsWith("Profile ", IgnoreCase) ||
                name.Equals("Guest Profile", IgnoreCase))
            {
                if (File.Exists(Path.Combine(directory, "Bookmarks")) ||
                    File.Exists(Path.Combine(directory, "History")))
                    yield return directory;
            }
        }
    }

    private static string ResolveProfilePath(BrowserRoot root, BrowserProfileCard card)
    {
        foreach (var path in ProfileDirectories(root))
        {
            var id = "browser:" + ShortHash(root.Name + "|" + path);
            if (string.Equals(id, card.Id, StringComparison.Ordinal)) return path;
        }
        return "";
    }

    private static string ReadFirefoxProfileName(BrowserRoot root, string profilePath)
    {
        var fallback = new DirectoryInfo(profilePath).Name;
        try
        {
            var iniDirectory = Directory.GetParent(root.Path)?.FullName;
            if (string.IsNullOrWhiteSpace(iniDirectory)) return fallback;
            var profileIni = Path.Combine(iniDirectory, "profiles.ini");
            if (!File.Exists(profileIni)) return fallback;

            string? currentPath = null;
            string? currentName = null;
            var isRelative = true;
            string? MatchCurrent()
            {
                if (string.IsNullOrWhiteSpace(currentPath)) return null;
                var resolved = isRelative
                    ? Path.GetFullPath(Path.Combine(iniDirectory, currentPath))
                    : Path.GetFullPath(currentPath);
                return resolved.Equals(Path.GetFullPath(profilePath), StringComparison.OrdinalIgnoreCase)
                    ? currentName
                    : null;
            }

            foreach (var rawLine in File.ReadLines(profileIni))
            {
                var line = rawLine.Trim();
                if (line.StartsWith("[Profile", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("[Install", StringComparison.OrdinalIgnoreCase))
                {
                    var matched = MatchCurrent();
                    if (!string.IsNullOrWhiteSpace(matched)) return matched;
                    currentPath = null;
                    currentName = null;
                    isRelative = true;
                    continue;
                }

                var separator = line.IndexOf('=');
                if (separator <= 0) continue;
                var key = line[..separator].Trim();
                var value = line[(separator + 1)..].Trim();
                if (key.Equals("Path", StringComparison.OrdinalIgnoreCase)) currentPath = value;
                else if (key.Equals("Name", StringComparison.OrdinalIgnoreCase)) currentName = value;
                else if (key.Equals("IsRelative", StringComparison.OrdinalIgnoreCase)) isRelative = value != "0";
            }

            return MatchCurrent() is { Length: > 0 } name ? name : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static (string Name, string Email) ReadProfileIdentity(BrowserRoot root, string profilePath)
    {
        try
        {
            if (root.Firefox) return (ReadFirefoxProfileName(root, profilePath), "");
            var localState = Path.Combine(root.Path, "Local State");
            if (!File.Exists(localState)) return (new DirectoryInfo(profilePath).Name, "");
            using var document = JsonDocument.Parse(File.ReadAllText(localState));
            if (!document.RootElement.TryGetProperty("profile", out var profile) ||
                !profile.TryGetProperty("info_cache", out var cache)) return (new DirectoryInfo(profilePath).Name, "");
            var key = new DirectoryInfo(profilePath).Name;
            if (!cache.TryGetProperty(key, out var info)) return (key, "");
            var name = GetString(info, "name");
            var accountName = GetString(info, "gaia_name");
            var email = GetString(info, "user_name");
            return (!string.IsNullOrWhiteSpace(accountName) ? accountName : name, email);
        }
        catch { return (new DirectoryInfo(profilePath).Name, ""); }
    }

    private static int CountChromiumBookmarks(string file)
    {
        if (!File.Exists(file)) return 0;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var count = 0;
            void Walk(JsonElement node)
            {
                if (count >= 20000 || node.ValueKind != JsonValueKind.Object) return;
                if (GetString(node, "type") == "url") { count++; return; }
                if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                    foreach (var child in children.EnumerateArray()) Walk(child);
            }
            foreach (var property in document.RootElement.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.Object) Walk(property.Value);
            return count;
        }
        catch { return 0; }
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumBookmarks(
        string profilePath, string folder, BrowserProfileCard profile)
    {
        var file = Path.Combine(profilePath, "Bookmarks");
        if (!File.Exists(file)) return [];
        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var result = new List<BrowserDataItem>();
        void Walk(JsonElement node, string parent, int depth)
        {
            if (depth > 24 || result.Count >= 4000 || node.ValueKind != JsonValueKind.Object) return;
            var type = GetString(node, "type");
            if (type == "url")
            {
                var url = GetString(node, "url");
                if (IsSafeHttpUrl(url))
                    result.Add(new BrowserDataItem(
                        GetString(node, "name") is { Length: > 0 } name ? name : url,
                        url, parent, profile.Browser, profile.Profile, "bookmark", 0));
                return;
            }
            var label = GetString(node, "name");
            var next = string.IsNullOrWhiteSpace(label) ? parent : parent + " / " + label.Trim().Replace("\\", "/");
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                foreach (var child in children.EnumerateArray()) Walk(child, next, depth + 1);
        }

        if (document.RootElement.TryGetProperty("roots", out var roots) && roots.ValueKind == JsonValueKind.Object)
            foreach (var root in roots.EnumerateObject()) Walk(root.Value, folder, 0);
        return result;
    }

    private static IReadOnlyList<BrowserDataItem> ReadFirefoxBookmarks(
        string profilePath, string folder, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, "places.sqlite");
        const string sql = "SELECT p.url, COALESCE(b.title,p.title), COALESCE(parent.title,'Bookmarks') " +
                           "FROM moz_bookmarks b JOIN moz_places p ON p.id=b.fk " +
                           "LEFT JOIN moz_bookmarks parent ON parent.id=b.parent " +
                           "WHERE b.type=1 AND p.url LIKE 'http%' LIMIT 4000";
        var rows = QuerySqlite(database, sql, out _);
        return rows.Select(row => new BrowserDataItem(
            string.IsNullOrWhiteSpace(row.Text2) ? row.Text1 : row.Text2,
            row.Text1, folder + " / " + row.Text3,
            profile.Browser, profile.Profile, "bookmark", 0)).ToArray();
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumDownloads(
        string profilePath, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, "History");
        const string sql = "SELECT tab_url, target_path, start_time, total_bytes " +
                           "FROM downloads WHERE tab_url LIKE 'http%' AND target_path<>'' " +
                           "ORDER BY start_time DESC LIMIT 4000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var result = new List<BrowserDataItem>();
        foreach (var row in rows)
        {
            if (!IsSafeHttpUrl(row.Text1)) continue;
            long stamp = 0;
            try
            {
                stamp = new DateTimeOffset(
                    DateTime.FromFileTimeUtc(checked(row.Number * 10)))
                    .ToUnixTimeMilliseconds();
            }
            catch { }
            var fileName = Path.GetFileName(row.Text2);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = "Downloaded file";
            result.Add(new BrowserDataItem(
                fileName,
                row.Text1,
                "Downloads · " + profile.Browser + " · " + profile.Profile,
                profile.Browser,
                profile.Profile,
                "download",
                stamp));
        }
        return result;
    }

    private static string PasswordMatchKey(string url, string username)
    {
        if (string.IsNullOrWhiteSpace(username) || !IsSafeHttpUrl(url)) return "";
        try
        {
            var host = new Uri(url).IdnHost.Trim().TrimEnd('.').ToLowerInvariant();
            if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
            return host + "|" + username.Trim().ToLowerInvariant();
        }
        catch { return ""; }
    }

    // Password exports do not carry a reliable browser-profile ID. Match each
    // credential against the non-secret origin/username metadata in each
    // detected profile's Login Data database. No password decryption is used
    // for this mapping, and App-Bound Encryption remains untouched.
    private static Dictionary<string, List<BrowserProfileCard>> ReadPasswordProfileMatches(
        IReadOnlyList<BrowserProfileCard> profiles)
    {
        var matches = new Dictionary<string, List<BrowserProfileCard>>(StringComparer.OrdinalIgnoreCase);
        var roots = BrowserRoots().ToArray();
        foreach (var profile in profiles)
        {
            var root = roots.FirstOrDefault(item => item.Name.Equals(profile.Browser, StringComparison.OrdinalIgnoreCase));
            if (root is null || root.Firefox) continue;
            var profilePath = ResolveProfilePath(root, profile);
            if (string.IsNullOrWhiteSpace(profilePath)) continue;
            var database = Path.Combine(profilePath, "Login Data");
            const string sql = "SELECT origin_url, username_value FROM logins WHERE origin_url LIKE 'http%' AND username_value<>'' LIMIT 4000";
            var rows = QuerySqlite(database, sql, out var opened);
            if (!opened) continue;
            foreach (var row in rows)
            {
                var key = PasswordMatchKey(row.Text1, row.Text2);
                if (key.Length == 0) continue;
                if (!matches.TryGetValue(key, out var owners))
                    matches[key] = owners = [];
                if (!owners.Any(item => item.Id == profile.Id)) owners.Add(profile);
            }
        }
        return matches;
    }

    private static BrowserProfileCard? ResolvePasswordCsvProfile(
        string url, string username, string fileName,
        IReadOnlyList<BrowserProfileCard> profiles,
        IReadOnlyDictionary<string, List<BrowserProfileCard>> credentialMatches)
    {
        if (profiles.Count == 0) return null;
        var key = PasswordMatchKey(url, username);
        if (key.Length > 0 && credentialMatches.TryGetValue(key, out var owners))
        {
            if (owners.Count == 1) return owners[0];
            if (owners.Count > 1)
            {
                var hint = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
                var hinted = owners.Where(profile =>
                    hint.Contains(profile.Browser.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant(), StringComparison.Ordinal) ||
                    hint.Contains(profile.Profile.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant(), StringComparison.Ordinal))
                    .ToArray();
                if (hinted.Length == 1) return hinted[0];
            }
        }

        // A browser may put a profile/browser hint in the export filename.
        var fileHint = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        var fileMatches = profiles.Where(profile =>
        {
            var browserHint = profile.Browser.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
            var profileHint = profile.Profile.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
            return (browserHint.Length >= 4 && fileHint.Replace(" ", "", StringComparison.Ordinal).Contains(browserHint, StringComparison.Ordinal)) ||
                   (profileHint.Length >= 5 && fileHint.Replace(" ", "", StringComparison.Ordinal).Contains(profileHint, StringComparison.Ordinal));
        }).ToArray();
        if (fileMatches.Length == 1) return fileMatches[0];
        if (profiles.Count == 1) return profiles[0];

        // If an export cannot be tied to a unique profile, keep it inside a
        // real browser profile rather than manufacturing a "CSV import" tile.
        return profiles.FirstOrDefault(profile =>
                   profile.Browser.Equals("Microsoft Edge", StringComparison.OrdinalIgnoreCase) &&
                   profile.Profile.Equals("Default", StringComparison.OrdinalIgnoreCase))
               ?? profiles.FirstOrDefault(profile =>
                   profile.Profile.Equals("Default", StringComparison.OrdinalIgnoreCase))
               ?? profiles[0];
    }

    private static IReadOnlyList<BrowserDataItem> ReadPasswordCsvExports(
        List<string> warnings, IReadOnlyList<BrowserProfileCard>? detectedProfiles = null)
    {
        if (!OperatingSystem.IsWindows()) return [];
        var downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!Directory.Exists(downloads)) return [];

        var results = new List<BrowserDataItem>();
        var profiles = detectedProfiles ?? DiscoverBrowserProfiles();
        var credentialMatches = ReadPasswordProfileMatches(profiles);
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(downloads, "*.csv", SearchOption.TopDirectoryOnly)
                .OrderByDescending(path => File.GetLastWriteTimeUtc(path))
                .Take(40)
                .ToArray();
        }
        catch (Exception ex)
        {
            warnings.Add("Password export CSV scan could not read Downloads (" + ex.Message + ")");
            return results;
        }

        foreach (var file in files)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length <= 0 || info.Length > 20 * 1024 * 1024 ||
                    DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromSeconds(3))
                    continue;

                var rows = ParseCsvRows(File.ReadAllText(file));
                if (rows.Count < 2) continue;
                var headers = rows[0].Select(NormaliseCsvHeader).ToArray();
                var urlIndex = FindCsvColumn(headers, "url", "website", "origin", "loginuri", "signonrealm");
                var userIndex = FindCsvColumn(headers, "username", "user", "loginusername", "userid", "login");
                var passwordIndex = FindCsvColumn(headers, "password", "pass");
                var nameIndex = FindCsvColumn(headers, "name", "title", "sitename");
                var notesIndex = FindCsvColumn(headers, "notes", "note", "comment");
                if (urlIndex < 0 || userIndex < 0 || passwordIndex < 0) continue;

                var changedAt = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                var fileName = Path.GetFileName(file);
                var importedFromFile = 0;
                for (var rowIndex = 1; rowIndex < rows.Count && importedFromFile < 10000; rowIndex++)
                {
                    var row = rows[rowIndex];
                    var url = CsvValue(row, urlIndex).Trim();
                    if (!IsSafeHttpUrl(url)) continue;
                    var username = CsvValue(row, userIndex);
                    var password = CsvValue(row, passwordIndex);
                    if (string.IsNullOrEmpty(username) && string.IsNullOrEmpty(password)) continue;
                    var title = nameIndex >= 0 ? CsvValue(row, nameIndex) : "";
                    if (string.IsNullOrWhiteSpace(title)) title = new Uri(url).Host;
                    var notes = notesIndex >= 0 ? CsvValue(row, notesIndex) : "";
                    var owner = ResolvePasswordCsvProfile(url, username, fileName, profiles, credentialMatches);
                    var browser = owner?.Browser ?? "";
                    var profileName = owner?.Profile ?? "";
                    var folder = owner is null
                        ? "Unassigned password exports"
                        : "Passwords · " + browser + " · " + profileName;
                    results.Add(new BrowserDataItem(
                        title, url, folder,
                        browser, profileName, "credential", 0,
                        username, password)
                    {
                        Id = "password-csv-" + ShortHash(Path.GetFullPath(file).ToLowerInvariant() +
                            "|" + rowIndex + "|" + url + "|" + username),
                        ProfileId = owner?.Id ?? "",
                        ProfileName = profileName,
                        UpdatedAt = changedAt,
                        Notes = notes
                    });
                    importedFromFile++;
                }
                if (importedFromFile > 0)
                    warnings.Add("Automatically imported " + importedFromFile +
                        " password record(s) from " + fileName +
                        " into the encrypted LifeLink vault. The plaintext export remains in Downloads.");
            }
            catch (IOException)
            {
                // A browser may still be writing an export; the next background
                // profile scan will pick it up when the file is complete.
            }
            catch (Exception ex)
            {
                warnings.Add("A password export CSV could not be imported (" +
                    Path.GetFileName(file) + ": " + ex.Message + ")");
            }
        }
        return results;
    }

    private static IReadOnlyList<BrowserDataItem> ReadNetscapeCookieExports(List<string> warnings)
    {
        if (!OperatingSystem.IsWindows()) return [];
        var downloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!Directory.Exists(downloads)) return [];

        var results = new List<BrowserDataItem>();
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(downloads, "*.txt", SearchOption.TopDirectoryOnly)
                .Where(path => Path.GetFileName(path).Contains("cookie", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(path => File.GetLastWriteTimeUtc(path))
                .Take(25)
                .ToArray();
        }
        catch { return results; }

        foreach (var file in files)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length <= 0 || info.Length > 12 * 1024 * 1024 ||
                    DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromSeconds(3))
                    continue;
                var lines = File.ReadAllLines(file);
                if (!lines.Any(line => line.Contains("Netscape HTTP Cookie File", StringComparison.OrdinalIgnoreCase) ||
                                       line.StartsWith("#HttpOnly_", StringComparison.Ordinal)))
                    continue;

                var fileName = Path.GetFileName(file);
                var changedAt = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                var importedFromFile = 0;
                for (var lineIndex = 0; lineIndex < lines.Length && importedFromFile < 10000; lineIndex++)
                {
                    var line = lines[lineIndex];
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var httpOnly = line.StartsWith("#HttpOnly_", StringComparison.Ordinal);
                    if (httpOnly) line = line["#HttpOnly_".Length..];
                    else if (line.StartsWith('#')) continue;

                    var columns = line.Split('\t');
                    if (columns.Length < 7) continue;
                    var rawDomain = columns[0].Trim();
                    var domain = rawDomain.TrimStart('.');
                    var path = string.IsNullOrWhiteSpace(columns[2]) ? "/" : columns[2];
                    var secure = columns[3].Equals("TRUE", StringComparison.OrdinalIgnoreCase);
                    var expiry = long.TryParse(columns[4], out var parsedExpiry) ? Math.Max(0, parsedExpiry) : 0;
                    var name = columns[5];
                    var value = string.Join("\t", columns.Skip(6));
                    if (string.IsNullOrWhiteSpace(name) || domain.Length == 0 ||
                        !System.Text.RegularExpressions.Regex.IsMatch(domain, "^[a-z0-9.-]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        continue;

                    var url = (secure ? "https://" : "http://") + domain + "/";
                    results.Add(new BrowserDataItem(
                        name, url, "Imported cookies · " + fileName,
                        "Cookie export", fileName, "cookie", 0,
                        Domain: rawDomain, Name: name, Value: value, CookiePath: path,
                        Secure: secure, HttpOnly: httpOnly, HostOnly: !rawDomain.StartsWith('.'),
                        Session: expiry <= 0, SameSite: "unspecified", ExpirationDate: expiry)
                    {
                        Id = "cookie-export-" + ShortHash(Path.GetFullPath(file).ToLowerInvariant() +
                            "|" + lineIndex + "|" + domain + "|" + path + "|" + name),
                        UpdatedAt = changedAt
                    });
                    importedFromFile++;
                }
                if (importedFromFile > 0)
                    warnings.Add("Automatically imported " + importedFromFile +
                        " cookie record(s) from " + fileName +
                        " into the encrypted LifeLink vault. The plaintext export remains in Downloads.");
            }
            catch (IOException)
            {
                // Retry on the next scan after the export file has finished writing.
            }
            catch (Exception ex)
            {
                warnings.Add("A cookie export could not be imported (" +
                    Path.GetFileName(file) + ": " + ex.Message + ")");
            }
        }
        return results;
    }

    private static List<string[]> ParseCsvRows(string csv)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < csv.Length; index++)
        {
            var character = csv[index];
            if (quoted)
            {
                if (character == '"' && index + 1 < csv.Length && csv[index + 1] == '"')
                {
                    field.Append('"');
                    index++;
                }
                else if (character == '"') quoted = false;
                else field.Append(character);
            }
            else if (character == '"') quoted = true;
            else if (character == ',')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (character == '\n')
            {
                row.Add(field.ToString());
                rows.Add(row.ToArray());
                row.Clear();
                field.Clear();
            }
            else if (character != '\r') field.Append(character);
        }
        if (quoted) throw new FormatException("The CSV contains an unfinished quoted field.");
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row.ToArray());
        }
        return rows;
    }

    private static string NormaliseCsvHeader(string value) =>
        new string((value ?? "").Trim().TrimStart('\uFEFF').Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static int FindCsvColumn(IReadOnlyList<string> headers, params string[] aliases)
    {
        for (var index = 0; index < headers.Count; index++)
            if (aliases.Contains(headers[index], StringComparer.OrdinalIgnoreCase)) return index;
        return -1;
    }

    private static string CsvValue(IReadOnlyList<string> row, int index) =>
        index >= 0 && index < row.Count ? row[index] ?? "" : "";

    private static IReadOnlyList<BrowserDataItem> ReadHistory(
        string profilePath, bool firefox, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, firefox ? "places.sqlite" : "History");
        var sql = firefox
            ? "SELECT url, COALESCE(title,url), last_visit_date, visit_count FROM moz_places WHERE url LIKE 'http%' ORDER BY last_visit_date DESC LIMIT 4000"
            : "SELECT url, COALESCE(title,url), last_visit_time, visit_count FROM urls WHERE url LIKE 'http%' ORDER BY last_visit_time DESC LIMIT 4000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var result = new List<BrowserDataItem>();
        foreach (var row in rows)
        {
            if (!IsSafeHttpUrl(row.Text1)) continue;
            long stamp = 0;
            try
            {
                stamp = firefox
                    ? DateTimeOffset.FromUnixTimeMilliseconds(row.Number / 1000).ToUnixTimeMilliseconds()
                    : new DateTimeOffset(DateTime.FromFileTimeUtc(checked(row.Number * 10))).ToUnixTimeMilliseconds();
            }
            catch { }
            result.Add(new BrowserDataItem(
                string.IsNullOrWhiteSpace(row.Text2) ? row.Text1 : row.Text2,
                row.Text1,
                "History · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "history", stamp));
        }
        return result;
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumPasswords(
        string profilePath, BrowserRoot root, BrowserProfileCard profile, List<string> warnings)
    {
        var database = Path.Combine(profilePath, "Login Data");
        const string sql = "SELECT origin_url, username_value, date_created, " +
            "CASE WHEN length(encrypted_value)>0 THEN hex(encrypted_value) ELSE hex(password_value) END " +
            "FROM logins WHERE origin_url LIKE 'http%' AND (length(encrypted_value)>0 OR length(password_value)>0) LIMIT 4000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var key = ReadChromiumEncryptionKey(profilePath, root);
        var results = new List<BrowserDataItem>();
        var locked = 0;
        foreach (var row in rows)
        {
            if (!IsSafeHttpUrl(row.Text1)) continue;
            var encrypted = ParseHex(row.Text3);
            var password = DecryptChromiumSecret(encrypted, key);
            if (password is null) { locked++; continue; }
            var stamp = ChromiumTimeToUnix(row.Number);
            results.Add(new BrowserDataItem(
                string.IsNullOrWhiteSpace(row.Text2) ? new Uri(row.Text1).Host : row.Text2,
                row.Text1, "Passwords · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "credential", stamp,
                row.Text2, password));
        }
        if (locked > 0)
            warnings.Add(profile.Browser + " · " + profile.Profile + ": " + locked +
                " password(s) are protected by App-Bound Encryption or an unsupported key format; export them from the browser to import.");
        return results;
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumCookies(
        string profilePath, BrowserRoot root, BrowserProfileCard profile, List<string> warnings)
    {
        var database = Path.Combine(profilePath, "Network", "Cookies");
        if (!File.Exists(database)) database = Path.Combine(profilePath, "Cookies");
        const string sql = "SELECT host_key, name, expires_utc, " +
            "CASE WHEN length(encrypted_value)>0 THEN 'enc:'||hex(encrypted_value) ELSE 'plain:'||value END, " +
            "path, is_secure, is_httponly, is_persistent, samesite " +
            "FROM cookies WHERE length(encrypted_value)>0 OR value<>'' LIMIT 5000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var key = ReadChromiumEncryptionKey(profilePath, root);
        var results = new List<BrowserDataItem>();
        var locked = 0;
        var appBoundLocked = 0;
        foreach (var row in rows)
        {
            var host = row.Text1.TrimStart('.');
            if (host.Length == 0 || host.Contains('/') || host.Contains(' ')) continue;
            var url = "https://" + host + "/";
            var value = row.Text3.StartsWith("plain:", StringComparison.Ordinal)
                ? row.Text3[6..]
                : row.Text3.StartsWith("enc:", StringComparison.Ordinal)
                    ? DecryptChromiumSecret(ParseHex(row.Text3[4..]), key)
                    : null;
            if (value is null) { locked++; if (row.Text3.StartsWith("enc:", StringComparison.Ordinal)) { var encrypted = ParseHex(row.Text3[4..]); if (encrypted.Length >= 3 && Encoding.ASCII.GetString(encrypted, 0, 3) == "v20") appBoundLocked++; } continue; }
            results.Add(new BrowserDataItem(
                row.Text2, url, "Cookies · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "cookie", ChromiumTimeToUnix(row.Number),
                "", "", host, row.Text2, value,
                "", "", "", "", "", "", "", "",
                row.Text5.Length == 0 ? "/" : row.Text5,
                row.Text6 == "1", row.Text7 == "1", !row.Text1.StartsWith(".", StringComparison.Ordinal),
                row.Text8 != "1", row.Text9 switch { "1" => "no_restriction", "2" => "lax", "3" => "strict", _ => "unspecified" },
                row.Number > 0 ? ChromiumTimeToUnix(row.Number) / 1000 : 0));
        }
        if (locked > 0)
            warnings.Add(profile.Browser + " · " + profile.Profile + ": " + locked +
                " cookie value(s) could not be decrypted; " + appBoundLocked +
                " use Chromium App-Bound Encryption (v20). This build imports Chromium v10/v11 AES-GCM values when the profile's DPAPI-wrapped key is available, plus legacy DPAPI-protected values. It intentionally skips v20 values because they require the originating browser's authorised protection context; use a trusted, user-initiated exporter that produces a Netscape cookie file if you need to import them.");
        return results;
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumAutofill(
        string profilePath, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, "Web Data");
        const string sql =
            "SELECT name, value, date_created, date_last_used FROM autofill WHERE value<>'' " +
            "UNION ALL SELECT 'NAME_FIRST',first_name,0,0 FROM autofill_profile_names WHERE first_name<>'' " +
            "UNION ALL SELECT 'NAME_MIDDLE',middle_name,0,0 FROM autofill_profile_names WHERE middle_name<>'' " +
            "UNION ALL SELECT 'NAME_LAST',last_name,0,0 FROM autofill_profile_names WHERE last_name<>'' " +
            "UNION ALL SELECT 'EMAIL_ADDRESS',email,0,0 FROM autofill_profile_emails WHERE email<>'' " +
            "UNION ALL SELECT 'COMPANY_NAME',company_name,0,0 FROM autofill_profiles WHERE company_name<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_LINE1',street_address,0,0 FROM autofill_profiles WHERE street_address<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_CITY',city,0,0 FROM autofill_profiles WHERE city<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_STATE',state,0,0 FROM autofill_profiles WHERE state<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_ZIP',zipcode,0,0 FROM autofill_profiles WHERE zipcode<>'' " +
            "UNION ALL SELECT 'ADDRESS_HOME_COUNTRY',country_code,0,0 FROM autofill_profiles WHERE country_code<>'' " +
            "UNION ALL SELECT 'PHONE_HOME_WHOLE_NUMBER',number,0,0 FROM autofill_profile_phones WHERE number<>'' LIMIT 4000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var results = new List<BrowserDataItem>();
        foreach (var row in rows)
        {
            var value = row.Text2;
            if (string.IsNullOrWhiteSpace(value) || value.Length > 8000) continue;
            var field = MapChromiumAutofillField(row.Text1);
            if (field.Length == 0) continue;
            results.Add(new BrowserDataItem(
                row.Text1, "https://autofill.invalid/", "Autofill · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "autofill", ChromiumTimeToUnix(row.Number),
                "", "", "", row.Text1, value, field,
                "autofill-" + ShortHash(profile.Browser + "|" + profile.Profile),
                profile.Browser + " · " + profile.Profile));
        }
        return results;
    }

    private static string MapChromiumAutofillField(string name)
    {
        var key = name.Trim().ToUpperInvariant();
        if (key.Contains("EMAIL")) return "email";
        if (key.Contains("PHONE") || key.Contains("TEL")) return "tel";
        if (key.Contains("FIRST")) return "given-name";
        if (key.Contains("MIDDLE")) return "additional-name";
        if (key.Contains("LAST")) return "family-name";
        if (key.Contains("FULL") && key.Contains("NAME")) return "name";
        if (key.Contains("COMPANY") || key.Contains("ORGANIZATION")) return "organization";
        if (key.Contains("LINE1") || key.Contains("ADDRESS_HOME_STREET")) return "address-line1";
        if (key.Contains("LINE2") || key.Contains("APARTMENT")) return "address-line2";
        if (key.Contains("CITY")) return "address-level2";
        if (key.Contains("STATE")) return "address-level1";
        if (key.Contains("ZIP") || key.Contains("POSTAL")) return "postal-code";
        if (key.Contains("COUNTRY")) return "country-name";
        if (key.Contains("NAME")) return "name";
        return "";
    }

    private static IReadOnlyList<BrowserDataItem> ReadChromiumPayments(
        string profilePath, BrowserRoot root, BrowserProfileCard profile, List<string> warnings)
    {
        var database = Path.Combine(profilePath, "Web Data");
        const string sql = "SELECT name_on_card, COALESCE(origin,''), expiration_month, " +
            "CAST(expiration_year AS TEXT), hex(card_number_encrypted) FROM credit_cards LIMIT 1000";
        var rows = QuerySqlite(database, sql, out var opened);
        if (!opened) return [];
        var key = ReadChromiumEncryptionKey(profilePath, root);
        var results = new List<BrowserDataItem>();
        var locked = 0;
        foreach (var row in rows)
        {
            var cardNumber = DecryptChromiumSecret(ParseHex(row.Text4), key) ?? "";
            if (cardNumber.Length > 0 && !cardNumber.All(char.IsDigit)) cardNumber = "";
            if (row.Text4.Length > 0 && cardNumber.Length == 0) locked++;
            results.Add(new BrowserDataItem(
                string.IsNullOrWhiteSpace(row.Text1) ? "Saved payment card" : row.Text1,
                "https://payments.invalid/", "Payments · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "payment", 0,
                "", "", "", "expiry", "",
                "", "", "", row.Text1,
                cardNumber.Length >= 4 ? cardNumber[^4..] : "",
                row.Number.ToString(), row.Text3, cardNumber));
        }
        // Also retain server-synced masked cards. Chromium intentionally stores
        // these without a full PAN, so only the masked metadata is imported.
        const string maskedSql = "SELECT name_on_card, COALESCE(network,''), exp_month, " +
            "CAST(exp_year AS TEXT), COALESCE(last_four,'') FROM masked_credit_cards LIMIT 1000";
        var maskedRows = QuerySqlite(database, maskedSql, out _);
        foreach (var row in maskedRows)
            results.Add(new BrowserDataItem(
                string.IsNullOrWhiteSpace(row.Text1) ? "Masked payment card" : row.Text1,
                "https://payments.invalid/", "Payments · " + profile.Browser + " · " + profile.Profile,
                profile.Browser, profile.Profile, "payment", 0,
                "", "", "", "expiry", "",
                "", "", "", row.Text1, row.Text5,
                row.Number.ToString(), row.Text3, ""));
        if (locked > 0)
            warnings.Add(profile.Browser + " · " + profile.Profile + ": " + locked +
                " saved card number(s) could not be decrypted by the current Windows/browser protection context; cardholder and expiry metadata were still imported.");
        return results;
    }

    private static byte[]? ReadChromiumEncryptionKey(string profilePath, BrowserRoot root)
    {
        var candidates = new[]
        {
            Path.Combine(profilePath, "Local State"),
            Path.Combine(Directory.GetParent(profilePath)?.FullName ?? "", "Local State"),
            Path.Combine(root.Path, "Local State"),
            Path.Combine(Directory.GetParent(root.Path)?.FullName ?? "", "Local State")
        };
        foreach (var file in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!File.Exists(file)) continue;
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                var encoded = document.RootElement.GetProperty("os_crypt").GetProperty("encrypted_key").GetString();
                if (string.IsNullOrWhiteSpace(encoded)) continue;
                var wrapped = Convert.FromBase64String(encoded);
                if (wrapped.Length <= 5 || Encoding.ASCII.GetString(wrapped, 0, 5) != "DPAPI") continue;
                return DpapiUnprotect(wrapped[5..]);
            }
            catch { }
        }
        return null;
    }

    private static string? DecryptChromiumSecret(byte[] encrypted, byte[]? key)
    {
        try
        {
            if (encrypted.Length == 0) return "";
            var prefix = encrypted.Length >= 3 ? Encoding.ASCII.GetString(encrypted, 0, 3) : "";
            if (prefix is "v10" or "v11")
            {
                if (key is null || encrypted.Length < 31) return null;
                var nonce = encrypted.AsSpan(3, 12).ToArray();
                var cipher = encrypted.AsSpan(15, encrypted.Length - 31).ToArray();
                var tag = encrypted.AsSpan(encrypted.Length - 16, 16).ToArray();
                var plain = new byte[cipher.Length];
                using var aes = new AesGcm(key, 16);
                aes.Decrypt(nonce, cipher, tag, plain);
                return Encoding.UTF8.GetString(plain);
            }
            if (prefix == "v20") return null; // Chromium App-Bound Encryption.
            return Encoding.UTF8.GetString(DpapiUnprotect(encrypted));
        }
        catch { return null; }
    }

    private static byte[] ParseHex(string value)
    {
        try { return string.IsNullOrWhiteSpace(value) ? [] : Convert.FromHexString(value); }
        catch { return []; }
    }

    private static long ChromiumTimeToUnix(long value)
    {
        try
        {
            if (value <= 0) return 0;
            return new DateTimeOffset(DateTime.FromFileTimeUtc(checked(value * 10))).ToUnixTimeMilliseconds();
        }
        catch { return 0; }
    }

    private static byte[] DpapiUnprotect(byte[] input)
    {
        var source = new DataBlob { Size = input.Length, Data = Marshal.AllocHGlobal(input.Length) };
        Marshal.Copy(input, 0, source.Data, input.Length);
        DataBlob output = default;
        try
        {
            if (!CryptUnprotectData(ref source, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref output))
                throw new CryptographicException(Marshal.GetLastWin32Error());
            var bytes = new byte[output.Size];
            Marshal.Copy(output.Data, bytes, 0, output.Size);
            return bytes;
        }
        finally
        {
            if (source.Data != IntPtr.Zero) Marshal.FreeHGlobal(source.Data);
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob input, IntPtr description, IntPtr optionalEntropy, IntPtr reserved,
        IntPtr prompt, int flags, ref DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private sealed record SqlRow(string Text1, string Text2, long Number, string Text3,
        string Text4 = "", string Text5 = "", string Text6 = "", string Text7 = "",
        string Text8 = "", string Text9 = "");

    private static IReadOnlyList<SqlRow> QuerySqlite(string path, string sql, out bool opened)
    {
        opened = false;
        var rows = new List<SqlRow>();
        if (!OperatingSystem.IsWindows() || !File.Exists(path)) return rows;
        IntPtr database = IntPtr.Zero, statement = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(path, out database, 0x00000001, IntPtr.Zero) != 0 || database == IntPtr.Zero)
                return rows;
            opened = true;
            if (sqlite3_prepare_v2(database, sql, -1, out statement, IntPtr.Zero) != 0 || statement == IntPtr.Zero)
                return rows;
            while (rows.Count < 4000 && sqlite3_step(statement) == 100)
            {
                rows.Add(new SqlRow(
                    ColumnText(statement, 0),
                    ColumnText(statement, 1),
                    sqlite3_column_int64(statement, 2),
                    ColumnText(statement, 3),
                    ColumnText(statement, 4),
                    ColumnText(statement, 5),
                    ColumnText(statement, 6),
                    ColumnText(statement, 7),
                    ColumnText(statement, 8),
                    ColumnText(statement, 9)));
            }
        }
        catch (DllNotFoundException) { opened = false; }
        catch (EntryPointNotFoundException) { opened = false; }
        catch { }
        finally
        {
            if (statement != IntPtr.Zero) try { sqlite3_finalize(statement); } catch { }
            if (database != IntPtr.Zero) try { sqlite3_close(database); } catch { }
        }
        return rows;
    }

    private static string ColumnText(IntPtr statement, int column)
    {
        var pointer = sqlite3_column_text(statement, column);
        return pointer == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(pointer) ?? "";
    }

    private static string GetString(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object) return "";
        foreach (var item in element.EnumerateObject())
            if (item.Name.Equals(property, IgnoreCase))
                return item.Value.ValueKind == JsonValueKind.String ? item.Value.GetString() ?? "" : item.Value.ToString();
        return "";
    }

    private static bool IsSafeHttpUrl(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 4096 &&
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
        string.IsNullOrEmpty(uri.UserInfo) &&
        !string.IsNullOrWhiteSpace(uri.Host);

    private static string ShortHash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant()[..24];

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_open_v2")]
    private static extern int sqlite3_open_v2(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string filename, out IntPtr database,
        int flags, IntPtr vfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_prepare_v2")]
    private static extern int sqlite3_prepare_v2(
        IntPtr database, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql,
        int byteCount, out IntPtr statement, IntPtr tail);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_step")]
    private static extern int sqlite3_step(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_column_text")]
    private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_column_int64")]
    private static extern long sqlite3_column_int64(IntPtr statement, int column);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_finalize")]
    private static extern int sqlite3_finalize(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "sqlite3_close")]
    private static extern int sqlite3_close(IntPtr database);
}
