using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace LifeLink.Desktop;

internal sealed class BackgroundAgentBridge : IDisposable
{
    private readonly string _signalDirectory, _signalPath;
    private FileSystemWatcher? _watcher;
    private Timer? _debounce;
    private long _lastDownloadChangeAt, _lastProfileChangeAt;
    private bool _started, _disposed;
    public event EventHandler? BrowserProfilesChanged;
    public event EventHandler? DownloadedExportsChanged;

    public BackgroundAgentBridge(string appDataDirectory, string applicationDirectory)
    {
        _signalDirectory = Path.Combine(appDataDirectory, "BackgroundAgent");
        _signalPath = Path.Combine(_signalDirectory, "signals.json");
    }

    public static void EnsureAgentRunning(string appDataDirectory, string applicationDirectory)
    {
        if (!OperatingSystem.IsWindows()) return;

        var agentDirectory = Path.Combine(applicationDirectory, "BackgroundAgent");
        var agentPath = Path.Combine(agentDirectory, "LifeLink.BackgroundAgent.exe");
        var hostLog = Path.Combine(appDataDirectory, "BackgroundAgent", "host.log");

        void Log(string message, Exception? exception = null)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(hostLog)!);
                File.AppendAllText(
                    hostLog,
                    DateTimeOffset.Now.ToString("O") + " [" + Environment.ProcessId + "] " +
                    message + (exception is null ? "" : Environment.NewLine + exception) +
                    Environment.NewLine);
            }
            catch { }
            StartupDiagnostics.Write(message, exception);
        }

        try
        {
            Log("Background-agent launch check. Expected path: " + agentPath);
            if (!File.Exists(agentPath))
            {
                var listing = Directory.Exists(agentDirectory)
                    ? string.Join(", ", Directory.GetFileSystemEntries(agentDirectory).Select(Path.GetFileName))
                    : "(directory missing)";
                Log("Background agent executable is missing. Directory contents: " + listing);
                return;
            }

            foreach (var process in Process.GetProcessesByName("LifeLink.BackgroundAgent"))
            {
                using (process)
                {
                    try
                    {
                        if (!process.HasExited)
                        {
                            Log("Background agent is already running. PID=" + process.Id);
                            return;
                        }
                    }
                    catch { }
                }
            }

            var start = new ProcessStartInfo(agentPath)
            {
                Arguments = "--background-agent",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = agentDirectory
            };

            using var launched = Process.Start(start);
            if (launched is null)
            {
                Log("Process.Start returned null for the background agent.");
                return;
            }

            Log("Background agent process started. PID=" + launched.Id);
        }
        catch (Exception ex)
        {
            Log("Could not launch LifeLink background agent.", ex);
        }
    }

    public void Start()
    {
        if (_started || _disposed || !OperatingSystem.IsWindows()) return;
        _started = true;

        try
        {
            Directory.CreateDirectory(_signalDirectory);
            _debounce = new Timer(_ => ReadSignals(), null, Timeout.Infinite, Timeout.Infinite);
            _watcher = new FileSystemWatcher(_signalDirectory, Path.GetFileName(_signalPath))
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true
            };
            _watcher.Changed += OnChanged;
            _watcher.Created += OnChanged;
            _watcher.Renamed += (_, _) => ScheduleRead();
            ReadSignals();
            StartupDiagnostics.Write("Background-agent signal watcher attached.");
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not attach the background-agent signal watcher.", ex);
        }
    }

    private void OnChanged(object sender, FileSystemEventArgs e) => ScheduleRead();
    private void ScheduleRead()
    {
        try { _debounce?.Change(250, Timeout.Infinite); }
        catch (ObjectDisposedException) { }
    }

    private void ReadSignals()
    {
        if (_disposed || !File.Exists(_signalPath)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(_signalPath));
            var root = doc.RootElement;
            var d = Read(root, "DownloadChangedAt", "downloadChangedAt");
            var p = Read(root, "ProfileChangedAt", "profileChangedAt");
            if (d > Interlocked.Read(ref _lastDownloadChangeAt))
            {
                Interlocked.Exchange(ref _lastDownloadChangeAt, d);
                DownloadedExportsChanged?.Invoke(this, EventArgs.Empty);
            }
            if (p > Interlocked.Read(ref _lastProfileChangeAt))
            {
                Interlocked.Exchange(ref _lastProfileChangeAt, p);
                BrowserProfilesChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (IOException) { ScheduleRead(); }
        catch (JsonException) { ScheduleRead(); }
        catch (ObjectDisposedException) { }
    }

    private static long Read(JsonElement root, string a, string b) =>
        (root.TryGetProperty(a, out var value) || root.TryGetProperty(b, out value)) &&
        value.TryGetInt64(out var number) ? number : 0;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watcher?.Dispose();
        _debounce?.Dispose();
    }
}
