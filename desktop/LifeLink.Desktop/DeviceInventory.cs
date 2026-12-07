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
    string Kind, long LastVisitedAt);

internal sealed record BrowserDataImportResult(
    IReadOnlyList<BrowserDataItem> Items, int ProfilesRead, IReadOnlyList<string> Warnings);

internal static class DeviceInventory
{
    private sealed record BrowserRoot(string Name, string Path, bool Firefox = false);
    private sealed record StartMenuApp(string Name, string AppId, string Id, string Kind = "windows", string ShortcutPath = "", string Browser = "");
    private sealed record InstalledPwaShortcut(string Name, string Path, string Browser);
    private sealed record RegisteredApp(string Name, string Executable, string Id);

    private static readonly StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;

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
                app.Kind.Equals("pwa", StringComparison.OrdinalIgnoreCase))).ToList();

        cards.AddRange(ReadRegisteredApplications().Select(app =>
            new LocalAppCard(app.Id, app.Name, "Windows application",
                "Installed desktop program · " + app.Executable, "windows", false)));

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
            var app = new StartMenuApp(
                shortcut.Name,
                matchingIndex >= 0 ? result[matchingIndex].AppId : "",
                id,
                "pwa",
                shortcut.Path,
                shortcut.Browser);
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
                if ($target -match '(?i)\\(msedge|chrome)_proxy\.exe$' -and
                    $arguments -match '(?i)(?:^|\s)--app-id=[a-p]{32}(?:\s|$)') {
                  $browser = if ($target -match '(?i)msedge_proxy\.exe$') { 'Microsoft Edge' } else { 'Google Chrome' }
                  [pscustomobject]@{ Name = $file.BaseName; Path = $file.FullName; Browser = $browser }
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
                        FindBrowserExecutable(root.Name) is not null));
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
        IEnumerable<string> profileIds, bool includeHistory)
    {
        var requested = new HashSet<string>(
            (profileIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.Ordinal);
        var items = new List<BrowserDataItem>();
        var warnings = new List<string>();
        var profiles = 0;

        foreach (var profile in DiscoverBrowserProfiles())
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

            if (includeHistory)
            {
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

        var unique = items
            .Where(item => IsSafeHttpUrl(item.Url))
            .GroupBy(item => item.Url + "|" + item.Folder, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.LastVisitedAt).First())
            .Take(12000)
            .ToArray();

        if (includeHistory && !OperatingSystem.IsWindows())
            warnings.Add("Browser history import is available only in LifeLink Desktop on Windows.");
        return new BrowserDataImportResult(unique, profiles, warnings.Distinct().Take(40).ToArray());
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

    public static (bool Success, string Browser, string Profile, string Message) LaunchBrowserProfile(
        string profileId, string targetUrl)
    {
        if (!IsSafeHttpUrl(targetUrl))
            return (false, "", "", "Only HTTP and HTTPS websites can be opened in a browser profile.");

        var profile = DiscoverBrowserProfiles().FirstOrDefault(item =>
            string.Equals(item.Id, profileId, StringComparison.Ordinal));
        if (profile is null)
            return (false, "", "", "That browser profile is no longer available. Rescan the device and try again.");
        if (!profile.CanLaunch)
            return (false, profile.Browser, profile.Profile,
                "LifeLink detected this profile but could not locate its browser executable.");

        var root = BrowserRoots().FirstOrDefault(item => item.Name == profile.Browser);
        if (root is null)
            return (false, profile.Browser, profile.Profile, "LifeLink could not resolve this browser adapter.");
        var profilePath = ResolveProfilePath(root, profile);
        if (string.IsNullOrWhiteSpace(profilePath) || !Directory.Exists(profilePath))
            return (false, profile.Browser, profile.Profile, "The browser profile folder is no longer available.");

        var executable = FindBrowserExecutable(profile.Browser);
        if (string.IsNullOrWhiteSpace(executable))
            return (false, profile.Browser, profile.Profile, "The browser executable could not be found.");

        try
        {
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executable) ?? Environment.CurrentDirectory
            };

            if (root.Firefox)
            {
                // Route to the exact profile path. Firefox can hand the URL to an
                // already-running instance that owns this profile; forcing -no-remote
                // would start a second process and fail when that profile is locked.
                start.ArgumentList.Add("-profile");
                start.ArgumentList.Add(profilePath);
                start.ArgumentList.Add("-new-window");
                start.ArgumentList.Add(targetUrl);
            }
            else
            {
                // Chromium-family browsers accept an explicit user-data directory and
                // profile folder. ArgumentList prevents URL/profile data becoming shell code.
                start.ArgumentList.Add("--user-data-dir=" + root.Path);
                var profileDirectory = Path.GetFullPath(profilePath)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var rootDirectory = Path.GetFullPath(root.Path)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!profileDirectory.Equals(rootDirectory, StringComparison.OrdinalIgnoreCase))
                    start.ArgumentList.Add("--profile-directory=" + new DirectoryInfo(profilePath).Name);
                start.ArgumentList.Add("--new-window");
                start.ArgumentList.Add(targetUrl);
            }

            var process = Process.Start(start);
            if (process is null)
                return (false, profile.Browser, profile.Profile, "Windows did not start the selected browser profile.");
            return (true, profile.Browser, profile.Profile,
                "Opened " + targetUrl + " in " + profile.Browser + " · " + profile.Profile + ".");
        }
        catch (Exception ex)
        {
            return (false, profile.Browser, profile.Profile,
                "Windows could not open " + profile.Browser + " · " + profile.Profile + ": " + ex.Message);
        }
    }

    private static string? FindBrowserExecutable(string browser)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        string[] candidates = browser switch
        {
            "Microsoft Edge" =>
            [
                Path.Combine(programFilesX86, "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(programFiles, "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(local, "Microsoft", "Edge", "Application", "msedge.exe")
            ],
            "Google Chrome" =>
            [
                Path.Combine(programFiles, "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(programFilesX86, "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(local, "Google", "Chrome", "Application", "chrome.exe")
            ],
            "Brave" =>
            [
                Path.Combine(programFiles, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
                Path.Combine(programFilesX86, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
                Path.Combine(local, "BraveSoftware", "Brave-Browser", "Application", "brave.exe")
            ],
            "Vivaldi" =>
            [
                Path.Combine(programFiles, "Vivaldi", "Application", "vivaldi.exe"),
                Path.Combine(programFilesX86, "Vivaldi", "Application", "vivaldi.exe"),
                Path.Combine(local, "Vivaldi", "Application", "vivaldi.exe")
            ],
            "Chromium" =>
            [
                Path.Combine(local, "Chromium", "Application", "chrome.exe"),
                Path.Combine(programFiles, "Chromium", "Application", "chrome.exe")
            ],
            "Yandex Browser" =>
            [
                Path.Combine(local, "Yandex", "YandexBrowser", "Application", "browser.exe"),
                Path.Combine(programFiles, "Yandex", "YandexBrowser", "Application", "browser.exe"),
                Path.Combine(programFilesX86, "Yandex", "YandexBrowser", "Application", "browser.exe")
            ],
            "Opera" =>
            [
                Path.Combine(local, "Programs", "Opera", "launcher.exe"),
                Path.Combine(programFiles, "Opera", "launcher.exe"),
                Path.Combine(programFilesX86, "Opera", "launcher.exe")
            ],
            "Opera GX" =>
            [
                Path.Combine(local, "Programs", "Opera GX", "launcher.exe"),
                Path.Combine(programFiles, "Opera GX", "launcher.exe"),
                Path.Combine(programFilesX86, "Opera GX", "launcher.exe")
            ],
            "Mozilla Firefox" =>
            [
                Path.Combine(programFiles, "Mozilla Firefox", "firefox.exe"),
                Path.Combine(programFilesX86, "Mozilla Firefox", "firefox.exe"),
                Path.Combine(local, "Programs", "Firefox", "firefox.exe")
            ],
            "LibreWolf" =>
            [
                Path.Combine(programFiles, "LibreWolf", "librewolf.exe"),
                Path.Combine(programFilesX86, "LibreWolf", "librewolf.exe"),
                Path.Combine(local, "Programs", "LibreWolf", "librewolf.exe")
            ],
            "Waterfox" =>
            [
                Path.Combine(programFiles, "Waterfox", "waterfox.exe"),
                Path.Combine(programFilesX86, "Waterfox", "waterfox.exe"),
                Path.Combine(local, "Waterfox", "waterfox.exe")
            ],
            "Floorp" =>
            [
                Path.Combine(local, "Programs", "Floorp", "floorp.exe"),
                Path.Combine(programFiles, "Floorp", "floorp.exe"),
                Path.Combine(programFilesX86, "Floorp", "floorp.exe")
            ],
            _ => []
        };

        foreach (var candidate in candidates)
            if (File.Exists(candidate)) return candidate;

        var executableName = browser switch
        {
            "Microsoft Edge" => "msedge.exe",
            "Google Chrome" or "Chromium" => "chrome.exe",
            "Brave" => "brave.exe",
            "Vivaldi" => "vivaldi.exe",
            "Yandex Browser" => "browser.exe",
            "Opera" or "Opera GX" => "launcher.exe",
            "Mozilla Firefox" => "firefox.exe",
            "LibreWolf" => "librewolf.exe",
            "Waterfox" => "waterfox.exe",
            "Floorp" => "floorp.exe",
            _ => ""
        };
        if (string.IsNullOrWhiteSpace(executableName)) return null;
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "")
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim(), executableName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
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
                           "ORDER BY start_time DESC LIMIT 300";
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

    private static IReadOnlyList<BrowserDataItem> ReadHistory(
        string profilePath, bool firefox, BrowserProfileCard profile)
    {
        var database = Path.Combine(profilePath, firefox ? "places.sqlite" : "History");
        var sql = firefox
            ? "SELECT url, COALESCE(title,url), last_visit_date, visit_count FROM moz_places WHERE url LIKE 'http%' AND last_visit_date>0 ORDER BY last_visit_date DESC LIMIT 300"
            : "SELECT url, COALESCE(title,url), last_visit_time, visit_count FROM urls WHERE url LIKE 'http%' AND last_visit_time>0 ORDER BY last_visit_time DESC LIMIT 300";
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

    private sealed record SqlRow(string Text1, string Text2, long Number, string Text3);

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
                    ColumnText(statement, 3)));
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
