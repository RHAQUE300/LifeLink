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
    int BookmarkCount, bool HasHistory);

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

            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "explorer.exe"))
            {
                UseShellExecute = true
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
        var pwaShortcuts = ReadInstalledPwaShortcuts();

        foreach (var shortcut in pwaShortcuts)
        {
            var matchingIndex = result.FindIndex(item =>
                NormaliseAppName(item.Name).Equals(NormaliseAppName(shortcut.Name), StringComparison.Ordinal));
            var id = matchingIndex >= 0
                ? result[matchingIndex].Id
                : "pwa:" + ShortHash(shortcut.Path);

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
                if ($target -match '(?i)\\(msedge|chrome)_proxy\.exe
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
                    appId.Length > 240 || appId.Contains('/') || appId.Contains('\\')) continue;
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
                        if (string.IsNullOrWhiteSpace(name) || name.Length > 140) continue;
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
            if (!Directory.Exists(root.Path)) continue;
            try
            {
                foreach (var profilePath in ProfileDirectories(root))
                {
                    var profileName = root.Firefox
                        ? new DirectoryInfo(profilePath).Name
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
                        bookmarkCount, File.Exists(historyPath)));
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
            if (!Directory.Exists(root.Path)) yield break;
            foreach (var directory in Directory.EnumerateDirectories(root.Path))
                if (File.Exists(Path.Combine(directory, "places.sqlite")))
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

    private static (string Name, string Email) ReadProfileIdentity(BrowserRoot root, string profilePath)
    {
        try
        {
            if (root.Firefox) return (new DirectoryInfo(profilePath).Name, "");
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
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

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
 -and
                    $arguments -match '(?i)(?:^|\s)--app-id=[a-p]{32}(?:\s|$)') {
                  $browser = if ($target -match '(?i)msedge_proxy\.exe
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
                    appId.Length > 240 || appId.Contains('/') || appId.Contains('\\')) continue;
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
                        if (string.IsNullOrWhiteSpace(name) || name.Length > 140) continue;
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
            if (!Directory.Exists(root.Path)) continue;
            try
            {
                foreach (var profilePath in ProfileDirectories(root))
                {
                    var profileName = root.Firefox
                        ? new DirectoryInfo(profilePath).Name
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
                        bookmarkCount, File.Exists(historyPath)));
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
            if (!Directory.Exists(root.Path)) yield break;
            foreach (var directory in Directory.EnumerateDirectories(root.Path))
                if (File.Exists(Path.Combine(directory, "places.sqlite")))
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

    private static (string Name, string Email) ReadProfileIdentity(BrowserRoot root, string profilePath)
    {
        try
        {
            if (root.Firefox) return (new DirectoryInfo(profilePath).Name, "");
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
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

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
                  [pscustomobject]@{
                    Name = $file.BaseName
                    Path = $file.FullName
                    Browser = $browser
                  }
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
                    !string.IsNullOrWhiteSpace(item.Path) && File.Exists(item.Path))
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
                    appId.Length > 240 || appId.Contains('/') || appId.Contains('\\')) continue;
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
                        if (string.IsNullOrWhiteSpace(name) || name.Length > 140) continue;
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
            if (!Directory.Exists(root.Path)) continue;
            try
            {
                foreach (var profilePath in ProfileDirectories(root))
                {
                    var profileName = root.Firefox
                        ? new DirectoryInfo(profilePath).Name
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
                        bookmarkCount, File.Exists(historyPath)));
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
            if (!Directory.Exists(root.Path)) yield break;
            foreach (var directory in Directory.EnumerateDirectories(root.Path))
                if (File.Exists(Path.Combine(directory, "places.sqlite")))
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

    private static (string Name, string Email) ReadProfileIdentity(BrowserRoot root, string profilePath)
    {
        try
        {
            if (root.Firefox) return (new DirectoryInfo(profilePath).Name, "");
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
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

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
