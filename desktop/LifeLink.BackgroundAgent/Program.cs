using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
namespace LifeLink.BackgroundAgent;
internal static class Program
{
    private static async Task Main()
    {
        if(!OperatingSystem.IsWindows())return;
        try
        {
            using var key=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true);
            var exe=Environment.ProcessPath;
            if(!string.IsNullOrWhiteSpace(exe)&&File.Exists(exe))
                key?.SetValue("LifeLinkBackgroundAgent","\""+exe+"\" --background-agent",RegistryValueKind.String);
        }
        catch(Exception ex){Log("Run-key registration failed: "+ex.Message);}
        using var mutex=new Mutex(true,@"Local\LifeLink.BackgroundAgent",out var created);
        if(!created)return;
        using var agent=new BackgroundAgent();
        await agent.RunAsync();
    }
    internal static void Log(string value)
    {
        try
        {
            var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LifeLink","BackgroundAgent");
            Directory.CreateDirectory(dir);var file=Path.Combine(dir,"agent.log");
            var line=DateTimeOffset.UtcNow.ToString("O")+" "+value+Environment.NewLine;
            File.AppendAllText(file,line);if(new FileInfo(file).Length>262144)File.WriteAllText(file,line);
        }catch{}
    }
}
internal sealed class BackgroundAgent:IDisposable
{
    private sealed record Signals(int Version,long DownloadChangedAt,long ProfileChangedAt);
    private readonly string downloads=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
    private readonly string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LifeLink","BackgroundAgent");
    private readonly object watcherGate=new(),fingerprintGate=new(),signalGate=new();
    private readonly Dictionary<string,FileSystemWatcher> watchers=new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer downloadDelay,profileDelay;
    private Timer? reconcile;
    private string downloadHash="",profileHash="";
    private bool disposed;
    private string SignalPath=>Path.Combine(dir,"signals.json");
    public BackgroundAgent()
    {
        downloadDelay=new Timer(_=>CheckDownloads(),null,Timeout.Infinite,Timeout.Infinite);
        profileDelay=new Timer(_=>CheckProfiles(),null,Timeout.Infinite,Timeout.Infinite);
    }
    public Task RunAsync()
    {
        Directory.CreateDirectory(dir);downloadHash=DownloadFingerprint();profileHash=ProfileFingerprint();EnsureWatchers();
        reconcile=new Timer(_=>Reconcile(),null,TimeSpan.FromMinutes(15),TimeSpan.FromMinutes(15));
        Program.Log("Per-user browser and Downloads monitoring started.");
        return Task.Delay(Timeout.InfiniteTimeSpan);
    }
    private static string[] Roots()
    {
        var l=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var r=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return [
            Path.Combine(l,"Microsoft","Edge","User Data"),Path.Combine(l,"Google","Chrome","User Data"),
            Path.Combine(l,"BraveSoftware","Brave-Browser","User Data"),Path.Combine(l,"Vivaldi","User Data"),
            Path.Combine(l,"Chromium","User Data"),Path.Combine(l,"Yandex","YandexBrowser"),
            Path.Combine(r,"Opera Software","Opera Stable"),Path.Combine(r,"Opera Software","Opera GX Stable"),
            Path.Combine(r,"Mozilla","Firefox","Profiles"),Path.Combine(r,"librewolf","Profiles"),
            Path.Combine(r,"Waterfox","Profiles"),Path.Combine(r,"Floorp","Profiles")];
    }
    private void EnsureWatchers()
    {
        lock(watcherGate)
        {
            if(Directory.Exists(downloads))AddWatcher(downloads,true);
            foreach(var root in Roots())
            {
                if(!Directory.Exists(root))continue;AddWatcher(root,false);
                try{foreach(var p in Directory.EnumerateDirectories(root))AddWatcher(p,false);}
                catch(Exception ex){Program.Log("Profile folder scan failed: "+ex.Message);}
            }
        }
    }
    private void AddWatcher(string path,bool isDownloads)
    {
        var key=Path.GetFullPath(path);if(watchers.ContainsKey(key))return;
        try
        {
            var w=new FileSystemWatcher(key)
            {IncludeSubdirectories=false,NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite|NotifyFilters.Size,InternalBufferSize=32768};
            if(isDownloads){w.Created+=OnDownload;w.Changed+=OnDownload;w.Deleted+=OnDownload;w.Renamed+=OnDownloadRename;}
            else{w.Created+=OnProfile;w.Changed+=OnProfile;w.Deleted+=OnProfile;w.Renamed+=OnProfileRename;}
            w.Error+=OnWatcherError;w.EnableRaisingEvents=true;watchers.Add(key,w);
        }catch(Exception ex){Program.Log("Could not watch "+key+": "+ex.Message);}
    }
    private void OnWatcherError(object s,ErrorEventArgs e)
    {Program.Log("File watcher overflow: "+e.GetException().Message);try{reconcile?.Change(TimeSpan.FromSeconds(5),TimeSpan.FromMinutes(15));}catch(ObjectDisposedException){}}
    private static bool IsExport(string p)
    {var x=Path.GetExtension(p);return x.Equals(".csv",StringComparison.OrdinalIgnoreCase)||(x.Equals(".txt",StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(p).Contains("cookie",StringComparison.OrdinalIgnoreCase));}
    private void OnDownload(object s,FileSystemEventArgs e){if(IsExport(e.FullPath))Queue(downloadDelay,4000);}
    private void OnDownloadRename(object s,RenamedEventArgs e){if(IsExport(e.FullPath)||IsExport(e.OldFullPath))Queue(downloadDelay,4000);}
    private void OnProfile(object s,FileSystemEventArgs e){if(Relevant(e.FullPath,e.ChangeType))Queue(profileDelay,1200);if(e.ChangeType==WatcherChangeTypes.Created&&Directory.Exists(e.FullPath))Queue(profileDelay,1200);}
    private void OnProfileRename(object s,RenamedEventArgs e){if(Relevant(e.FullPath,e.ChangeType)||Relevant(e.OldFullPath,WatcherChangeTypes.Deleted))Queue(profileDelay,1200);if(Directory.Exists(e.FullPath))Queue(profileDelay,1200);}
    private static bool Relevant(string p,WatcherChangeTypes change)
    {
        var name=Path.GetFileName(p);
        foreach(var root in Roots())
        try
        {
            var rel=Path.GetRelativePath(root,p);if(rel.StartsWith("..",StringComparison.Ordinal)||Path.IsPathRooted(rel))continue;
            var parts=rel.Split([Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar],StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length==1&&(name.Equals("Local State",StringComparison.OrdinalIgnoreCase)||change is WatcherChangeTypes.Created or WatcherChangeTypes.Deleted or WatcherChangeTypes.Renamed))return true;
            if(parts.Length==2&&(name.Equals("Bookmarks",StringComparison.OrdinalIgnoreCase)||name.Equals("Preferences",StringComparison.OrdinalIgnoreCase)))return true;
        }catch{}
        return false;
    }
    private static void Queue(Timer t,int ms){try{t.Change(ms,Timeout.Infinite);}catch(ObjectDisposedException){}}
    private void CheckDownloads()
    {
        if(disposed)return;var next=DownloadFingerprint();bool changed;
        lock(fingerprintGate){changed=next!=downloadHash;if(changed)downloadHash=next;}if(changed)WriteSignal(true);
    }
    private void CheckProfiles()
    {
        if(disposed)return;var next=ProfileFingerprint();bool changed;
        lock(fingerprintGate){changed=next!=profileHash;if(changed)profileHash=next;}if(changed)WriteSignal(false);EnsureWatchers();
    }
    private void Reconcile(){if(disposed)return;EnsureWatchers();CheckDownloads();CheckProfiles();}
    private string DownloadFingerprint()
    {
        var rows=new List<string>();if(!Directory.Exists(downloads))return "";
        try
        {
            var files=Directory.EnumerateFiles(downloads,"*.csv").Concat(Directory.EnumerateFiles(downloads,"*.txt").Where(p=>Path.GetFileName(p).Contains("cookie",StringComparison.OrdinalIgnoreCase)));
            foreach(var p in files)try{var f=new FileInfo(p);rows.Add(f.FullName.ToLowerInvariant()+"|"+f.Length+"|"+f.LastWriteTimeUtc.Ticks);}catch{}
        }catch(Exception ex){Program.Log("Downloads enumeration failed: "+ex.Message);}
        rows.Sort(StringComparer.OrdinalIgnoreCase);return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",rows))));
    }
    private string ProfileFingerprint()
    {
        var rows=new List<string>();
        foreach(var root in Roots())
        {
            if(!Directory.Exists(root))continue;AddInfo(rows,Path.Combine(root,"Local State"));
            try{foreach(var p in Directory.EnumerateDirectories(root))
            {
                AddInfo(rows,Path.Combine(p,"Bookmarks"));AddInfo(rows,Path.Combine(p,"Preferences"));
                try{var d=new DirectoryInfo(p);rows.Add(d.FullName.ToLowerInvariant()+"|"+d.LastWriteTimeUtc.Ticks);}catch{}
            }}catch{}
        }
        rows.Sort(StringComparer.OrdinalIgnoreCase);return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",rows))));
    }
    private static void AddInfo(List<string> rows,string p){try{var f=new FileInfo(p);if(f.Exists)rows.Add(f.FullName.ToLowerInvariant()+"|"+f.Length+"|"+f.LastWriteTimeUtc.Ticks);}catch{}}
    private void WriteSignal(bool downloadsChanged)
    {
        lock(signalGate)
        try
        {
            var state=new Signals(1,0,0);
            if(File.Exists(SignalPath))try{state=JsonSerializer.Deserialize<Signals>(File.ReadAllText(SignalPath))??state;}catch{}
            var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            now=downloadsChanged?Math.Max(now,state.DownloadChangedAt+1):Math.Max(now,state.ProfileChangedAt+1);
            var next=downloadsChanged?state with{DownloadChangedAt=now}:state with{ProfileChangedAt=now};
            var temp=SignalPath+".tmp";File.WriteAllText(temp,JsonSerializer.Serialize(next));File.Move(temp,SignalPath,true);
        }catch(Exception ex){Program.Log("Signal write failed: "+ex.Message);}
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;reconcile?.Dispose();downloadDelay.Dispose();profileDelay.Dispose();
        lock(watcherGate){foreach(var w in watchers.Values)w.Dispose();watchers.Clear();}
    }
}
