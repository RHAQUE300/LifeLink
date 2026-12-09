using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace LifeLink.Desktop;

internal sealed class BackgroundAgentBridge : IDisposable
{
    private readonly string _signalDirectory, _signalPath, _agentPath;
    private FileSystemWatcher? _watcher;
    private Timer? _debounce;
    private long _lastDownloadChangeAt, _lastProfileChangeAt;
    private bool _started, _disposed;
    public event EventHandler? BrowserProfilesChanged;
    public event EventHandler? DownloadedExportsChanged;

    public BackgroundAgentBridge(string appDataDirectory,string applicationDirectory)
    {
        _signalDirectory=Path.Combine(appDataDirectory,"BackgroundAgent");
        _signalPath=Path.Combine(_signalDirectory,"signals.json");
        _agentPath=Path.Combine(applicationDirectory,"LifeLink.BackgroundAgent.exe");
    }
    public void Start()
    {
        if(_started||_disposed||!OperatingSystem.IsWindows())return;
        _started=true;Directory.CreateDirectory(_signalDirectory);
        _debounce=new Timer(_=>ReadSignals(),null,Timeout.Infinite,Timeout.Infinite);
        _watcher=new FileSystemWatcher(_signalDirectory,Path.GetFileName(_signalPath))
        {
            NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size,
            IncludeSubdirectories=false,EnableRaisingEvents=true
        };
        _watcher.Changed+=OnChanged;_watcher.Created+=OnChanged;_watcher.Renamed+=(_,_)=>ScheduleRead();
        try
        {
            if(File.Exists(_agentPath))
            {
                var start=new ProcessStartInfo(_agentPath)
                {
                    UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                    WorkingDirectory=Path.GetDirectoryName(_agentPath)??AppContext.BaseDirectory
                };
                Process.Start(start)?.Dispose();
            }
            else Debug.WriteLine("LifeLink background agent missing: "+_agentPath);
        }
        catch(Exception ex){Debug.WriteLine("Could not launch LifeLink background agent: "+ex.Message);}
        ReadSignals();
    }
    private void OnChanged(object sender,FileSystemEventArgs e)=>ScheduleRead();
    private void ScheduleRead(){try{_debounce?.Change(250,Timeout.Infinite);}catch(ObjectDisposedException){}}
    private void ReadSignals()
    {
        if(_disposed||!File.Exists(_signalPath))return;
        try
        {
            using var doc=JsonDocument.Parse(File.ReadAllText(_signalPath));
            var root=doc.RootElement;
            var d=Read(root,"DownloadChangedAt","downloadChangedAt");
            var p=Read(root,"ProfileChangedAt","profileChangedAt");
            if(d>Interlocked.Read(ref _lastDownloadChangeAt)){Interlocked.Exchange(ref _lastDownloadChangeAt,d);DownloadedExportsChanged?.Invoke(this,EventArgs.Empty);}
            if(p>Interlocked.Read(ref _lastProfileChangeAt)){Interlocked.Exchange(ref _lastProfileChangeAt,p);BrowserProfilesChanged?.Invoke(this,EventArgs.Empty);}
        }
        catch(IOException){ScheduleRead();}catch(JsonException){ScheduleRead();}catch(ObjectDisposedException){}
    }
    private static long Read(JsonElement root,string a,string b)
    {if((root.TryGetProperty(a,out var v)||root.TryGetProperty(b,out v))&&v.TryGetInt64(out var n))return n;return 0;}
    public void Dispose(){if(_disposed)return;_disposed=true;_watcher?.Dispose();_debounce?.Dispose();}
}
