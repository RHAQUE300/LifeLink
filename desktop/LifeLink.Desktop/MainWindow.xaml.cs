using System.IO;
using System.IO.Compression;
using System.Text;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using Velopack;
using Velopack.Sources;

namespace LifeLink.Desktop;

public partial class MainWindow : Window
{
    private sealed class WorkspaceAppEntry
    {
        public required string Id { get; init; }
        public required string Name { get; set; }
        public required string Url { get; set; }
        public int OpenCount { get; set; }
        public bool IsMyApp { get; set; }
        public DateTime LastUsedUtc { get; set; } = DateTime.UtcNow;
    }

    private sealed class WorkspacePane
    {
        public required string Id { get; init; }
        public required WebView2CompositionControl View { get; init; }
        public required Border Frame { get; init; }
        public required Grid ContentHost { get; init; }
        public required TextBlock TitleText { get; init; }
        public string AppId { get; set; } = "";
        public string Name { get; set; } = "Website";
        public string Url { get; set; } = "";
        public bool IsBubbleWindow { get; set; }
        // Keep the requested resource identity separate from the live URL, which may redirect.
        public string BubbleResourceUrl { get; set; } = "";
        public string BubbleId { get; set; } = "";
        public string BubbleName { get; set; } = "";
        public string? FailedUrl { get; set; }
        public bool IsConfigured { get; set; }
        public int ActivationCount { get; set; }
        public DateTime LastActivatedUtc { get; set; } = DateTime.UtcNow;
    }

    private sealed class PendingWebNotification
    {
        public required CoreWebView2Notification Notification { get; init; }
        public WorkspacePane? Pane { get; init; }
        public required string Origin { get; init; }
        public required string PageUrl { get; init; }
    }

    private const int MaxWorkspacePanes = 16;
    private const double AppWorkspaceTopInset = 88d;
    private const double AppWorkspaceBottomInset = 18d;
    private const string WorkspaceAppDragFormat = "LifeLink.WebWorkspaceApp";
    private const string WorkspacePaneDragFormat = "LifeLink.WebWorkspacePane";
    private const string LifeLinkUrl = "https://rhaque300.github.io/LifeLink/";
    private static readonly Uri LifeLinkRoot = new(LifeLinkUrl);
    private static readonly HttpClient ConnectorHttpClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
    }) { Timeout = TimeSpan.FromSeconds(35) };
    private readonly string _appDataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LifeLink");
    private readonly string _profileDirectory;
    private readonly string _recoveryProfileDirectory;
    private readonly string _profileRecoveryMarker;
    private const int BrowserInitializationTimeoutSeconds = 30;
    private bool _usingRecoveryProfile;
    private CoreWebView2Environment? _environment;
    private IReadOnlyList<LocalAppCard> _localApps = Array.Empty<LocalAppCard>();
    private Task<IReadOnlyList<LocalAppCard>>? _initialDeviceInventoryTask;
    private readonly System.Threading.SemaphoreSlim _deviceInventoryLoadGate = new(1, 1);
    private readonly List<WorkspacePane> _workspacePanes = new();
    // Multiple Task Bubble links can arrive in one burst. Serialize pane creation
    // so WebView2 initialization and activation cannot race each other.
    private readonly System.Threading.SemaphoreSlim _workspacePaneCreationGate = new(1, 1);
    private readonly Dictionary<string, WorkspaceAppEntry> _workspaceApps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PendingWebNotification> _pendingWebNotifications = new(StringComparer.Ordinal);
    private readonly Queue<string> _pendingWebNotificationMessages = new();
    private WorkspacePane? _activeWorkspacePane;
    private WorkspacePane? _primaryWorkspacePane;
    private readonly DispatcherTimer _appRailHideTimer = new() { Interval = TimeSpan.FromMilliseconds(520) };
    private readonly DispatcherTimer _homeBarHideTimer = new() { Interval = TimeSpan.FromMilliseconds(1350) };
    private readonly DispatcherTimer _appRailClickSuppressionTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _appRailVisible;
    private bool _homeBarVisible;
    private bool _bottomBarVisible;
    private int _bottomBarAnimationVersion;
    private bool _suppressNextAppRailClick;
    private bool _workspaceSplitHorizontally = true;
    private string? _paneDragStartId;
    private Point _paneDragStartPoint;
    private string? _appRailDragStartId;
    private Point _appRailDragStartPoint;
    private string? _appDockDragStartId;
    private Point _appDockDragStartPoint;
    private bool _suppressNextAppDockClick;
    private bool _workspaceShowOnlyActivePane;
    private WebView2CompositionControl ActiveAppView => _activeWorkspacePane?.View ?? AppView;
    private CoreWebView2? ActiveAppCore => ActiveAppView.CoreWebView2;
    private string _returnUrl = LifeLinkUrl;
    private string? _pendingAuthCallbackUrl;
    private string _activeWebsiteOrigin = "";
    private string _activeAppName = "App";
    private bool _shellReady;
    private bool _initializing;
    private string? _pendingDesktopDestination;
    private readonly DispatcherTimer _toolbarHideTimer = new() { Interval = TimeSpan.FromMilliseconds(5000) };
    private readonly DispatcherTimer _webViewMaintenanceTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private bool _webViewMaintenanceRunning;
    private bool _updateCheckInProgress;
    private bool _recentSnapshotsEnabled = false;
    private int _recentSnapshotCaptureSequence;
    private bool _toolbarVisible;
    private string? _failedWebsiteUrl;
    private readonly TranslateTransform _appPaneMotion = new(0, 0);
    private int _overlayTransitionVersion;
    private bool? _lastViewerThemeDark;
    private BackgroundAgentBridge? _backgroundAgentBridge;
    private bool _browserExportsChangedPending;
    private double _soundVolume = 0.72;
    private bool _systemSoundsEnabled = true;
    private bool _startupSoundPlayed;
    private bool _shutdownSoundStarted;

    public MainWindow()
    {
        StartupDiagnostics.Write("MainWindow constructor entered.");
        InitializeComponent();
        StartupDiagnostics.Write("MainWindow XAML initialized.");
        AppPane.RenderTransform = _appPaneMotion;
        AppRailPanel.SizeChanged += (_, _) =>
            AppRailPanel.Clip = new RectangleGeometry(new Rect(0, 0, AppRailPanel.ActualWidth, AppRailPanel.ActualHeight), 28, 28);
        AppBottomBar.SizeChanged += (_, _) =>
            AppBottomBar.Clip = new RectangleGeometry(new Rect(0, 0, AppBottomBar.ActualWidth, AppBottomBar.ActualHeight), 24, 24);
        AppToolbar.SizeChanged += (_, _) =>
            AppToolbar.Clip = new RectangleGeometry(new Rect(0, 0, AppToolbar.ActualWidth, AppToolbar.ActualHeight), 15, 15);
        AppDockPanel.SizeChanged += (_, _) =>
            AppDockPanel.Clip = new RectangleGeometry(new Rect(0, 0, AppDockPanel.ActualWidth, AppDockPanel.ActualHeight), 24, 24);
        Title = "LifeLink";
        _profileDirectory = Path.Combine(_appDataDirectory, "WebView2");
        _recoveryProfileDirectory = Path.Combine(_appDataDirectory, "WebView2-Recovery");
        _profileRecoveryMarker = Path.Combine(_appDataDirectory, "use-recovery-profile");
        _backgroundAgentBridge = new BackgroundAgentBridge(_appDataDirectory, AppContext.BaseDirectory);
        _backgroundAgentBridge.BrowserProfilesChanged += BackgroundAgent_BrowserProfilesChanged;
        _backgroundAgentBridge.DownloadedExportsChanged += BackgroundAgent_DownloadedExportsChanged;
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        Closed += MainWindow_Closed;
        _webViewMaintenanceTimer.Tick += async (_, _) => await RunScheduledWebViewMaintenanceAsync();
        _toolbarHideTimer.Tick += (_, _) => { _toolbarHideTimer.Stop(); if (!AppToolbar.IsMouseOver) SetToolbarVisible(false); };
        _appRailHideTimer.Tick += (_, _) => { _appRailHideTimer.Stop(); if (!AppRailPanel.IsMouseOver) SetAppRailVisible(false); };
        _homeBarHideTimer.Tick += (_, _) => { _homeBarHideTimer.Stop(); if (!AppHomeBar.IsMouseOver) SetHomeBarVisible(false); };
        _appRailClickSuppressionTimer.Tick += (_, _) =>
        {
            _appRailClickSuppressionTimer.Stop();
            _suppressNextAppRailClick = false;
        };
    }


    public void HandleProtocolLaunch(string rawUri)
    {
        if (!DesktopProtocolRouter.IsSupportedLaunchUri(rawUri)) return;

        Dispatcher.BeginInvoke(() =>
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Show();
            Activate();
            Topmost = true;
            Topmost = false;

            var destination = LifeLinkUrl + "#/apps";
            if (AppOverlayCanvas.Visibility == Visibility.Visible)
                ReturnToLifeLink(destination);
            else if (LifeLinkView.CoreWebView2 is not null)
                LifeLinkView.CoreWebView2.Navigate(destination);
            else
                _pendingDesktopDestination = destination;
        }, DispatcherPriority.Normal);
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _initializing = true;
        StartupDiagnostics.Write("MainWindow Loaded event entered.");

        try
        {
            Directory.CreateDirectory(_appDataDirectory);
            _backgroundAgentBridge?.Start();
            StartupDiagnostics.Write("Background-agent signal watcher attached.");
            _initialDeviceInventoryTask = Task.Run(() => LocalAppLauncher.Load(_appDataDirectory));
            StartupDiagnostics.Write("Windows device inventory discovery started in the background.");
            StartupDiagnostics.Write("Local app configuration loaded.");

            StatusText.Text = "Checking the Microsoft Edge browser runtime…";
            var availableBrowserVersion = CoreWebView2Environment.GetAvailableBrowserVersionString();
            if (string.IsNullOrWhiteSpace(availableBrowserVersion))
                throw new InvalidOperationException("The Microsoft Edge WebView2 Evergreen Runtime was not found.");
            StartupDiagnostics.Write("WebView2 runtime located: " + availableBrowserVersion);

            StatusText.Text = "Preparing the local browser profile…";
            _environment = await CreateBrowserEnvironmentAsync();
            StartupDiagnostics.Write("WebView2 browser environment initialized. Recovery profile=" + _usingRecoveryProfile);

            StatusText.Text = "Connecting the LifeLink workspace…";
            // The LifeLink shell controller supports alpha so clipped native popup
            // surfaces can reveal the independently hosted workspace underneath.
            // Its document paints an opaque page background during normal use, and
            // external website panes retain opaque backing to protect pages such as Gmail.
            // The LifeLink shell uses a transparent controller surface only for native
            // popup composition. Its document paints an opaque page background during
            // normal use; external website panes remain explicitly opaque.
            LifeLinkView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0, 0, 0, 0);
            await LifeLinkView.EnsureCoreWebView2Async(_environment)
                .WaitAsync(TimeSpan.FromSeconds(BrowserInitializationTimeoutSeconds));
            StartupDiagnostics.Write("LifeLink WebView2 control initialized.");

            // Keep startup responsive. The real website surface is initialized lazily
            // on first use and shares this browser profile with the LifeLink workspace.
            SaveSuccessfulProfilePreference();
            ConfigureLifeLinkView();
            _webViewMaintenanceTimer.Start();
            StartupDiagnostics.Write("WebView2 storage maintenance scheduler started (7-day interval; 5-minute system-idle threshold).");

            LifeLinkView.Visibility = Visibility.Visible;
            AppOverlayCanvas.Visibility = Visibility.Collapsed;
            AppOverlayScrim.Visibility = Visibility.Collapsed;
            StatusText.Text = "LifeLink ready · native website viewer available" +
                (_usingRecoveryProfile ? " · recovery profile" : " · saved profile");
            LifeLinkView.CoreWebView2.Navigate(_pendingDesktopDestination ?? LifeLinkUrl);
            _pendingDesktopDestination = null;

            // Update packages download silently while LifeLink is running. The
            // Velopack bootstrap applies a verified pending package next launch.
            _ = CheckForDesktopUpdatesAsync();
            StartupDiagnostics.Write("Main window startup completed successfully.");
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Main window initialization failed.", ex);
            StatusText.Text = "Browser startup failed";
            var details = ex is AggregateException aggregate
                ? string.Join(Environment.NewLine + Environment.NewLine, aggregate.Flatten().InnerExceptions.Select(error => error.Message))
                : ex.Message + (ex.InnerException is null ? "" : Environment.NewLine + ex.InnerException.Message);
            MessageBox.Show(
                "LifeLink could not initialize Microsoft Edge WebView2. The saved browser profile was not deleted. " +
                "Close any other LifeLink windows and check that the Microsoft Edge WebView2 Evergreen Runtime is installed." + Environment.NewLine + Environment.NewLine +
                details,
                "LifeLink startup error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async Task LoadDeviceInventoryAsync(bool notifyHost)
    {
        await _deviceInventoryLoadGate.WaitAsync();
        try
        {
            // PowerShell Start Menu/PWA discovery and registry enumeration can be slow.
            // Keep all of that work off the WPF dispatcher so startup and Apps remain responsive.
            var discoveredApps = await Task.Run(() => LocalAppLauncher.Load(_appDataDirectory));
            _localApps = discoveredApps;
            StartupDiagnostics.Write("Local app configuration and Windows device inventory loaded.");
            if (notifyHost) SendHostReady();
        }
        finally
        {
            _deviceInventoryLoadGate.Release();
        }
    }

    private async Task RefreshDeviceInventoryAsync()
    {
        try
        {
            await LoadDeviceInventoryAsync(notifyHost: true);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Windows device inventory refresh failed.", ex);
            StatusText.Text = "Could not refresh the Windows app inventory: " + ex.Message;
        }
    }

    private static UpdateManager CreateDesktopUpdateManager() =>
        new(new GithubSource("https://github.com/RHAQUE300/LifeLink", null, false));

    private async Task CheckForDesktopUpdatesAsync(bool manual = false)
    {
        if (_updateCheckInProgress)
        {
            if (manual)
                SendDesktopUpdateStatus("checking", "A LifeLink update check is already running.");
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            if (manual)
                SendDesktopUpdateStatus("unavailable", "In-app updates are available for Windows Desktop installations only.");
            return;
        }

        _updateCheckInProgress = true;
        SendDesktopUpdateStatus("checking", "Checking GitHub once for the latest compatible LifeLink release…");

        try
        {
            var manager = CreateDesktopUpdateManager();
            StartupDiagnostics.Write(
                $"Updater started. Installed={manager.IsInstalled}; Portable={manager.IsPortable}; CurrentVersion={manager.CurrentVersion?.ToString() ?? "unknown"}.");

            // Only Velopack-managed MSI and portable installations contain the
            // updater bootstrap and metadata required to safely replace the app.
            if (!manager.IsInstalled)
            {
                const string message = "This LifeLink copy is not a managed installation, so it cannot update itself.";
                StartupDiagnostics.Write(message);
                SendDesktopUpdateStatus("unavailable", message);
                return;
            }

            // One feed check resolves the newest compatible release for this architecture channel.
            // Download that single target once; never walk through each skipped historical version.
            var update = await manager.CheckForUpdatesAsync();
            if (update is null)
            {
                var currentVersion = manager.CurrentVersion?.ToString() ?? "current version";
                SendDesktopUpdateStatus("up-to-date", $"LifeLink is up to date ({currentVersion}).");
                return;
            }

            var targetVersion = update.TargetFullRelease.Version.ToString();
            SendDesktopUpdateStatus("downloading", $"Downloading LifeLink {targetVersion}…", 0, targetVersion);

            var lastReportedProgress = -5;
            // Velopack stages the newest target release in one verified update session.
            await manager.DownloadUpdatesAsync(update, progress =>
            {
                var value = Math.Clamp(progress, 0, 100);
                if (value == 100 || value >= lastReportedProgress + 5)
                {
                    lastReportedProgress = value;
                    SendDesktopUpdateStatus(
                        "downloading",
                        $"Downloading LifeLink {targetVersion}… {value}%",
                        value,
                        targetVersion);
                }
            });

            if (manager.UpdatePendingRestart is null)
                throw new InvalidOperationException(
                    "Velopack finished downloading but did not stage a pending update.");

            SendDesktopUpdateStatus(
                "ready",
                $"LifeLink {targetVersion} is downloaded and verified. Close LifeLink to install it.",
                100,
                targetVersion);
        }
        catch (Exception ex)
        {
            // Update failures are visible in Settings and persisted for support;
            // they must never prevent LifeLink itself from starting.
            StartupDiagnostics.Write("LifeLink update check or download failed.", ex);
            SendDesktopUpdateStatus("error", "LifeLink could not update: " + ex.Message);
        }
        finally
        {
            _updateCheckInProgress = false;
        }
    }

    private void SendDesktopUpdateStatus(
        string status,
        string message,
        int? progress = null,
        string? targetVersion = null)
    {
        StartupDiagnostics.Write($"Desktop updater [{status}]: {message}");

        var payload = JsonSerializer.Serialize(new
        {
            type = "lifelink.desktopUpdateStatus",
            status,
            message,
            progress,
            targetVersion
        });

        void Publish()
        {
            try
            {
                LifeLinkView.CoreWebView2?.PostWebMessageAsJson(payload);
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write("Could not publish desktop update status to LifeLink.", ex);
            }
        }

        if (Dispatcher.CheckAccess()) Publish();
        else Dispatcher.BeginInvoke(new Action(Publish));
    }

    private async Task RunScheduledWebViewMaintenanceAsync()
    {
        if (_webViewMaintenanceRunning || LifeLinkView.CoreWebView2 is null ||
            AppOverlayCanvas.Visibility == Visibility.Visible) return;

        var statePath = Path.Combine(_appDataDirectory, "Maintenance", "webview2-storage.json");
        var lastRun = WebView2StorageMaintenance.ReadLastSuccessfulRun(statePath);
        if (!WebView2StorageMaintenance.IsDue(lastRun, DateTime.UtcNow)) return;
        if (!WebView2StorageMaintenance.IsSystemIdle(WebView2StorageMaintenance.RequiredIdleTime)) return;

        _webViewMaintenanceRunning = true;
        try
        {
            var snapshotPrunerReady = await LifeLinkView.CoreWebView2.ExecuteScriptAsync(
                "typeof pruneRecentWebsiteSnapshots === 'function' ? 'ready' : 'not-ready'");
            if (!string.Equals(snapshotPrunerReady.Trim('"'), "ready", StringComparison.Ordinal))
                return; // Wait until the LifeLink workspace document is fully available.

            var profile = LifeLinkView.CoreWebView2.Profile;
            var storageBefore = WebView2StorageMaintenance.MeasureProfileStorage(profile.ProfilePath);
            StartupDiagnostics.Write("Scheduled WebView2 storage maintenance started. Profile storage before: " +
                string.Join(", ", storageBefore.Select(item => $"{item.Key}={item.Value / 1048576d:F1} MB")));
            await WebView2StorageMaintenance.RunAsync(profile, statePath);
            var storageAfter = WebView2StorageMaintenance.MeasureProfileStorage(profile.ProfilePath);
            StartupDiagnostics.Write("WebView2 profile storage after: " +
                string.Join(", ", storageAfter.Select(item => $"{item.Key}={item.Value / 1048576d:F1} MB")));
            var snapshotCleanup = await LifeLinkView.CoreWebView2.ExecuteScriptAsync(
                "JSON.stringify(pruneRecentWebsiteSnapshots())");
            StartupDiagnostics.Write("Recents snapshot retention result: " + snapshotCleanup);
            StartupDiagnostics.Write("Scheduled WebView2 storage maintenance completed successfully.");
        }
        catch (Exception ex)
        {
            // Maintenance is best-effort and must never interrupt the workspace.
            StartupDiagnostics.Write("Scheduled WebView2 storage maintenance failed; it will retry when the app is next idle.", ex);
        }
        finally
        {
            _webViewMaintenanceRunning = false;
        }
    }

    private async Task<CoreWebView2Environment> CreateBrowserEnvironmentAsync()
    {
        var errors = new List<Exception>();
        var recoveryFirst = File.Exists(_profileRecoveryMarker);
        var candidates = recoveryFirst
            ? new[]
            {
                (Directory: _recoveryProfileDirectory, IsRecovery: true),
                (Directory: _profileDirectory, IsRecovery: false)
            }
            : new[]
            {
                (Directory: _profileDirectory, IsRecovery: false),
                (Directory: _recoveryProfileDirectory, IsRecovery: true)
            };

        foreach (var candidate in candidates)
        {
            StatusText.Text = candidate.IsRecovery
                ? "Trying a clean recovery browser profile…"
                : "Opening the saved local browser profile…";

            try
            {
                var environment = await CreateEnvironmentWithTimeoutAsync(candidate.Directory);
                _usingRecoveryProfile = candidate.IsRecovery;

                return environment;
            }
            catch (Exception profileError)
            {
                errors.Add(new IOException(
                    "Profile '" + candidate.Directory + "' failed: " + profileError.Message,
                    profileError));
            }
        }

        throw new AggregateException(
            "WebView2 could not initialize either the saved or recovery browser profile. " +
            "The saved profile and its site sessions were left untouched.",
            errors);
    }

    private void SaveSuccessfulProfilePreference()
    {
        // Do not prefer a profile until the LifeLink workspace WebView is confirmed usable.
        try
        {
            if (_usingRecoveryProfile)
                File.WriteAllText(_profileRecoveryMarker, "recovery");
            else if (File.Exists(_profileRecoveryMarker))
                File.Delete(_profileRecoveryMarker);
        }
        catch
        {
            // Failure to persist this preference must not block startup.
        }
    }

    private static async Task<CoreWebView2Environment> CreateEnvironmentWithTimeoutAsync(string profileDirectory)
    {
        Directory.CreateDirectory(profileDirectory);

        // Fail quickly with a useful access error instead of letting WebView2
        // wait indefinitely when the profile folder cannot be written.
        var probePath = Path.Combine(profileDirectory, ".lifelink-write-test-" + Guid.NewGuid().ToString("N"));
        using (File.Create(probePath)) { }
        File.Delete(probePath);

        var creation = CoreWebView2Environment.CreateAsync(userDataFolder: profileDirectory);
        try
        {
            return await creation.WaitAsync(TimeSpan.FromSeconds(BrowserInitializationTimeoutSeconds));
        }
        catch (TimeoutException)
        {
            // Observe a late fault after the timeout; do not leave an unobserved task exception.
            _ = creation.ContinueWith(
                task => { _ = task.Exception; },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            throw new TimeoutException(
                "WebView2 did not prepare the profile within " +
                BrowserInitializationTimeoutSeconds +
                " seconds. Another LifeLink process may still be using it, or the browser runtime may be stalled.");
        }
    }

    private void ConfigureLifeLinkView()
    {
        var core = LifeLinkView.CoreWebView2;
        ConfigureCommonSettings(core, enableBridge: true);
        _ = core.AddScriptToExecuteOnDocumentCreatedAsync(@"(() => {
            const root = document.documentElement;
            if (!root || root.classList.contains('lifelink-native-desktop')) return;
            root.classList.add('lifelink-native-desktop');
            const id = 'lifelink-native-render-performance';
            if (document.getElementById(id)) return;
            const style = document.createElement('style');
            style.id = id;
            style.textContent =
                'html.lifelink-native-desktop body{background-attachment:scroll!important}' +
                'html.lifelink-native-desktop .glass{backdrop-filter:blur(3px) saturate(1.05)!important;-webkit-backdrop-filter:blur(3px) saturate(1.05)!important}';
            (document.head || root).appendChild(style);
        })();");
        core.WebMessageReceived += LifeLink_WebMessageReceived;
        core.PermissionRequested += App_PermissionRequested;
        // AppView is reused for both the LifeLink shell and the primary website pane.
        // Resolve its current pane at event time so website notifications retain their
        // owning page and only one handler is registered for this WebView2 control.
        core.NotificationReceived += (_, args) => HandleWebNotificationReceived(args,
            _workspacePanes.FirstOrDefault(pane => ReferenceEquals(pane.View.CoreWebView2, core)));
        core.NavigationStarting += LifeLink_NavigationStarting;
        core.NavigationCompleted += async (_, args) =>
        {
            if (args.IsSuccess)
            {
                StatusText.Text = "LifeLink ready · " + LifeLinkRoot.Host;
                try
                {
                    await core.ExecuteScriptAsync(@"(() => {
                        const publish = () => window.chrome.webview.postMessage({
                            type: 'lifelink.theme',
                            theme: document.documentElement.getAttribute('data-theme') === 'dark' ? 'dark' : 'light'
                        });
                        publish();
                        if (!window.__lifelinkThemeObserver) {
                            window.__lifelinkThemeObserver = new MutationObserver(publish);
                            window.__lifelinkThemeObserver.observe(document.documentElement, {
                                attributes: true, attributeFilter: ['data-theme']
                            });
                        }
                        window.LifeLinkNativeOverlay?.start?.();
                        window.LifeLinkNativeOverlay?.publish?.();
                    })();");
                }
                catch { }
            }
            else StatusText.Text = "LifeLink could not finish loading · " + args.WebErrorStatus;
        };
        core.NewWindowRequested += (_, args) =>
        {
            // Keep shell links and OAuth/payment popups inside the LifeLink window.
            args.Handled = true;
            if (TryGetSafeWebUri(args.Uri, out var popupTarget))
                OpenWebApp(popupTarget.AbsoluteUri, popupTarget.Host, LifeLinkView.Source?.AbsoluteUri ?? LifeLinkUrl);
        };
    }

    private WorkspacePane CreateWorkspacePaneShell(WebView2CompositionControl view, string appId, string name, string url)
    {
        if (view.Parent is Panel oldPanel)
            oldPanel.Children.Remove(view);

        // A website pane is content, not another desktop window. Keep the
        // LifeLink homepage header as the single persistent header above it.
        var content = new Grid { ClipToBounds = true };
        var title = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(name) ? "Website" : name
        };

        var frame = new Border
        {
            Margin = new Thickness(0),
            CornerRadius = new CornerRadius(18),
            Background = new SolidColorBrush(_lastViewerThemeDark == true ? Color.FromRgb(13, 14, 18) : Colors.White),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            ClipToBounds = true,
            Child = content,
            AllowDrop = true
        };

        var pane = new WorkspacePane
        {
            Id = Guid.NewGuid().ToString("N"),
            View = view,
            Frame = frame,
            ContentHost = content,
            TitleText = title,
            AppId = appId,
            Name = string.IsNullOrWhiteSpace(name) ? "Website" : name,
            Url = url
        };

        content.Children.Add(view);
        void ApplyRoundedPaneClip()
        {
            var frameRect = new Rect(0, 0, Math.Max(0, frame.ActualWidth), Math.Max(0, frame.ActualHeight));
            var contentRect = new Rect(0, 0, Math.Max(0, content.ActualWidth), Math.Max(0, content.ActualHeight));
            var viewRect = new Rect(0, 0, Math.Max(0, view.ActualWidth), Math.Max(0, view.ActualHeight));
            frame.Clip = new RectangleGeometry(frameRect, 24, 24);
            content.Clip = new RectangleGeometry(contentRect, 24, 24);
            view.Clip = new RectangleGeometry(viewRect, 24, 24);
        }
        frame.SizeChanged += (_, _) => ApplyRoundedPaneClip();
        content.SizeChanged += (_, _) => ApplyRoundedPaneClip();
        view.SizeChanged += (_, _) => ApplyRoundedPaneClip();
        frame.Tag = pane.Id;
        frame.PreviewMouseDown += (_, _) => ActivateWorkspacePane(pane);
        view.PreviewMouseDown += (_, _) => ActivateWorkspacePane(pane);
        frame.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _paneDragStartId = pane.Id;
            _paneDragStartPoint = e.GetPosition(frame);
        };
        frame.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (_paneDragStartId == pane.Id)
                _paneDragStartId = null;
        };
        frame.MouseMove += WorkspacePaneHeader_MouseMove;
        frame.DragOver += WorkspacePane_DragOver;
        frame.Drop += WorkspacePane_Drop;
        return pane;
    }

    private async Task<WorkspacePane> CreateWorkspacePaneAsync(
        string appId,
        string name,
        string url,
        int insertIndex,
        bool usePrimaryView)
    {
        if (_environment is null)
            throw new InvalidOperationException("The LifeLink browser environment is not ready.");

        var view = usePrimaryView
            ? AppView
            : new WebView2CompositionControl
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Visibility = Visibility.Visible
            };

        WorkspacePane pane;
        if (usePrimaryView && _primaryWorkspacePane is not null)
        {
            pane = _primaryWorkspacePane;
            pane.AppId = appId;
            pane.Name = name;
            pane.Url = url;
            pane.TitleText.Text = name;
            if (view.Parent is Panel currentParent)
                currentParent.Children.Remove(view);
            pane.ContentHost.Children.Add(view);
        }
        else
        {
            pane = CreateWorkspacePaneShell(view, appId, name, url);
            if (usePrimaryView)
                _primaryWorkspacePane = pane;
        }

        _workspacePanes.Insert(Math.Clamp(insertIndex, 0, _workspacePanes.Count), pane);
        RebuildWorkspaceLayout();
        try
        {
            // Apply before controller creation so every Bubble and ordinary
            // browser pane starts with an opaque browser backing surface.
            view.DefaultBackgroundColor = System.Drawing.Color.White;
            await view.EnsureCoreWebView2Async(_environment)
                .WaitAsync(TimeSpan.FromSeconds(BrowserInitializationTimeoutSeconds));
            ConfigureAppView(pane);
            return pane;
        }
        catch
        {
            _workspacePanes.Remove(pane);
            if (view.Parent is Panel viewParent)
                viewParent.Children.Remove(view);
            if (view != AppView)
                view.Dispose();
            RebuildWorkspaceLayout();
            throw;
        }
    }

    private void RebuildWorkspaceLayout()
    {
        BrowserWorkspaceGrid.Children.Clear();
        BrowserWorkspaceGrid.RowDefinitions.Clear();
        BrowserWorkspaceGrid.ColumnDefinitions.Clear();

        if (_workspacePanes.Count == 0)
        {
            if (AppView.Parent is Panel parent)
                parent.Children.Remove(AppView);
            AppView.Visibility = Visibility.Visible;
            BrowserWorkspaceGrid.Children.Add(AppView);
            return;
        }

        IReadOnlyList<WorkspacePane> visiblePanes =
            _workspaceShowOnlyActivePane && _activeWorkspacePane is { } focusedPane
                ? new[] { focusedPane }
                : _workspacePanes;

        if (visiblePanes.Count == 1)
        {
            BrowserWorkspaceGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            BrowserWorkspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            PlaceWorkspacePane(visiblePanes[0], 0, 0, 1, 1);
            return;
        }

        // Three panes use an L-shaped composition. All three browser surfaces
        // occupy visible space; there is no unused fourth quadrant/placeholder.
        if (visiblePanes.Count == 3)
        {
            AddWorkspaceGridDefinitions(3, 3);
            if (_workspaceSplitHorizontally)
            {
                PlaceWorkspacePane(visiblePanes[0], 0, 0, 3, 1);
                PlaceWorkspacePane(visiblePanes[1], 0, 2, 1, 1);
                PlaceWorkspacePane(visiblePanes[2], 2, 2, 1, 1);
                AddVerticalWorkspaceSplitter(0, 3);
                AddHorizontalWorkspaceSplitter(1, 2, 1);
            }
            else
            {
                PlaceWorkspacePane(visiblePanes[0], 0, 0, 1, 3);
                PlaceWorkspacePane(visiblePanes[1], 2, 0, 1, 1);
                PlaceWorkspacePane(visiblePanes[2], 2, 2, 1, 1);
                AddHorizontalWorkspaceSplitter(1, 0, 3);
                AddVerticalWorkspaceSplitter(2, 1);
            }
            return;
        }

        if (visiblePanes.Count == 2)
        {
            var sideBySide = _workspaceSplitHorizontally;
            AddWorkspaceGridDefinitions(sideBySide ? 1 : 3, sideBySide ? 3 : 1);
            if (sideBySide)
            {
                PlaceWorkspacePane(visiblePanes[0], 0, 0, 1, 1);
                PlaceWorkspacePane(visiblePanes[1], 0, 2, 1, 1);
                AddVerticalWorkspaceSplitter(0, 1);
            }
            else
            {
                PlaceWorkspacePane(visiblePanes[0], 0, 0, 1, 1);
                PlaceWorkspacePane(visiblePanes[1], 2, 0, 1, 1);
                AddHorizontalWorkspaceSplitter(1, 0, 1);
            }
            return;
        }

        // Four or more panes use a two-column grid. An odd final pane spans
        // both columns, so larger layouts never create a dangling empty cell.
        var paneRowCount = (visiblePanes.Count + 1) / 2;
        AddWorkspaceGridDefinitions(paneRowCount * 2 - 1, 3);
        for (var index = 0; index < visiblePanes.Count; index++)
        {
            var row = (index / 2) * 2;
            var isLastUnpairedPane = index == visiblePanes.Count - 1 && visiblePanes.Count % 2 == 1;
            PlaceWorkspacePane(visiblePanes[index], row, isLastUnpairedPane ? 0 : (index % 2) * 2,
                1, isLastUnpairedPane ? 3 : 1);
            if (index % 2 == 0 && !isLastUnpairedPane && index + 1 < visiblePanes.Count)
                AddVerticalWorkspaceSplitter(row, 1);
        }
        for (var row = 1; row < paneRowCount * 2 - 1; row += 2)
            AddHorizontalWorkspaceSplitter(row, 0, 3);
    }

    private void AddWorkspaceGridDefinitions(int rowCount, int columnCount)
    {
        for (var column = 0; column < columnCount; column++)
        {
            var splitter = columnCount == 3 && column == 1;
            BrowserWorkspaceGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = splitter ? new GridLength(8) : new GridLength(1, GridUnitType.Star),
                MinWidth = splitter ? 8 : 180
            });
        }
        for (var row = 0; row < rowCount; row++)
        {
            var splitter = rowCount > 1 && row % 2 == 1;
            BrowserWorkspaceGrid.RowDefinitions.Add(new RowDefinition
            {
                Height = splitter ? new GridLength(8) : new GridLength(1, GridUnitType.Star),
                MinHeight = splitter ? 8 : 150
            });
        }
    }

    private void PlaceWorkspacePane(WorkspacePane pane, int row, int column, int rowSpan, int columnSpan)
    {
        pane.View.Visibility = Visibility.Visible;
        Grid.SetRow(pane.Frame, row);
        Grid.SetColumn(pane.Frame, column);
        Grid.SetRowSpan(pane.Frame, rowSpan);
        Grid.SetColumnSpan(pane.Frame, columnSpan);
        pane.Frame.Margin = _workspacePanes.Count > 1 ? new Thickness(4) : new Thickness(0);
        BrowserWorkspaceGrid.Children.Add(pane.Frame);
    }

    private void AddVerticalWorkspaceSplitter(int row, int rowSpan)
    {
        var splitter = new GridSplitter
        {
            Width = 8,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Columns,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            ShowsPreview = true,
            Background = new SolidColorBrush(_lastViewerThemeDark == true ? Color.FromRgb(55, 62, 74) : Color.FromRgb(205, 216, 232)),
            Cursor = Cursors.SizeWE,
            Focusable = false,
            IsTabStop = false
        };
        Grid.SetColumn(splitter, 1);
        Grid.SetRow(splitter, row);
        Grid.SetRowSpan(splitter, rowSpan);
        BrowserWorkspaceGrid.Children.Add(splitter);
    }

    private void AddHorizontalWorkspaceSplitter(int row, int column, int columnSpan)
    {
        var splitter = new GridSplitter
        {
            Height = 8,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Rows,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            ShowsPreview = true,
            Background = new SolidColorBrush(_lastViewerThemeDark == true ? Color.FromRgb(55, 62, 74) : Color.FromRgb(205, 216, 232)),
            Cursor = Cursors.SizeNS,
            Focusable = false,
            IsTabStop = false
        };
        Grid.SetRow(splitter, row);
        Grid.SetColumn(splitter, column);
        Grid.SetColumnSpan(splitter, columnSpan);
        BrowserWorkspaceGrid.Children.Add(splitter);
    }

    private void ImportWorkspaceAppCatalog(JsonElement message)
    {
        if (!message.TryGetProperty("apps", out var apps) || apps.ValueKind != JsonValueKind.Array)
            return;

        // Reconcile the current My Apps shelf rather than retaining apps that
        // the user has since removed from LifeLink.
        foreach (var existing in _workspaceApps.Values)
            existing.IsMyApp = false;

        foreach (var item in apps.EnumerateArray().Take(160))
        {
            var rawUrl = GetString(item, "url");
            if (!TryGetSafeWebUri(rawUrl, out var target) || IsLifeLinkShellUri(target))
                continue;

            var appId = GetString(item, "id").Trim();
            if (appId.Length == 0)
                appId = "web:" + target.Host.ToLowerInvariant();
            if (appId.Length > 220)
                appId = appId[..220];

            var name = GetString(item, "name").Trim();
            if (name.Length == 0) name = target.Host;
            if (name.Length > 80) name = name[..80];

            var isMyApp = string.Equals(GetString(item, "source"), "my-apps", StringComparison.OrdinalIgnoreCase);
            if (!_workspaceApps.TryGetValue(appId, out var entry))
            {
                entry = new WorkspaceAppEntry
                {
                    Id = appId,
                    Name = name,
                    Url = target.AbsoluteUri,
                    LastUsedUtc = DateTime.UtcNow.AddHours(-3),
                    IsMyApp = isMyApp
                };
                _workspaceApps[appId] = entry;
            }

            entry.Name = name;
            entry.Url = target.AbsoluteUri;
            entry.IsMyApp = isMyApp;
            if (item.TryGetProperty("lastUsedAt", out var lastUsed) &&
                lastUsed.TryGetInt64(out var timestamp) &&
                timestamp > 0 && timestamp <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
            {
                var lastUsedUtc = DateTimeOffset.FromUnixTimeMilliseconds(timestamp).UtcDateTime;
                if (lastUsedUtc > entry.LastUsedUtc)
                    entry.LastUsedUtc = lastUsedUtc;
            }
            if (item.TryGetProperty("openCount", out var count) &&
                count.TryGetInt32(out var parsedCount))
                entry.OpenCount = Math.Max(entry.OpenCount, Math.Clamp(parsedCount, 0, 1000));
        }

        RefreshAppRail();
        RefreshAppDock();
    }

    private string RegisterWorkspaceApp(string appId, string name, string url)
    {
        var key = string.IsNullOrWhiteSpace(appId)
            ? "web:" + (Uri.TryCreate(url, UriKind.Absolute, out var parsed) ? parsed.Host.ToLowerInvariant() : Guid.NewGuid().ToString("N"))
            : appId.Trim();
        if (!_workspaceApps.TryGetValue(key, out var entry))
        {
            entry = new WorkspaceAppEntry { Id = key, Name = name, Url = url };
            _workspaceApps[key] = entry;
        }
        entry.Name = string.IsNullOrWhiteSpace(name) ? entry.Name : name.Trim();
        entry.Url = url;
        entry.OpenCount++;
        entry.LastUsedUtc = DateTime.UtcNow;
        RefreshAppRail();
        return key;
    }

    private void TouchWorkspaceApp(WorkspacePane pane, Uri current)
    {
        if (!ReferenceEquals(pane, _activeWorkspacePane) ||
            !_workspaceApps.TryGetValue(pane.AppId, out var entry))
            return;
        entry.Url = current.AbsoluteUri;
        entry.LastUsedUtc = DateTime.UtcNow;
        RefreshAppRail();
    }

    private double GetWorkspaceAppPriority(WorkspaceAppEntry app)
    {
        var ageMinutes = Math.Max(0, (DateTime.UtcNow - app.LastUsedUtc).TotalMinutes);
        var recency = 100d / (1d + ageMinutes / 3d);
        var paneActivations = _workspacePanes
            .Where(pane => string.Equals(pane.AppId, app.Id, StringComparison.OrdinalIgnoreCase))
            .Sum(pane => pane.ActivationCount);
        var frequency = Math.Min(60, (app.OpenCount + Math.Min(12, paneActivations)) * 5d);
        var activeHost = Uri.TryCreate(_activeWorkspacePane?.Url, UriKind.Absolute, out var activeUri) ? activeUri.Host : "";
        var appHost = Uri.TryCreate(app.Url, UriKind.Absolute, out var appUri) ? appUri.Host : "";
        var context = !string.IsNullOrEmpty(activeHost) &&
                      string.Equals(activeHost, appHost, StringComparison.OrdinalIgnoreCase) ? 28d : 0d;
        var active = _activeWorkspacePane is not null &&
                     string.Equals(_activeWorkspacePane.AppId, app.Id, StringComparison.OrdinalIgnoreCase) ? 80d : 0d;
        return recency + frequency + context + active;
    }

    private void RefreshAppRail()
    {
        if (AppRailItems is null) return;
        var dark = _lastViewerThemeDark == true;
        AppRailItems.Children.Clear();

        var panes = _workspacePanes.OrderByDescending(item => item.LastActivatedUtc).ToArray();
        var bubbleGroups = panes
            .Where(pane => pane.IsBubbleWindow && !string.IsNullOrWhiteSpace(pane.BubbleId))
            .GroupBy(pane => pane.BubbleId, StringComparer.Ordinal)
            .OrderByDescending(group => group.Max(pane => pane.LastActivatedUtc))
            .ToArray();

        // Task Bubble pages are shown under their owning Bubble rather than
        // appearing as unrelated windows in a flat list.
        foreach (var group in bubbleGroups)
        {
            var groupPanes = group.OrderByDescending(pane => pane.LastActivatedUtc).ToArray();
            var bubbleName = groupPanes.Select(pane => pane.BubbleName)
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "Task Bubble";
            AddAppRailSectionHeading(bubbleName, groupPanes.Length, isBubble: true);
            foreach (var pane in groupPanes)
                AppRailItems.Children.Add(CreateAppRailPaneButton(pane));
        }

        var otherPanes = panes
            .Where(pane => !pane.IsBubbleWindow || string.IsNullOrWhiteSpace(pane.BubbleId))
            .ToArray();
        if (otherPanes.Length > 0)
        {
            if (bubbleGroups.Length > 0)
                AddAppRailSectionHeading("Other windows", otherPanes.Length, isBubble: false);
            foreach (var pane in otherPanes)
                AppRailItems.Children.Add(CreateAppRailPaneButton(pane));
        }

        if (panes.Length == 0)
            AppRailItems.Children.Add(new TextBlock
            {
                Text = "WebView2 pages you open will appear here. Task Bubble links are grouped by Bubble.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(5, 8, 5, 8),
                FontSize = 11,
                Foreground = new SolidColorBrush(dark ? Color.FromRgb(161, 169, 183) : Color.FromRgb(100, 116, 139))
            });
    }

    private void AddAppRailSectionHeading(string title, int count, bool isBubble)
    {
        var dark = _lastViewerThemeDark == true;
        AppRailItems.Children.Add(new TextBlock
        {
            Text = (isBubble ? "●  " : "") + title + "  ·  " + count,
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(isBubble
                ? (dark ? Color.FromRgb(135, 169, 226) : Color.FromRgb(65, 100, 165))
                : (dark ? Color.FromRgb(161, 169, 183) : Color.FromRgb(100, 116, 139))),
            Margin = new Thickness(4, 10, 4, 5),
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = title
        });
    }

    private Button CreateAppRailPaneButton(WorkspacePane pane)
    {
        var dark = _lastViewerThemeDark == true;
        var host = Uri.TryCreate(pane.Url, UriKind.Absolute, out var uri) ? uri.Host : pane.Url;
        var card = new StackPanel { Margin = new Thickness(0) };
        card.Children.Add(new TextBlock
        {
            Text = pane.Name,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(dark ? Color.FromRgb(245, 245, 247) : Color.FromRgb(32, 41, 56)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        card.Children.Add(new TextBlock
        {
            Text = host,
            FontSize = 10,
            Margin = new Thickness(1, 3, 1, 0),
            Foreground = new SolidColorBrush(dark ? Color.FromRgb(161, 169, 183) : Color.FromRgb(101, 116, 139)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var isActive = ReferenceEquals(pane, _activeWorkspacePane);
        var button = new Button
        {
            Tag = pane.Id,
            Content = card,
            Style = (Style)FindResource("OpenWindowCardButton"),
            Background = new SolidColorBrush(dark
                ? Color.FromArgb(242, 36, 39, 46)
                : Color.FromArgb(242, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(isActive
                ? (dark ? Color.FromRgb(116, 155, 220) : Color.FromRgb(55, 112, 190))
                : (dark ? Color.FromArgb(74, 255, 255, 255) : Color.FromRgb(225, 231, 239))),
            BorderThickness = new Thickness(isActive ? 2 : 1),
            ToolTip = pane.Name + Environment.NewLine + pane.Url
        };
        button.Click += (_, _) =>
        {
            if (_suppressNextAppRailClick)
            {
                _suppressNextAppRailClick = false;
                return;
            }
            ActivateWorkspacePane(pane);
        };
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _appRailDragStartId = pane.Id;
            _appRailDragStartPoint = e.GetPosition(button);
        };
        button.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (_appRailDragStartId == pane.Id)
                _appRailDragStartId = null;
        };
        button.PreviewMouseMove += AppRailItem_PreviewMouseMove;
        return button;
    }

    private void RefreshAppDock()
    {
        if (AppDockItems is null) return;
        AppDockItems.Children.Clear();
        var dark = _lastViewerThemeDark == true;
        var apps = _workspaceApps.Values
            .Where(app => app.IsMyApp && TryGetSafeWebUri(app.Url, out _))
            .OrderByDescending(GetWorkspaceAppPriority)
            .ThenBy(app => app.Name, StringComparer.OrdinalIgnoreCase)
            .Take(100)
            .ToArray();

        foreach (var app in apps)
        {
            var host = Uri.TryCreate(app.Url, UriKind.Absolute, out var uri) ? uri.Host : app.Url;
            var tile = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var iconSurface = new Border
            {
                Width = 54, Height = 54, CornerRadius = new CornerRadius(17),
                Background = new SolidColorBrush(dark ? Color.FromRgb(43, 47, 56) : Color.FromRgb(235, 241, 250)),
                BorderBrush = new SolidColorBrush(dark ? Color.FromArgb(76, 255, 255, 255) : Color.FromRgb(224, 232, 243)),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                ClipToBounds = true
            };
            var icon = new Image { Width = 42, Height = 42, Stretch = Stretch.Uniform, Margin = new Thickness(5) };
            if (Uri.TryCreate(app.Url, UriKind.Absolute, out var appUri))
            {
                var faviconUri = new Uri("https://www.google.com/s2/favicons?domain_url=" +
                    Uri.EscapeDataString(appUri.GetLeftPart(UriPartial.Authority)) + "&sz=128");
                icon.Source = new BitmapImage(faviconUri);
            }
            iconSurface.Child = icon;
            tile.Children.Add(iconSurface);
            tile.Children.Add(new TextBlock
            {
                Text = app.Name, FontSize = 11, FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(dark ? Color.FromRgb(245, 245, 247) : Color.FromRgb(32, 41, 56)),
                TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(2, 9, 2, 2), MaxWidth = 116
            });
            tile.Children.Add(new TextBlock
            {
                Text = host, FontSize = 9, Foreground = new SolidColorBrush(dark ? Color.FromRgb(161, 169, 183) : Color.FromRgb(101, 116, 139)),
                TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(2, 0, 2, 0), MaxWidth = 116
            });

            var button = new Button
            {
                Tag = app.Id,
                Content = tile,
                Width = 128,
                Height = 132,
                Padding = new Thickness(8),
                Margin = new Thickness(5),
                Background = new SolidColorBrush(dark ? Color.FromArgb(232, 36, 39, 46) : Color.FromArgb(226, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(dark ? Color.FromArgb(74, 255, 255, 255) : Color.FromRgb(225, 231, 239)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                ToolTip = "Click to open " + app.Name + " in a new window · drag to split the workspace"
            };
            button.Click += async (_, _) =>
            {
                if (_suppressNextAppDockClick)
                {
                    _suppressNextAppDockClick = false;
                    return;
                }

                SetAppDockVisible(false);
                await OpenWebAppAsync(
                    app.Url, app.Name, _returnUrl, app.Id,
                    createNewPane: true, showAsSingleWindow: true);
            };
            button.PreviewMouseLeftButtonDown += AppDockItem_PreviewMouseLeftButtonDown;
            button.PreviewMouseLeftButtonUp += AppDockItem_PreviewMouseLeftButtonUp;
            button.PreviewMouseMove += AppDockItem_PreviewMouseMove;
            AppDockItems.Children.Add(button);
        }

        if (apps.Length == 0)
            AppDockItems.Children.Add(new TextBlock
            {
                Text = "Your web apps from My Apps will appear here.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Foreground = new SolidColorBrush(dark ? Color.FromRgb(161, 169, 183) : Color.FromRgb(100, 116, 139)),
                Margin = new Thickness(12, 14, 12, 14)
            });
    }

    private void AppDockItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Button { Tag: string appId })
        {
            _suppressNextAppDockClick = false;
            _appDockDragStartId = appId;
            _appDockDragStartPoint = e.GetPosition((IInputElement)sender);
        }
    }

    private void AppDockItem_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) =>
        _appDockDragStartId = null;

    private void AppDockItem_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || sender is not Button button ||
            button.Tag is not string appId ||
            !_workspaceApps.ContainsKey(appId) ||
            !string.Equals(_appDockDragStartId, appId, StringComparison.Ordinal))
            return;

        var current = e.GetPosition(button);
        var movedEnough =
            Math.Abs(current.X - _appDockDragStartPoint.X) >= SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(current.Y - _appDockDragStartPoint.Y) >= SystemParameters.MinimumVerticalDragDistance;
        if (!movedEnough) return;

        _suppressNextAppDockClick = true;
        _appDockDragStartId = null;
        var data = new DataObject(WorkspaceAppDragFormat, appId);
        DragDrop.DoDragDrop(button, data, DragDropEffects.Copy);
    }

    private void SetAppDockVisible(bool visible)
    {
        if (visible)
        {
            RefreshAppDock();
            AppDockPanel.Visibility = Visibility.Visible;
            AppDockPanel.Opacity = 0;
            if (AppDockPanel.RenderTransform is not TranslateTransform transform)
            {
                transform = new TranslateTransform(0, -22);
                AppDockPanel.RenderTransform = transform;
            }
            transform.BeginAnimation(TranslateTransform.YProperty, null);
            transform.Y = -22;
            var duration = LifeLinkMotion.Enter;
            transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation
            {
                To = 0, Duration = duration,
                EasingFunction = LifeLinkMotion.Easing(true)
            });
            AppDockPanel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
            {
                To = 1, Duration = duration,
                EasingFunction = LifeLinkMotion.Easing(true)
            });
            SetToolbarVisible(true);
            return;
        }

        if (AppDockPanel.Visibility != Visibility.Visible) return;
        var hideDuration = LifeLinkMotion.Exit;
        var hideTransform = AppDockPanel.RenderTransform as TranslateTransform;
        if (hideTransform is null)
        {
            hideTransform = new TranslateTransform();
            AppDockPanel.RenderTransform = hideTransform;
        }
        hideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation
        {
            To = -18, Duration = hideDuration,
            EasingFunction = LifeLinkMotion.Easing(false)
        });
        var fade = new DoubleAnimation
        {
            To = 0, Duration = hideDuration,
            EasingFunction = LifeLinkMotion.Easing(false)
        };
        fade.Completed += (_, _) =>
        {
            if (AppDockPanel.Opacity <= 0.01)
            {
                AppDockPanel.Visibility = Visibility.Collapsed;
                hideTransform.BeginAnimation(TranslateTransform.YProperty, null);
                hideTransform.Y = -22;
            }
        };
        AppDockPanel.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void ToggleAppDock_Click(object sender, RoutedEventArgs e) =>
        SetAppDockVisible(AppDockPanel.Visibility != Visibility.Visible);

    private void CloseAppDock_Click(object sender, RoutedEventArgs e) =>
        SetAppDockVisible(false);

    private async Task OpenWorkspaceAppFromRailAsync(string appId)
    {
        if (!_workspaceApps.TryGetValue(appId, out var app)) return;
        var openPane = _workspacePanes.FirstOrDefault(pane =>
            string.Equals(pane.AppId, appId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(pane.Url, app.Url, StringComparison.OrdinalIgnoreCase));
        if (openPane is not null)
        {
            ActivateWorkspacePane(openPane);
            return;
        }

        await OpenWebAppAsync(app.Url, app.Name, _returnUrl, app.Id, createNewPane: false);
    }

    private void ActivateWorkspacePane(WorkspacePane pane)
    {
        if (!_workspacePanes.Contains(pane)) return;
        _activeWorkspacePane = pane;
        pane.ActivationCount++;
        pane.LastActivatedUtc = DateTime.UtcNow;
        if (_workspaceApps.TryGetValue(pane.AppId, out var appEntry))
            appEntry.LastUsedUtc = pane.LastActivatedUtc;
        _failedWebsiteUrl = pane.FailedUrl;
        if (Uri.TryCreate(pane.View.CoreWebView2?.Source, UriKind.Absolute, out var current))
            AddressBox.Text = current.AbsoluteUri;
        else
            AddressBox.Text = pane.Url;
        UpdateNavigationButtons();
        RefreshAppRail();
        if (_workspaceShowOnlyActivePane)
            RebuildWorkspaceLayout();
        pane.View.Focus();
        // Keep the native browser controls available after switching apps;
        // navigation must not leave the user without Back/Forward/address actions.
        SetToolbarVisible(true);
    }

    private void CloseWorkspacePane(WorkspacePane pane)
    {
        CloseWorkspacePane(pane, returnToHomeWhenEmpty: true);
    }

    private void CloseWorkspacePane(WorkspacePane pane, bool returnToHomeWhenEmpty)
    {
        if (!_workspacePanes.Remove(pane)) return;
        if (pane.View.Parent is Panel parent)
            parent.Children.Remove(pane.View);
        CloseWebNotificationsForPane(pane);
        if (pane.IsBubbleWindow)
            PostBubblePaneState("lifelink.bubblePaneClosed", pane.BubbleId, pane.BubbleResourceUrl);
        if (pane.View != AppView)
            pane.View.Dispose();

        if (ReferenceEquals(_activeWorkspacePane, pane))
            _activeWorkspacePane = _workspacePanes
                .OrderByDescending(candidate => candidate.LastActivatedUtc)
                .FirstOrDefault();

        if (_workspacePanes.Count == 0)
        {
            _activeWorkspacePane = null;
            // The primary WebView2 control is reused. Clear its old page so a
            // later independent browser launch cannot resurrect a closed pane.
            AppView.CoreWebView2?.Navigate("about:blank");
            RebuildWorkspaceLayout();
            RefreshAppRail();
            if (returnToHomeWhenEmpty)
                ReturnToLifeLink();
            return;
        }

        RebuildWorkspaceLayout();
        RefreshAppRail();
        if (_activeWorkspacePane is not null)
            ActivateWorkspacePane(_activeWorkspacePane);
        else
            UpdateNavigationButtons();
    }

    private void WorkspacePaneHeader_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed ||
            sender is not FrameworkElement element ||
            element.Tag is not string paneId ||
            !string.Equals(_paneDragStartId, paneId, StringComparison.Ordinal))
            return;

        var current = e.GetPosition(element);
        var movedEnough =
            Math.Abs(current.X - _paneDragStartPoint.X) >= SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(current.Y - _paneDragStartPoint.Y) >= SystemParameters.MinimumVerticalDragDistance;
        if (!movedEnough) return;

        _paneDragStartId = null;
        var data = new DataObject(WorkspacePaneDragFormat, paneId);
        DragDrop.DoDragDrop(element, data, DragDropEffects.Move);
    }

    private void AppRailItem_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || sender is not Button button ||
            button.Tag is not string paneId ||
            !_workspacePanes.Any(pane => pane.Id == paneId) ||
            !string.Equals(_appRailDragStartId, paneId, StringComparison.Ordinal))
            return;

        var current = e.GetPosition(button);
        var movedEnough =
            Math.Abs(current.X - _appRailDragStartPoint.X) >= SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(current.Y - _appRailDragStartPoint.Y) >= SystemParameters.MinimumVerticalDragDistance;
        if (!movedEnough) return;

        _appRailDragStartId = null;
        var data = new DataObject(WorkspacePaneDragFormat, paneId);
        DragDrop.DoDragDrop(button, data, DragDropEffects.Move);
    }

    private void SuppressAppRailClickAfterDrop()
    {
        _suppressNextAppRailClick = true;
        _appRailClickSuppressionTimer.Stop();
        _appRailClickSuppressionTimer.Start();
    }

    private void WorkspaceGrid_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(WorkspaceAppDragFormat))
            e.Effects = DragDropEffects.Copy;
        else if (e.Data.GetDataPresent(WorkspacePaneDragFormat))
            e.Effects = DragDropEffects.Move;
        else
            e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private void WorkspaceGrid_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(WorkspaceAppDragFormat) &&
            e.Data.GetData(WorkspaceAppDragFormat) is string appId &&
            _workspaceApps.TryGetValue(appId, out var app))
        {
            var point = e.GetPosition(BrowserWorkspaceGrid);
            var side = point.X < BrowserWorkspaceGrid.ActualWidth * 0.25 ? "left" :
                       point.X > BrowserWorkspaceGrid.ActualWidth * 0.75 ? "right" :
                       point.Y < BrowserWorkspaceGrid.ActualHeight * 0.35 ? "top" : "bottom";
            _workspaceSplitHorizontally = side is "left" or "right";
            var insertAt = side is "left" or "top" ? 0 : _workspacePanes.Count;
            _workspaceShowOnlyActivePane = false;
            SuppressAppRailClickAfterDrop();
            SetAppDockVisible(false);
            _ = OpenWorkspaceAppInSideAsync(app, insertAt);
        }
        else if (e.Data.GetDataPresent(WorkspacePaneDragFormat) &&
                 e.Data.GetData(WorkspacePaneDragFormat) is string paneId)
        {
            var point = e.GetPosition(BrowserWorkspaceGrid);
            var insertAt = point.X < BrowserWorkspaceGrid.ActualWidth / 2 ? 0 : _workspacePanes.Count;
            MoveWorkspacePane(paneId, insertAt);
        }
        e.Handled = true;
    }

    private void WorkspacePane_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(WorkspaceAppDragFormat)
            ? DragDropEffects.Copy
            : e.Data.GetDataPresent(WorkspacePaneDragFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void WorkspacePane_Drop(object sender, DragEventArgs e)
    {
        if (sender is not FrameworkElement element || element.Tag is not string targetPaneId)
            return;
        var targetIndex = _workspacePanes.FindIndex(pane => pane.Id == targetPaneId);
        if (targetIndex < 0 && element is Border border)
            targetIndex = _workspacePanes.FindIndex(pane => ReferenceEquals(pane.Frame, border));
        if (targetIndex < 0) return;

        if (e.Data.GetDataPresent(WorkspaceAppDragFormat) &&
            e.Data.GetData(WorkspaceAppDragFormat) is string appId &&
            _workspaceApps.TryGetValue(appId, out var app))
        {
            var point = e.GetPosition(element);
            var horizontalEdgeDistance = Math.Min(point.X, element.ActualWidth - point.X) /
                                         Math.Max(1, element.ActualWidth);
            var verticalEdgeDistance = Math.Min(point.Y, element.ActualHeight - point.Y) /
                                       Math.Max(1, element.ActualHeight);
            _workspaceSplitHorizontally = horizontalEdgeDistance < verticalEdgeDistance;
            var beforeTarget = _workspaceSplitHorizontally
                ? point.X < element.ActualWidth / 2
                : point.Y < element.ActualHeight / 2;
            var insertAt = beforeTarget ? targetIndex : targetIndex + 1;
            _workspaceShowOnlyActivePane = false;
            SuppressAppRailClickAfterDrop();
            SetAppDockVisible(false);
            _ = OpenWorkspaceAppInSideAsync(app, insertAt);
        }
        else if (e.Data.GetDataPresent(WorkspacePaneDragFormat) &&
                 e.Data.GetData(WorkspacePaneDragFormat) is string sourcePaneId)
        {
            var point = e.GetPosition(element);
            var beforeTarget = _workspaceSplitHorizontally
                ? point.X < element.ActualWidth / 2
                : point.Y < element.ActualHeight / 2;
            MoveWorkspacePane(sourcePaneId, beforeTarget ? targetIndex : targetIndex + 1);
        }
        e.Handled = true;
    }

    private void MoveWorkspacePane(string paneId, int targetIndex)
    {
        var sourceIndex = _workspacePanes.FindIndex(pane => pane.Id == paneId);
        if (sourceIndex < 0 || _workspacePanes.Count < 2) return;
        var pane = _workspacePanes[sourceIndex];
        targetIndex = Math.Clamp(targetIndex, 0, _workspacePanes.Count);
        _workspacePanes.RemoveAt(sourceIndex);
        if (sourceIndex < targetIndex)
            targetIndex--;
        targetIndex = Math.Clamp(targetIndex, 0, _workspacePanes.Count);
        _workspacePanes.Insert(targetIndex, pane);
        RebuildWorkspaceLayout();
        ActivateWorkspacePane(pane);
    }

    private async Task OpenWorkspaceAppInSideAsync(WorkspaceAppEntry app, int insertIndex)
    {
        _workspaceShowOnlyActivePane = false;
        if (_workspacePanes.Count >= MaxWorkspacePanes)
        {
            StatusText.Text = "This workspace already has sixteen independent windows. Close one before adding another.";
            return;
        }

        await OpenWebAppAsync(app.Url, app.Name, _returnUrl, app.Id, createNewPane: true, insertIndex);
    }

    private void SetAppRailVisible(bool visible)
    {
        if (_appRailVisible == visible)
        {
            if (visible) _appRailHideTimer.Stop();
            return;
        }
        _appRailVisible = visible;
        if (visible)
        {
            _appRailHideTimer.Stop();
            RefreshAppRail();
        }
        var transform = AppRailPanel.RenderTransform as TranslateTransform;
        if (transform is null)
        {
            transform = new TranslateTransform(-290, 0);
            AppRailPanel.RenderTransform = transform;
        }
        transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation
        {
            To = visible ? 0 : -290,
            Duration = LifeLinkMotion.Normal,
            EasingFunction = LifeLinkMotion.Easing(visible)
        });
        if (!visible) _appRailHideTimer.Stop();
    }

    private void SetHomeBarVisible(bool visible)
    {
        if (_homeBarVisible == visible) return;
        _homeBarVisible = visible;
        if (visible)
        {
            _homeBarHideTimer.Stop();
        }
        var transform = AppHomeBar.RenderTransform as TranslateTransform;
        if (transform is null)
        {
            transform = new TranslateTransform(0, -58);
            AppHomeBar.RenderTransform = transform;
        }
        transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation
        {
            To = visible ? 0 : -58,
            Duration = LifeLinkMotion.Normal,
            EasingFunction = LifeLinkMotion.Easing(visible)
        });
        if (!visible) _homeBarHideTimer.Stop();
    }

    private bool HasOpenBubblePanes => _workspacePanes.Any(pane =>
        pane.IsBubbleWindow && !string.IsNullOrWhiteSpace(pane.BubbleId));

    private void AppRail_MouseEnter(object sender, MouseEventArgs e) => _appRailHideTimer.Stop();

    private void AppRail_MouseLeave(object sender, MouseEventArgs e)
    {
        _appRailHideTimer.Stop();
        if (HasOpenBubblePanes) return;
        _appRailHideTimer.Start();
    }

    private void AppHomeBar_MouseEnter(object sender, MouseEventArgs e) => _homeBarHideTimer.Stop();

    private void AppHomeBar_MouseLeave(object sender, MouseEventArgs e)
    {
        _homeBarHideTimer.Stop();
        _homeBarHideTimer.Start();
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (AppOverlayCanvas.Visibility != Visibility.Visible) return;
        if (HasOpenBubblePanes && _appRailVisible)
        {
            _appRailHideTimer.Stop();
            return;
        }
        var point = e.GetPosition(this);
        // The real LifeLink header remains visible above the WebView2 pane;
        // do not reveal a second, synthetic title bar over it.
        if (point.X <= 10 && point.Y >= 52)
            SetAppRailVisible(true);
        else if (!AppRailPanel.IsMouseOver && !_appRailHideTimer.IsEnabled)
        {
            _appRailHideTimer.Start();
        }
    }

    private void ToggleBottomBar_Click(object sender, RoutedEventArgs e) =>
        SetBottomBarVisible(!_bottomBarVisible);

    private void ToggleBottomBarFromHost() =>
        SetBottomBarVisible(!_bottomBarVisible);

    private void SetBottomBarVisible(bool visible)
    {
        if (_bottomBarVisible == visible) return;
        _bottomBarVisible = visible;
        ToggleBottomBarEyeSlash.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        PositionAppPane(center: false);
        var motion = AppBottomBar.RenderTransform as TranslateTransform;
        if (motion is null)
        {
            motion = new TranslateTransform(0, 76);
            AppBottomBar.RenderTransform = motion;
        }

        if (visible)
        {
            AppBottomBar.Visibility = Visibility.Visible;
            AppBottomBar.IsHitTestVisible = true;
        }

        // Retarget from the current animated values. Clearing the previous
        // clock first prevents a rapid hide/show from snapping back to an old
        // keyframe or allowing an obsolete hide callback to collapse a visible bar.
        var transition = ++_bottomBarAnimationVersion;
        var currentY = motion.Y;
        var currentOpacity = AppBottomBar.Opacity;
        motion.BeginAnimation(TranslateTransform.YProperty, null);
        AppBottomBar.BeginAnimation(UIElement.OpacityProperty, null);
        motion.Y = currentY;
        AppBottomBar.Opacity = currentOpacity;

        var duration = LifeLinkMotion.Slow;
        var slide = new DoubleAnimation
        {
            From = currentY,
            To = visible ? 0 : 76,
            Duration = duration,
            EasingFunction = LifeLinkMotion.Easing(visible)
        };
        if (!visible)
            slide.Completed += (_, _) =>
            {
                if (transition != _bottomBarAnimationVersion || _bottomBarVisible) return;
                motion.Y = 76;
                AppBottomBar.Opacity = 0;
                AppBottomBar.Visibility = Visibility.Collapsed;
                AppBottomBar.IsHitTestVisible = false;
            };
        motion.BeginAnimation(TranslateTransform.YProperty, slide);
        AppBottomBar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
        {
            From = currentOpacity,
            To = visible ? 1 : 0,
            Duration = duration,
            EasingFunction = LifeLinkMotion.Easing(visible)
        });
    }

    private void BottomBarApps_Click(object sender, RoutedEventArgs e) =>
        SetAppDockVisible(true);

    private void BottomBarHide_Click(object sender, RoutedEventArgs e) =>
        SetBottomBarVisible(false);

    private void BottomBarNavigation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string route } || !route.StartsWith("#/", StringComparison.Ordinal))
            return;
        SetBottomBarVisible(false);
        SetAppDockVisible(false);
        ReturnToLifeLink(LifeLinkUrl + route);
    }

    private async Task<bool> OpenWebAppAsync(
        string rawUrl,
        string name,
        string returnUrl,
        string appId = "",
        bool createNewPane = false,
        int? insertIndex = null,
        bool showAsSingleWindow = false,
        bool isBubbleWindow = false,
        string bubbleId = "",
        string bubbleName = "")
    {
        if (!TryGetSafeWebUri(rawUrl, out var target))
        {
            SendLaunchResult(false, "LifeLink rejected that URL. Only normal HTTP and HTTPS websites can open here.");
            return false;
        }

        if (IsLifeLinkShellUri(target))
        {
            // This is a LifeLink route, not an independent website pane. Clear the
            // JavaScript pending-open state so the resource cannot remain stuck.
            if (isBubbleWindow)
                PostBubblePaneState("lifelink.bubblePaneOpenFailed", bubbleId, target.AbsoluteUri);
            ReturnToLifeLink(target.AbsoluteUri);
            return true;
        }

        _returnUrl = IsLifeLinkShellUri(returnUrl) ? returnUrl : LifeLinkUrl;
        _activeWebsiteOrigin = target.Host;
        _pendingAuthCallbackUrl = null;
        var displayName = string.IsNullOrWhiteSpace(name)
            ? target.Host
            : name.Trim()[..Math.Min(name.Trim().Length, 80)];
        _activeAppName = displayName;

        try
        {
            if (_environment is null)
                throw new InvalidOperationException("The LifeLink browser environment is not ready.");

            // Set the requested presentation mode before rebuilding the grid.
            // Otherwise the newly created pane is first laid out alongside every
            // existing pane and briefly flashes in a split workspace on a normal click.
            if (createNewPane)
                _workspaceShowOnlyActivePane = showAsSingleWindow;

            AnimateAppPaneIn();
            WorkspacePane pane;
            var reusedExistingBubblePane = false;
            if (createNewPane || _workspacePanes.Count == 0)
            {
                await _workspacePaneCreationGate.WaitAsync();
                try
                {
                    // Requests can arrive together before the first pane has been
                    // registered. Recheck Bubble identity inside the creation gate,
                    // not only in the message handler before entering this method.
                    var existingBubblePane = isBubbleWindow && !string.IsNullOrWhiteSpace(bubbleId)
                        ? _workspacePanes.FirstOrDefault(candidate =>
                            candidate.IsBubbleWindow &&
                            string.Equals(candidate.BubbleId, bubbleId, StringComparison.Ordinal) &&
                            (string.Equals(candidate.BubbleResourceUrl, target.AbsoluteUri, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(candidate.Url, target.AbsoluteUri, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(candidate.View.CoreWebView2?.Source, target.AbsoluteUri, StringComparison.OrdinalIgnoreCase)))
                        : null;
                    if (existingBubblePane is not null)
                    {
                        pane = existingBubblePane;
                        reusedExistingBubblePane = true;
                    }
                    // A non-new-window request may have become redundant while it
                    // waited for another pane to finish initialising.
                    else if (!createNewPane && _workspacePanes.Count > 0)
                    {
                        pane = _activeWorkspacePane ?? _workspacePanes[0];
                    }
                    else
                    {
                        if (_workspacePanes.Count >= MaxWorkspacePanes)
                        {
                            StatusText.Text = "This workspace already has sixteen independent windows. Close one before adding another.";
                            if (isBubbleWindow) PostBubblePaneState("lifelink.bubblePaneOpenFailed", bubbleId, target.AbsoluteUri);
                            return false;
                        }

                        pane = await CreateWorkspacePaneAsync(
                            appId, displayName, target.AbsoluteUri,
                            insertIndex ?? _workspacePanes.Count,
                            usePrimaryView: _workspacePanes.Count == 0);
                    }

                    // Publish Bubble identity before releasing the gate. A second
                    // request can now deduplicate against this pane even if it arrives
                    // before the first request finishes its navigation setup.
                    if (!reusedExistingBubblePane && isBubbleWindow)
                    {
                        pane.IsBubbleWindow = true;
                        pane.BubbleResourceUrl = target.AbsoluteUri;
                        pane.BubbleId = bubbleId;
                        pane.BubbleName = string.IsNullOrWhiteSpace(bubbleName)
                            ? "Task Bubble"
                            : bubbleName.Trim()[..Math.Min(bubbleName.Trim().Length, 80)];
                    }
                }
                finally
                {
                    _workspacePaneCreationGate.Release();
                }
            }
            else
            {
                pane = _activeWorkspacePane ?? _workspacePanes[0];
            }

            if (reusedExistingBubblePane)
            {
                ActivateWorkspacePane(pane);
                SetAppRailVisible(true);
                PostBubblePaneState("lifelink.bubblePaneOpened", bubbleId, target.AbsoluteUri);
                return true;
            }

            pane.AppId = appId;
            pane.Name = displayName;
            pane.Url = target.AbsoluteUri;
            pane.IsBubbleWindow = isBubbleWindow;
            pane.BubbleResourceUrl = isBubbleWindow ? target.AbsoluteUri : "";
            pane.BubbleId = isBubbleWindow ? bubbleId : "";
            pane.BubbleName = isBubbleWindow ? (string.IsNullOrWhiteSpace(bubbleName) ? "Task Bubble" : bubbleName.Trim()[..Math.Min(bubbleName.Trim().Length, 80)]) : "";
            pane.TitleText.Text = displayName;
            pane.AppId = RegisterWorkspaceApp(appId, displayName, target.AbsoluteUri);
            ActivateWorkspacePane(pane);
            if (isBubbleWindow) SetAppRailVisible(true);
            AddressBox.Text = target.AbsoluteUri;
            UpdateNavigationButtons();
            SetToolbarVisible(false);
            pane.View.CoreWebView2?.Navigate(target.AbsoluteUri);
            if (isBubbleWindow)
                PostBubblePaneState("lifelink.bubblePaneOpened", bubbleId, target.AbsoluteUri);
            StatusText.Text = "Running " + displayName + " in an independent LifeLink WebView2 window…";
            return true;
        }
        catch (Exception ex)
        {
            StatusText.Text = "The native website surface could not open " + displayName + ": " + ex.Message;
            if (isBubbleWindow) PostBubblePaneState("lifelink.bubblePaneOpenFailed", bubbleId, target.AbsoluteUri);
            if (_workspacePanes.Count == 0)
                CollapseAppPaneImmediately();
            return false;
        }
    }

    private async void OpenWebApp(string rawUrl, string name, string returnUrl, string appId = "")
    {
        await OpenWebAppAsync(rawUrl, name, returnUrl, appId);
    }

    private async Task OpenWebWorkspaceAsync(JsonElement message)
    {
        try
        {
            if (!message.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Array)
            {
                StatusText.Text = "The Focus workspace did not contain a valid page list.";
                return;
            }

            var validPages = new List<(string Name, string Url)>();
            foreach (var item in pages.EnumerateArray())
            {
                if (validPages.Count >= MaxWorkspacePanes) break;
                var url = GetString(item, "url");
                if (!TryGetSafeWebUri(url, out var safe)) continue;
                var pageName = GetString(item, "title");
                if (string.IsNullOrWhiteSpace(pageName)) pageName = safe.Host;
                validPages.Add((pageName[..Math.Min(pageName.Length, 80)], safe.AbsoluteUri));
            }
            if (validPages.Count == 0)
            {
                StatusText.Text = "No safe website links were available in this Focus workspace.";
                return;
            }

            var returnUrl = GetString(message, "returnUrl");
            if (!IsLifeLinkShellUri(returnUrl)) returnUrl = LifeLinkUrl;
            var bubbleId = GetString(message, "bubbleId");
            var bubbleName = GetString(message, "title");
            var isBubbleWorkspace = !string.IsNullOrWhiteSpace(bubbleId);

            // A Focus workspace is another view over the user's open windows,
            // not a destructive replacement of the current browser session.
            // Keep every existing pane visible and reuse panes already opened
            // automatically for this Bubble instead of navigating over them.
            _workspaceShowOnlyActivePane = false;
            RebuildWorkspaceLayout();

            var openedCount = 0;
            WorkspacePane? firstBubblePane = null;
            foreach (var page in validPages)
            {
                WorkspacePane? existingBubblePane = null;
                if (isBubbleWorkspace)
                {
                    existingBubblePane = _workspacePanes.FirstOrDefault(pane =>
                        pane.IsBubbleWindow &&
                        string.Equals(pane.BubbleId, bubbleId, StringComparison.Ordinal) &&
                        (string.Equals(pane.BubbleResourceUrl, page.Url, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(pane.Url, page.Url, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(pane.View.CoreWebView2?.Source, page.Url, StringComparison.OrdinalIgnoreCase)));
                }

                if (existingBubblePane is not null)
                {
                    firstBubblePane ??= existingBubblePane;
                    ActivateWorkspacePane(existingBubblePane);
                    openedCount++;
                    continue;
                }

                var appId = "task-page:" + new Uri(page.Url).Host.ToLowerInvariant();
                var createNewPane = _workspacePanes.Count > 0;
                if (await OpenWebAppAsync(
                    page.Url, page.Name, returnUrl, appId,
                    createNewPane: createNewPane,
                    insertIndex: _workspacePanes.Count,
                    showAsSingleWindow: false,
                    isBubbleWindow: isBubbleWorkspace,
                    bubbleId: isBubbleWorkspace ? bubbleId : "",
                    bubbleName: isBubbleWorkspace ? bubbleName : ""))
                {
                    openedCount++;
                    if (isBubbleWorkspace && firstBubblePane is null)
                    {
                        firstBubblePane = _workspacePanes.FirstOrDefault(pane =>
                            pane.IsBubbleWindow &&
                            string.Equals(pane.BubbleId, bubbleId, StringComparison.Ordinal) &&
                            string.Equals(pane.Url, page.Url, StringComparison.OrdinalIgnoreCase));
                    }
                }
            }

            if (firstBubblePane is not null)
                ActivateWorkspacePane(firstBubblePane);

            StatusText.Text = openedCount == validPages.Count
                ? "Focus workspace opened with " + openedCount + " independent WebView2 windows."
                : "Focus workspace opened " + openedCount + " of " + validPages.Count + " requested windows.";
            RefreshAppRail();
            if (isBubbleWorkspace) SetAppRailVisible(true);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not open the Focus workspace: " + ex.Message;
            StartupDiagnostics.Write("Focus workspace WebView2 launch failed.", ex);
        }
    }

    private void ConfigureAppView(WorkspacePane pane)
    {
        if (pane.IsConfigured || pane.View.CoreWebView2 is not { } core) return;
        ConfigureCommonSettings(core, enableBridge: false);
        core.NavigationStarting += (_, args) => App_NavigationStarting(pane, args);
        core.WebResourceResponseReceived += (_, responseArgs) =>
        {
            if (responseArgs.Response is null || responseArgs.Response.StatusCode < 400)
                return;

            var failedUrl = responseArgs.Request.Uri;
            if (!Uri.TryCreate(core.Source, UriKind.Absolute, out var activeDocument) ||
                !string.Equals(activeDocument.AbsoluteUri, failedUrl, StringComparison.OrdinalIgnoreCase))
                return;
            if (Uri.TryCreate(failedUrl, UriKind.Absolute, out var failedUri) &&
                failedUri.Scheme is "http" or "https")
            {
                pane.FailedUrl = failedUri.AbsoluteUri;
                if (ReferenceEquals(pane, _activeWorkspacePane))
                    _failedWebsiteUrl = pane.FailedUrl;
            }
        };
        core.NavigationCompleted += async (_, args) =>
        {
            if (Uri.TryCreate(core.Source, UriKind.Absolute, out var current))
            {
                pane.Url = current.AbsoluteUri;
                TouchWorkspaceApp(pane, current);
                if (ReferenceEquals(pane, _activeWorkspacePane))
                {
                    AddressBox.Text = current.AbsoluteUri;
                    pane.FailedUrl = !args.IsSuccess && current.Scheme is "http" or "https"
                        ? current.AbsoluteUri
                        : null;
                    _failedWebsiteUrl = pane.FailedUrl;
                    StatusText.Text = args.IsSuccess ? "Website ready · " + pane.Name : "Website navigation error: " + args.WebErrorStatus;
                    UpdateNavigationButtons();
                }

                if (!string.IsNullOrWhiteSpace(_pendingAuthCallbackUrl) &&
                    string.Equals(current.AbsoluteUri, _pendingAuthCallbackUrl, StringComparison.OrdinalIgnoreCase))
                {
                    _pendingAuthCallbackUrl = null;
                    SendWebsiteNavigation(current.AbsoluteUri, args.IsSuccess, core.DocumentTitle);
                    return;
                }

                // Only the active pane may update LifeLink's shared browser toolbar
                // and current-page state. Inactive panes still contribute their
                // independent history/preview snapshots.
                if (ReferenceEquals(pane, _activeWorkspacePane))
                    SendWebsiteNavigation(current.AbsoluteUri, args.IsSuccess, core.DocumentTitle);
                if (args.IsSuccess && ReferenceEquals(pane, _activeWorkspacePane) && _recentSnapshotsEnabled)
                    _ = SendRecentWebsiteSnapshotAsync(core, current.AbsoluteUri, core.DocumentTitle);
            }
        };
        core.NewWindowRequested += (_, args) => HandlePopupRequest(pane, args);
        core.PermissionRequested += App_PermissionRequested;
        // ConfigureLifeLinkView already owns the dynamic handler for AppView.
        // Additional independent WebView2 controls need a pane-bound handler.
        if (!ReferenceEquals(pane.View, AppView))
            core.NotificationReceived += (_, args) => HandleWebNotificationReceived(args, pane);
        core.DownloadStarting += (_, args) =>
        {
            var operation = args.DownloadOperation;
            var sourceUrl = operation?.Uri ?? "";
            var fileName = Path.GetFileName(args.ResultFilePath);
            if (ReferenceEquals(pane, _activeWorkspacePane))
                StatusText.Text = "Download requested · " + (string.IsNullOrWhiteSpace(fileName) ? "WebView2 download" : fileName);
            if (LifeLinkView.CoreWebView2 is not null)
                LifeLinkView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
                {
                    type = "lifelink.websiteDownload",
                    url = sourceUrl,
                    fileName,
                    mimeType = operation?.MimeType ?? "",
                    totalBytes = operation?.TotalBytesToReceive ?? 0
                }));
        };
        pane.IsConfigured = true;
    }

    private static void ConfigureCommonSettings(CoreWebView2 core, bool enableBridge)
    {
        core.Settings.IsWebMessageEnabled = enableBridge;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = true;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.AreDefaultScriptDialogsEnabled = true;
        // Suppress scrollbar chrome in both LifeLink and third-party pages hosted
        // in WebView2. Native wheel, touchpad and keyboard scrolling stay enabled.
        _ = core.AddScriptToExecuteOnDocumentCreatedAsync(@"
            (() => {
                const id = 'lifelink-hidden-scrollbars';
                if (document.getElementById(id)) return;
                const style = document.createElement('style');
                style.id = id;
                style.textContent = '*{scrollbar-width:none!important;scrollbar-color:transparent transparent!important}*::-webkit-scrollbar{display:none!important;width:0!important;height:0!important}*::-webkit-scrollbar-thumb,*::-webkit-scrollbar-track{background:transparent!important;border:0!important}';
                (document.head || document.documentElement).appendChild(style);
            })();");
    }

    private void LifeLink_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsLifeLinkShellUri(e.Source))
        {
            StatusText.Text = "Ignored a message from a non-LifeLink page";
            return;
        }

        try
        {
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var root = message.RootElement;
            var type = GetString(root, "type");

            switch (type)
            {
                case "lifelink.hello":
                    _shellReady = true;
                    SendHostReady();
                    break;

                case "lifelink.motionPreferences":
                    if (root.TryGetProperty("reduced", out var reducedMotion) &&
                        (reducedMotion.ValueKind == JsonValueKind.True || reducedMotion.ValueKind == JsonValueKind.False))
                        LifeLinkMotion.SetUserReducedMotion(reducedMotion.GetBoolean());
                    break;

                case "lifelink.webNotificationAction":
                    HandleWebNotificationAction(root);
                    break;

                case "lifelink.soundPreferences":
                    if (root.TryGetProperty("volume", out var soundVolume) && soundVolume.TryGetDouble(out var parsedVolume))
                        _soundVolume = Math.Clamp(parsedVolume, 0d, 1d);
                    if (root.TryGetProperty("systemEnabled", out var systemEnabled) &&
                        (systemEnabled.ValueKind == JsonValueKind.True || systemEnabled.ValueKind == JsonValueKind.False))
                        _systemSoundsEnabled = systemEnabled.GetBoolean();
                    if (!_startupSoundPlayed)
                    {
                        _startupSoundPlayed = true;
                        if (_systemSoundsEnabled && _soundVolume > 0)
                            LifeLinkNativeSound.Play("startup", _soundVolume);
                    }
                    break;

                case "lifelink.theme":
                    ApplyViewerTheme(string.Equals(GetString(root, "theme"), "dark", StringComparison.OrdinalIgnoreCase));
                    break;

                case "lifelink.nativeOverlayBounds":
                    ApplyLifeLinkNativeOverlayBounds(root);
                    break;

                case "lifelink.recentSnapshotsPreference":
                    if (root.TryGetProperty("enabled", out var snapshotsEnabled) &&
                        (snapshotsEnabled.ValueKind == JsonValueKind.True || snapshotsEnabled.ValueKind == JsonValueKind.False))
                    {
                        _recentSnapshotsEnabled = snapshotsEnabled.GetBoolean();
                        if (!_recentSnapshotsEnabled)
                            Interlocked.Increment(ref _recentSnapshotCaptureSequence);
                    }
                    break;

                case "lifelink.openExternalBrowser":
                {
                    if (!TryGetSafeWebUri(GetString(root, "url"), out var externalTarget))
                    {
                        StatusText.Text = "LifeLink rejected that external URL. Only normal HTTP and HTTPS websites can open here.";
                        break;
                    }
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = externalTarget.AbsoluteUri,
                            UseShellExecute = true
                        });
                        StatusText.Text = "Opened " + externalTarget.Host + " in your default browser.";
                    }
                    catch (Exception ex)
                    {
                        StatusText.Text = "Could not open the system browser: " + ex.Message;
                        StartupDiagnostics.Write("Could not open an external website from LifeLink.", ex);
                    }
                    break;
                }

                case "lifelink.openWebApp":
                {
                    var bubbleWindow = root.TryGetProperty("bubbleWindow", out var bubbleValue) &&
                                       bubbleValue.ValueKind == JsonValueKind.True;
                    var openInNewPane = root.TryGetProperty("openInNewPane", out var newPaneValue) &&
                                        newPaneValue.ValueKind == JsonValueKind.True;
                    var bubbleId = GetString(root, "bubbleId");
                    var bubbleName = GetString(root, "bubbleName");
                    if (bubbleWindow || openInNewPane)
                    {
                        var targetUrl = GetString(root, "url");
                        // Do not create duplicate side-rail entries when the same
                        // Bubble link is re-requested during a refresh/re-render.
                        // Explicit user clicks still create a new pane when the
                        // source is not already represented by that Bubble.
                        var existingBubblePane = bubbleWindow && !string.IsNullOrWhiteSpace(bubbleId)
                            ? _workspacePanes.FirstOrDefault(pane =>
                                pane.IsBubbleWindow &&
                                string.Equals(pane.BubbleId, bubbleId, StringComparison.Ordinal) &&
                                (string.Equals(pane.BubbleResourceUrl, targetUrl, StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(pane.Url, targetUrl, StringComparison.OrdinalIgnoreCase)))
                            : null;
                        if (existingBubblePane is not null)
                        {
                            ActivateWorkspacePane(existingBubblePane);
                            SetAppRailVisible(true);
                            PostBubblePaneState("lifelink.bubblePaneOpened", bubbleId, targetUrl);
                            break;
                        }
                        _ = OpenWebAppAsync(
                            targetUrl,
                            GetString(root, "name"),
                            GetString(root, "returnUrl"),
                            GetString(root, "appId"),
                            createNewPane: true,
                            insertIndex: _workspacePanes.Count,
                            showAsSingleWindow: false,
                            isBubbleWindow: bubbleWindow,
                            bubbleId: bubbleWindow ? bubbleId : "",
                            bubbleName: bubbleWindow ? bubbleName : "");
                    }
                    else
                    {
                        OpenWebApp(
                            GetString(root, "url"),
                            GetString(root, "name"),
                            GetString(root, "returnUrl"),
                            GetString(root, "appId"));
                    }
                    break;
                }

                case "lifelink.openWebWorkspace":
                    _ = OpenWebWorkspaceAsync(root.Clone());
                    break;

                case "lifelink.webAppCatalog":
                    ImportWorkspaceAppCatalog(root);
                    break;

                case "lifelink.toggleBottomBar":
                    ToggleBottomBarFromHost();
                    break;

                case "lifelink.openSystemBrowser":
                    // Legacy web builds may still send this message. Keep it inside
                    // LifeLink instead of handing the user to an external browser.
                    if (TryGetSafeWebUri(GetString(root, "url"), out var inAppTarget))
                        OpenWebApp(inAppTarget.AbsoluteUri, inAppTarget.Host, LifeLinkView.Source?.AbsoluteUri ?? LifeLinkUrl);
                    else
                        SendLaunchResult(false, "LifeLink rejected that website address.");
                    break;

                case "lifelink.browserBookmark":
                    SaveBrowserBookmark(GetString(root, "url"), GetString(root, "title"));
                    break;

                case "lifelink.checkForUpdates":
                    StatusText.Text = "Checking GitHub Releases for LifeLink updates…";
                    _ = CheckForDesktopUpdatesAsync(manual: true);
                    break;

                case "lifelink.refreshDeviceInventory":
                    _ = RefreshDeviceInventoryAsync();
                    break;

                case "lifelink.refreshBrowserProfiles":
                    SendBrowserProfilesRefreshed();
                    break;

                case "lifelink.importBrowserData":
                    ImportBrowserData(root);
                    break;

                case "lifelink.importBrowserExports":
                    ImportDownloadedBrowserExports(root);
                    break;

                case "lifelink.fillWebsiteCredential":
                    _ = FillWebsiteCredentialAsync(root.Clone());
                    break;

                case "lifelink.fillWebsiteAutofill":
                    _ = FillWebsiteAutofillAsync(root.Clone());
                    break;

                case "lifelink.apiRequest":
                    _ = HandleConnectorApiRequestAsync(root.Clone());
                    break;

                case "lifelink.launchLocalApp":
                    LaunchLocalApp(GetString(root, "appId"));
                    break;

                case "lifelink.launchApp":
                    LaunchApp(root);
                    break;

                case "lifelink.openDesktopFolder":
                    OpenDesktopProgramFolder();
                    break;
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "LifeLink bridge message was rejected: " + ex.Message;
        }
    }

    private async void SendHostReady()
    {
        if (!_shellReady || LifeLinkView.CoreWebView2 is null) return;
        IReadOnlyList<BrowserProfileCard> browserProfiles;
        var initialInventoryTask = _initialDeviceInventoryTask;
        var browserProfilesTask = Task.Run(DeviceInventory.DiscoverBrowserProfiles);

        // Run both expensive discovery passes concurrently, but isolate their failures:
        // a broken local-app registry entry must not hide otherwise valid browser profiles.
        if (initialInventoryTask is not null)
        {
            try { await Task.WhenAll(browserProfilesTask, initialInventoryTask); }
            catch (Exception ex) { Debug.WriteLine("LifeLink device inventory discovery failed: " + ex.Message); }
        }
        else
        {
            try { await browserProfilesTask; }
            catch (Exception ex) { Debug.WriteLine("LifeLink browser profile discovery failed: " + ex.Message); }
        }

        try { browserProfiles = await browserProfilesTask; }
        catch
        {
            browserProfiles = Array.Empty<BrowserProfileCard>();
        }

        try
        {
            if (initialInventoryTask is not null)
                _localApps = await initialInventoryTask;
        }
        catch (Exception ex)
        {
            Debug.WriteLine("LifeLink local app discovery failed: " + ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_initialDeviceInventoryTask, initialInventoryTask))
                _initialDeviceInventoryTask = null;
        }
        if (!_shellReady || LifeLinkView.CoreWebView2 is null) return;
        var payload = JsonSerializer.Serialize(new
        {
            type = "lifelink.hostReady", version = 2, runtime = "WebView2",
            nativeWebsiteViewer = _environment is not null,
            localApps = _localApps.Select(app => new
            {
                id = app.Id, name = app.Name, category = app.Category,
                detail = app.Detail, kind = app.Kind, isPwa = app.IsPwa,
                iconDataUri = app.IconDataUri, startUrl = app.StartUrl
            }),
            browserProfiles = browserProfiles.Select(profile => new
            {
                id = profile.Id, browser = profile.Browser, profile = profile.Profile,
                account = profile.Account, email = profile.Email,
                bookmarkCount = profile.BookmarkCount, hasHistory = profile.HasHistory,
                canLaunch = profile.CanLaunch,
                adapter = profile.CanLaunch ? "native-profile" : "discovery-only"
            })
        });
        LifeLinkView.CoreWebView2.PostWebMessageAsJson(payload);
        while (_pendingWebNotificationMessages.Count > 0)
            LifeLinkView.CoreWebView2.PostWebMessageAsJson(_pendingWebNotificationMessages.Dequeue());
        NotifyBrowserExportsDetectedIfPending();
    }

    private async void SendBrowserProfilesRefreshed()
    {
        if (!_shellReady || LifeLinkView.CoreWebView2 is null) return;
        try
        {
            var profiles = await Task.Run(DeviceInventory.DiscoverBrowserProfiles);
            if (!_shellReady || LifeLinkView.CoreWebView2 is null) return;
            var payload = JsonSerializer.Serialize(new
            {
                type = "lifelink.browserProfilesRefreshed",
                browserProfiles = profiles.Select(profile => new
                {
                    id = profile.Id, browser = profile.Browser, profile = profile.Profile,
                    account = profile.Account, email = profile.Email,
                    bookmarkCount = profile.BookmarkCount, hasHistory = profile.HasHistory,
                    canLaunch = profile.CanLaunch,
                    adapter = profile.CanLaunch ? "native-profile" : "discovery-only"
                })
            });
            LifeLinkView.CoreWebView2.PostWebMessageAsJson(payload);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("LifeLink browser profile refresh failed: " + ex.Message);
            if (LifeLinkView.CoreWebView2 is not null)
                LifeLinkView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
                {
                    type = "lifelink.browserProfilesRefreshed",
                    browserProfiles = Array.Empty<object>(), error = ex.Message
                }));
        }
    }

    private void BackgroundAgent_BrowserProfilesChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => BackgroundAgent_BrowserProfilesChanged(sender, e));
            return;
        }
        SendBrowserProfilesRefreshed();
    }

    private void BackgroundAgent_DownloadedExportsChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => BackgroundAgent_DownloadedExportsChanged(sender, e));
            return;
        }
        _browserExportsChangedPending = true;
        NotifyBrowserExportsDetectedIfPending();
    }

    private void NotifyBrowserExportsDetectedIfPending()
    {
        if (!_browserExportsChangedPending || !_shellReady || LifeLinkView.CoreWebView2 is null) return;
        try
        {
            LifeLinkView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "lifelink.browserExportsDetected" }));
            _browserExportsChangedPending = false;
        }
        catch (Exception ex) { Debug.WriteLine("LifeLink export signal failed: " + ex.Message); }
    }

    private void LifeLink_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (DesktopProtocolRouter.IsSupportedLaunchUri(e.Uri))
        {
            e.Cancel = true;
            HandleProtocolLaunch(e.Uri);
            return;
        }
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var target))
        {
            e.Cancel = true;
            return;
        }

        if (IsLifeLinkShellUri(target)) return;

        e.Cancel = true;
        var currentShellUrl = LifeLinkView.Source?.AbsoluteUri ?? _returnUrl;
        Dispatcher.BeginInvoke(() => OpenWebApp(target.AbsoluteUri, target.Host, currentShellUrl),
            DispatcherPriority.Normal);
    }

    private void App_NavigationStarting(WorkspacePane pane, CoreWebView2NavigationStartingEventArgs e)
    {
        pane.FailedUrl = null;
        if (ReferenceEquals(pane, _activeWorkspacePane))
            _failedWebsiteUrl = null;

        if (DesktopProtocolRouter.IsSupportedLaunchUri(e.Uri))
        {
            e.Cancel = true;
            HandleProtocolLaunch(e.Uri);
            return;
        }
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var target))
        {
            e.Cancel = true;
            return;
        }

        if (IsLifeLinkShellUri(target))
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(() => ReturnToLifeLink(target.AbsoluteUri), DispatcherPriority.Normal);
            return;
        }

        if (!string.IsNullOrWhiteSpace(_pendingAuthCallbackUrl) &&
            string.Equals(target.AbsoluteUri, _pendingAuthCallbackUrl, StringComparison.OrdinalIgnoreCase))
        {
            if (ReferenceEquals(pane, _activeWorkspacePane))
                AddressBox.Text = target.AbsoluteUri;
            return;
        }

        if (ReferenceEquals(pane, _activeWorkspacePane))
            AddressBox.Text = target.AbsoluteUri;

        // about:blank is the safe empty document used to clear the previous
        // app view and is also a normal primitive for JavaScript-created tabs.
        if (target.AbsoluteUri.Equals("about:blank", StringComparison.OrdinalIgnoreCase) ||
            target.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
            target.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return;

        e.Cancel = true;
        if (target.Scheme is "mailto" or "tel")
            TryOpenSystemBrowser(target.AbsoluteUri);
    }

    private void ReturnToLifeLink(string? destination = null, bool preservePageReader = false)
    {
        if (!preservePageReader) SendWebsiteClosed();
        var redirectedBackToLifeLink = IsLifeLinkShellUri(destination);
        var target = redirectedBackToLifeLink ? destination! : _returnUrl;
        if (!IsLifeLinkShellUri(target)) target = LifeLinkUrl;
        AnimateAppPaneOut();
        LifeLinkView.Visibility = Visibility.Visible;
        StatusText.Text = "Returned to LifeLink";

        // Manual return preserves the live PWA document and its current view.
        // A real redirect back to LifeLink (for example an auth callback) must
        // navigate the shell so the callback route can be processed.
        if (redirectedBackToLifeLink &&
            !string.Equals(LifeLinkView.Source?.AbsoluteUri, target, StringComparison.OrdinalIgnoreCase))
            LifeLinkView.CoreWebView2.Navigate(target);
    }

    private void LaunchLocalApp(string appId)
    {
        var result = LocalAppLauncher.Launch(appId, _appDataDirectory);
        StatusText.Text = result.Message;
        SendLaunchResult(result.Success, result.Message);
    }

    private void LaunchApp(JsonElement message)
    {
        var mode = GetString(message, "mode").Trim().ToLowerInvariant();
        if (mode == "desktop")
        {
            LaunchLocalApp(GetString(message, "appId"));
            return;
        }

        if (mode == "web")
        {
            OpenWebApp(
                GetString(message, "url"),
                GetString(message, "name"),
                GetString(message, "returnUrl"),
                GetString(message, "appId"));
            return;
        }

        SendLaunchResult(false, "LifeLink received an unsupported app launch mode.");
    }

    private async Task FillWebsiteCredentialAsync(JsonElement message)
    {
        try
        {
            var core = ActiveAppCore ?? throw new InvalidOperationException(
                "Open a website in the LifeLink browser before filling a login.");
            if (!Uri.TryCreate(core.Source, UriKind.Absolute, out var current) ||
                current.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("The current page is not an HTTP(S) website.");

            var credentialUrl = GetString(message, "url");
            var username = GetString(message, "username");
            var password = GetString(message, "password");
            if (!TryGetSafeWebUri(credentialUrl, out var savedSite) ||
                !(current.Host.Equals(savedSite.Host, StringComparison.OrdinalIgnoreCase) ||
                  current.Host.EndsWith("." + savedSite.Host, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("The selected login does not match the active website.");
            if (username.Length > 1024 || password.Length > 8192 || (username.Length == 0 && password.Length == 0))
                throw new InvalidOperationException("The saved login record is empty or exceeds the allowed size.");

            var payload = JsonSerializer.Serialize(new { username, password });
            var script = """
                (data => {
                  const visible = el => !!(el.offsetWidth || el.offsetHeight || el.getClientRects().length);
                  const fields = Array.from(document.querySelectorAll('input')).filter(el => {
                    const type = (el.type || 'text').toLowerCase();
                    const autocomplete = String(el.autocomplete || '').toLowerCase();
                    return visible(el) && !el.disabled && !el.readOnly &&
                      ['text','email','tel','url','password'].includes(type) &&
                      !/one-time-code|current-password\s+otp|webauthn/i.test(autocomplete) &&
                      !/otp|one.?time|verification|captcha|search|token/i.test(
                        [el.name,el.id,el.placeholder,el.getAttribute('aria-label')].join(' '));
                  });
                  const pass = fields.find(el => (el.type || '').toLowerCase() === 'password');
                  const usernameFields = fields.filter(el => el !== pass);
                  const semantic = el => [
                    el.name,el.id,el.autocomplete,el.placeholder,
                    el.getAttribute('aria-label'),el.getAttribute('data-testid')
                  ].join(' ').toLowerCase();
                  const user = usernameFields.find(el => /(^|\s)username(\s|$)|user.?name|login.?id|identifier|email.?address|(^|\s)email(\s|$)/i.test(semantic(el))) ||
                    usernameFields.find(el => (el.type || '').toLowerCase() === 'email') ||
                    (usernameFields.length === 1 ? usernameFields[0] :
                      usernameFields.find(el => ['text','tel'].includes((el.type || '').toLowerCase())));
                  const set = (el,value) => {
                    if (!el || !value) return false;
                    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value')?.set;
                    if (setter) setter.call(el,value); else el.value=value;
                    el.dispatchEvent(new Event('input',{bubbles:true,composed:true}));
                    el.dispatchEvent(new Event('change',{bubbles:true}));
                    return true;
                  };
                  const usernameFilled = set(user,data.username);
                  const passwordFilled = set(pass,data.password);
                  return {
                    filled: usernameFilled || passwordFilled,
                    username: usernameFilled,
                    password: passwordFilled,
                    reason: (!usernameFilled && !passwordFilled)
                      ? 'No visible username or password field was found on this page.'
                      : (!passwordFilled && data.password)
                        ? 'The password field is not visible yet. This may be a multi-step sign-in; continue to the password step and choose Fill login again.'
                        : ''
                  };
                })
                """ + "(" + payload + ");";
            var result = await core.ExecuteScriptAsync(script);
            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                type = "lifelink.websiteCredentialFilled",
                result
            }));
        }
        catch (Exception ex)
        {
            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                type = "lifelink.websiteCredentialFilled",
                error = ex.Message
            }));
        }
    }

    private async Task FillWebsiteAutofillAsync(JsonElement message)
    {
        try
        {
            var core = ActiveAppCore ?? throw new InvalidOperationException(
                "Open a website in the LifeLink browser before using personal autofill.");
            if (!Uri.TryCreate(core.Source, UriKind.Absolute, out var current) ||
                current.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("The current page is not an HTTP(S) website.");
            if (!message.TryGetProperty("fields", out var input) || input.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("No personal autofill fields were supplied.");

            var allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                "given-name", "additional-name", "family-name", "name", "email", "tel",
                "organization", "address-line1", "address-line2", "address-level2",
                "address-level1", "postal-code", "country-name"
            };
            var fields = input.EnumerateArray().Take(60)
                .Where(item => item.ValueKind == JsonValueKind.Object)
                .Select(item => new { Field = GetString(item, "field").Trim().ToLowerInvariant(), Value = GetString(item, "value") })
                .Where(item => allowed.Contains(item.Field) && item.Value.Length > 0 && item.Value.Length <= 4000)
                .GroupBy(item => item.Field, StringComparer.Ordinal)
                .Select(group => group.First())
                .ToArray();
            if (fields.Length == 0)
                throw new InvalidOperationException("The selected profile contains no supported personal details.");

            var payload = JsonSerializer.Serialize(fields.Select(item => new { field = item.Field, value = item.Value }));
            var script = """
                (data => {
                  const visible = el => !!(el.offsetWidth || el.offsetHeight || el.getClientRects().length);
                  const normalise = value => String(value || '').toLowerCase()
                    .normalize('NFKD').replace(/[\u0300-\u036f]/g,'').replace(/[^a-z0-9]+/g,' ').trim();
                  const patterns = {
                    'given-name': /\b(first name|given name|forename)\b/i,
                    'additional-name': /\b(middle name|additional name|middle initial)\b/i,
                    'family-name': /\b(last name|family name|surname)\b/i,
                    'name': /(^| )(name|full name|your name|customer name|recipient name)( |$)/i,
                    'email': /\b(e mail|email address|email)\b/i,
                    'tel': /\b(phone|telephone|mobile|cell phone|phone number)\b/i,
                    'organization': /\b(company|organisation|organization|employer|business name)\b/i,
                    'address-line1': /\b(street address|address line 1|address1|street|address)\b/i,
                    'address-line2': /\b(address line 2|address2|apartment|suite|unit|floor)\b/i,
                    'address-level2': /\b(city|town|locality|suburb)\b/i,
                    'address-level1': /\b(state|province|region)\b/i,
                    'postal-code': /\b(postal code|postcode|zip code|zip)\b/i,
                    'country-name': /\b(country|country name)\b/i
                  };
                  const blocked = /password|one.?time|verification|captcha|security.?code|access.?token|search|credit.?card|card.?number|cvv|cvc/i;
                  const candidates = Array.from(document.querySelectorAll('input,textarea,select')).filter(el => {
                    if (!visible(el) || el.disabled || el.readOnly) return false;
                    if (el.tagName === 'INPUT' && ['password','hidden','submit','button','checkbox','radio','file','image','reset'].includes((el.type || '').toLowerCase())) return false;
                    const autocomplete = String(el.autocomplete || '').toLowerCase();
                    const hints = [el.name,el.id,autocomplete,el.placeholder,el.getAttribute('aria-label'),
                      el.getAttribute('data-testid'),el.getAttribute('data-qa'),
                      Array.from(el.labels || []).map(label => label.textContent || '').join(' ')]
                      .filter(Boolean).join(' ').toLowerCase();
                    return !blocked.test(autocomplete + ' ' + hints);
                  });
                  const hintsFor = el => normalise([
                    el.name,el.id,el.autocomplete,el.placeholder,el.getAttribute('aria-label'),
                    el.getAttribute('data-testid'),el.getAttribute('data-qa'),
                    Array.from(el.labels || []).map(label => label.textContent || '').join(' ')
                  ].filter(Boolean).join(' '));
                  const matches = (el, field) => {
                    const tokens = String(el.autocomplete || '').toLowerCase().split(/\s+/);
                    if (tokens.includes(field)) return true;
                    const hints = hintsFor(el);
                    if (field === 'name' && /\b(first|given|middle|last|family|surname|user)\b/.test(hints)) return false;
                    if (field === 'address-line1' && /\b(address line 2|address2|apartment|suite|unit|floor)\b/.test(hints)) return false;
                    if (field === 'address-line2' && /\b(address line 1|address1|street address)\b/.test(hints)) return false;
                    return !!patterns[field] && patterns[field].test(hints);
                  };
                  const setValue = (target, value) => {
                    let finalValue = value;
                    if (target.tagName === 'SELECT') {
                      const wanted = normalise(value);
                      const option = Array.from(target.options).find(item => normalise(item.value) === wanted || normalise(item.textContent) === wanted);
                      if (!option) return false;
                      finalValue = option.value;
                    }
                    const proto = target.tagName === 'TEXTAREA' ? HTMLTextAreaElement.prototype :
                      target.tagName === 'SELECT' ? HTMLSelectElement.prototype : HTMLInputElement.prototype;
                    const setter = Object.getOwnPropertyDescriptor(proto,'value')?.set;
                    if (setter) setter.call(target,finalValue); else target.value = finalValue;
                    target.dispatchEvent(new Event('input',{bubbles:true,composed:true}));
                    target.dispatchEvent(new Event('change',{bubbles:true,composed:true}));
                    return true;
                  };
                  let filled = 0, matchedFields = 0;
                  const changed = new Set();
                  for (const item of data) {
                    const targets = candidates.filter(el => !changed.has(el) && matches(el,item.field));
                    if (targets.length) matchedFields++;
                    for (const target of targets) {
                      if (setValue(target,item.value)) { filled++; changed.add(target); }
                    }
                  }
                  // Deliberately do not submit, click, navigate, or synthesize Enter.
                  return {filled,matchedFields,available:data.length};
                })
                """ + "(" + payload + ");";
            var result = await core.ExecuteScriptAsync(script);
            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                type = "lifelink.websiteAutofillFilled", result
            }));
        }
        catch (Exception ex)
        {
            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                type = "lifelink.websiteAutofillFilled", error = ex.Message
            }));
        }
    }

    private async void ImportBrowserData(JsonElement message)
    {
        var requestId = GetString(message, "requestId");
        var silent = message.TryGetProperty("silent", out var sf) && sf.ValueKind == JsonValueKind.True;
        var refresh = message.TryGetProperty("refresh", out var rf) && rf.ValueKind == JsonValueKind.True;
        try
        {
            var ids = new List<string>();
            if (message.TryGetProperty("profileIds", out var profileIds) && profileIds.ValueKind == JsonValueKind.Array)
                foreach (var item in profileIds.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } id) ids.Add(id);
            var includeProtectedData =
                (message.TryGetProperty("includeProtectedData", out var protectedData) && protectedData.ValueKind == JsonValueKind.True) ||
                (message.TryGetProperty("includeHistory", out var legacyHistory) && legacyHistory.ValueKind == JsonValueKind.True);
            var result = await Task.Run(() => DeviceInventory.ImportBrowserData(ids, includeProtectedData));
            SendBrowserImportResult(requestId, result, silent, refresh);
        }
        catch (Exception ex)
        {
            SendBrowserImportFailure(requestId, ex);
            StatusText.Text = "Browser import failed: " + ex.Message;
        }
    }

    private async void ImportDownloadedBrowserExports(JsonElement message)
    {
        var requestId = GetString(message, "requestId");
        try
        {
            var result = await Task.Run(DeviceInventory.ImportDownloadedExports);
            SendBrowserImportResult(requestId, result, silent: true, refresh: false);
        }
        catch (Exception ex)
        {
            SendBrowserImportFailure(requestId, ex);
            Debug.WriteLine("LifeLink Downloads import failed: " + ex.Message);
        }
    }

    private void SendBrowserImportResult(string requestId, BrowserDataImportResult result, bool silent, bool refresh)
    {
        if (LifeLinkView.CoreWebView2 is null) return;
        var payload = JsonSerializer.Serialize(new
        {
            type = "lifelink.browserImportResult", requestId, silent, refresh,
            profilesRead = result.ProfilesRead,
            items = result.Items.Select(item => new
            {
                title = item.Title, url = item.Url, folder = item.Folder, browser = item.Browser,
                profile = item.Profile, kind = item.Kind, id = item.Id, updatedAt = item.UpdatedAt,
                notes = item.Notes, lastVisitedAt = item.LastVisitedAt, username = item.Username,
                password = item.Password, domain = item.Domain, name = item.Name, value = item.Value,
                field = item.Field, profileId = item.ProfileId, profileName = item.ProfileName,
                holder = item.Holder, lastFour = item.LastFour, expiryMonth = item.ExpiryMonth,
                expiryYear = item.ExpiryYear, cardNumber = item.CardNumber, path = item.CookiePath,
                secure = item.Secure, httpOnly = item.HttpOnly, hostOnly = item.HostOnly,
                session = item.Session, sameSite = item.SameSite, expirationDate = item.ExpirationDate
            }),
            warnings = result.Warnings
        }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        LifeLinkView.CoreWebView2.PostWebMessageAsJson(payload);
        StatusText.Text = "Read " + result.Items.Count + " browser data record(s) across " + result.ProfilesRead + " browser profile(s)";
    }

    private void SendBrowserImportFailure(string requestId, Exception ex)
    {
        LifeLinkView.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new
        {
            type = "lifelink.browserImportResult", requestId, profilesRead = 0,
            items = Array.Empty<object>(), warnings = new[] { "Browser import failed: " + ex.Message }
        }));
    }

    private async Task HandleConnectorApiRequestAsync(JsonElement message)
    {
        var requestId = GetString(message, "requestId");
        try
        {
            if (string.IsNullOrWhiteSpace(requestId) || requestId.Length > 80 ||
                !requestId.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_' || ch == '-'))
                throw new InvalidOperationException("The connector request identifier is invalid.");

            var baseText = GetString(message, "baseUrl");
            var targetText = GetString(message, "url");
            if (!Uri.TryCreate(baseText, UriKind.Absolute, out var baseUri) ||
                !Uri.TryCreate(targetText, UriKind.Absolute, out var targetUri) ||
                baseUri.Scheme != Uri.UriSchemeHttps ||
                targetUri.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(baseUri.UserInfo) ||
                !string.IsNullOrEmpty(targetUri.UserInfo) ||
                !string.IsNullOrEmpty(baseUri.Query) ||
                !string.IsNullOrEmpty(baseUri.Fragment) ||
                !string.IsNullOrEmpty(targetUri.Fragment) ||
                !string.Equals(baseUri.GetLeftPart(UriPartial.Authority),
                    targetUri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Connector requests must use HTTPS and remain on the configured API origin.");

            var methodText = GetString(message, "method").ToUpperInvariant();
            if (methodText is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE"))
                throw new InvalidOperationException("The connector HTTP method is not permitted.");

            var body = GetString(message, "body");
            if (body.Length > 1_000_000)
                throw new InvalidOperationException("The connector request body exceeds the 1 MB limit.");
            if (methodText == "GET" && body.Length > 0)
                throw new InvalidOperationException("GET requests cannot include a request body.");

            using var request = new HttpRequestMessage(new HttpMethod(methodText), targetUri);
            if (body.Length > 0)
                request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));

            if (message.TryGetProperty("headers", out var headers) &&
                headers.ValueKind == JsonValueKind.Object)
            {
                foreach (var header in headers.EnumerateObject().Take(40))
                {
                    var name = header.Name;
                    var value = header.Value.ValueKind == JsonValueKind.String
                        ? header.Value.GetString() ?? ""
                        : "";
                    if (string.IsNullOrWhiteSpace(name) || name.Length > 100 ||
                        value.Length > 8_000 || value.Contains((char)13) || value.Contains((char)10) ||
                        !name.All(ch => char.IsAsciiLetterOrDigit(ch) || "!#$%&'*+-.^_|~".Contains(ch)) ||
                        name.Equals("Cookie", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Origin", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Referer", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Connection", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("Sec-", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("TE", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Trailer", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("A connector request header is invalid or not allowed.");

                    if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                    {
                        request.Content ??= new ByteArrayContent(Array.Empty<byte>());
                        if (!request.Content.Headers.TryAddWithoutValidation(name, value))
                            throw new InvalidOperationException("The connector Content-Type header is invalid.");
                    }
                    else if (!request.Headers.TryAddWithoutValidation(name, value))
                    {
                        throw new InvalidOperationException("The connector request header '" + name + "' is not supported.");
                    }
                }
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var response = await ConnectorHttpClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var responseBody = await ReadConnectorResponseAsync(
                await response.Content.ReadAsStreamAsync(timeout.Token), 2_000_000, timeout.Token);
            var payload = JsonSerializer.Serialize(new
            {
                type = "lifelink.apiResult",
                requestId,
                ok = response.IsSuccessStatusCode,
                status = (int)response.StatusCode,
                contentType = response.Content.Headers.ContentType?.ToString() ?? "",
                body = responseBody
            });
            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(payload);
        }
        catch (Exception ex)
        {
            var payload = JsonSerializer.Serialize(new
            {
                type = "lifelink.apiResult",
                requestId,
                ok = false,
                status = 0,
                contentType = "",
                body = "",
                error = ex is OperationCanceledException ? "The connector request timed out." : ex.Message
            });
            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(payload);
        }
    }

    private static async Task<string> ReadConnectorResponseAsync(
        Stream stream, int maximumBytes, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[16_384];
        var truncated = false;
        while (true)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
            if (count <= 0) break;
            var remaining = maximumBytes - (int)output.Length;
            if (count > remaining)
            {
                if (remaining > 0) output.Write(buffer, 0, remaining);
                truncated = true;
                break;
            }
            output.Write(buffer, 0, count);
        }

        var value = Encoding.UTF8.GetString(output.ToArray());
        return truncated ? value + "\n[LifeLink truncated the API response at 2 MB.]" : value;
    }

    private void SendWebsiteClosed()
    {
        if (!_shellReady || LifeLinkView.CoreWebView2 is null) return;
        var payload = JsonSerializer.Serialize(new { type = "lifelink.websiteClosed" });
        LifeLinkView.CoreWebView2.PostWebMessageAsJson(payload);
    }

    private void SendWebsiteNavigation(string url, bool succeeded, string title)
    {
        if (!_shellReady || LifeLinkView.CoreWebView2 is null) return;
        var payload = JsonSerializer.Serialize(new
        {
            type = "lifelink.websiteNavigation",
            url,
            title,
            succeeded
        });
        LifeLinkView.CoreWebView2.PostWebMessageAsJson(payload);
    }

    private async Task SendRecentWebsiteSnapshotAsync(CoreWebView2 core, string sourceUrl, string title)
    {
        if (!_recentSnapshotsEnabled || !_shellReady || LifeLinkView.CoreWebView2 is null ||
            !TryGetSafeWebUri(sourceUrl, out _))
            return;

        var sequence = Interlocked.Increment(ref _recentSnapshotCaptureSequence);
        try
        {
            // Wait for page layout and paint to settle. A newer navigation or a
            // Settings opt-out invalidates the capture before pixels are sent.
            await Task.Delay(450);
            if (!_recentSnapshotsEnabled || sequence != Volatile.Read(ref _recentSnapshotCaptureSequence) ||
                !Uri.TryCreate(core.Source, UriKind.Absolute, out var current) ||
                !string.Equals(current.AbsoluteUri, sourceUrl, StringComparison.OrdinalIgnoreCase))
                return;

            using var stream = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, stream);
            if (stream.Length == 0 || stream.Length > 2_500_000) return;

            var payload = JsonSerializer.Serialize(new
            {
                type = "lifelink.recentWebsiteSnapshot",
                url = current.AbsoluteUri,
                title = string.IsNullOrWhiteSpace(title) ? current.Host : title,
                capturedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                snapshotId = Guid.NewGuid().ToString("N"),
                imageJpegBase64 = Convert.ToBase64String(stream.ToArray())
            });
            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(payload);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not capture a local LifeLink Recents preview.", ex);
        }
    }

    private void SendLaunchResult(bool success, string message)
    {
        if (!_shellReady || LifeLinkView.CoreWebView2 is null) return;
        var payload = JsonSerializer.Serialize(new
        {
            type = "lifelink.launchResult",
            success,
            message
        });
        LifeLinkView.CoreWebView2.PostWebMessageAsJson(payload);
    }

    private async void HandlePopupRequest(WorkspacePane pane, CoreWebView2NewWindowRequestedEventArgs args)
    {
        // Keep each popup in the LifeLink workspace. WebView2 requires a distinct,
        // initialized CoreWebView2 for script-created about:blank windows so the
        // opener relationship and the popup's later document.write/location changes
        // remain inside the browser runtime instead of becoming an untracked window.
        var deferral = args.GetDeferral();
        try
        {
            args.Handled = true;
            if (string.Equals(args.Uri, "about:blank", StringComparison.OrdinalIgnoreCase))
            {
                // Keep script-created popup documents inside the LifeLink window.
                // WebView2 requires a distinct initialized surface for about:blank
                // so the opener relationship and later document.write/navigation work.
                if (_workspacePanes.Count >= MaxWorkspacePanes)
                {
                    if (ReferenceEquals(pane, _activeWorkspacePane))
                        StatusText.Text = "This workspace already has sixteen windows. Close one before opening this popup.";
                    return;
                }

                var popupPane = await CreateWorkspacePaneAsync(
                    "popup:" + Guid.NewGuid().ToString("N"),
                    "Popup",
                    "about:blank",
                    _workspacePanes.Count,
                    usePrimaryView: false);
                popupPane.IsBubbleWindow = pane.IsBubbleWindow;
                popupPane.BubbleId = pane.IsBubbleWindow ? pane.BubbleId : "";
                popupPane.BubbleName = pane.IsBubbleWindow ? pane.BubbleName : "";
                var popupCore = popupPane.View.CoreWebView2
                    ?? throw new InvalidOperationException("The popup browser surface did not initialise.");
                args.NewWindow = popupCore;
                ActivateWorkspacePane(popupPane);
                StatusText.Text = "Opened popup in the current LifeLink window.";
                return;
            }

            if (TryGetSafeWebUri(args.Uri, out var target))
            {
                if (_workspacePanes.Count >= MaxWorkspacePanes)
                {
                    if (ReferenceEquals(pane, _activeWorkspacePane))
                        StatusText.Text = "This workspace already has sixteen windows. Close one before opening this popup.";
                    return;
                }

                // A website's target=_blank/window.open request gets its own
                // independently managed WebView2 pane, not a navigation that
                // replaces the page the user was working in.
                var popupPane = await CreateWorkspacePaneAsync(
                    "popup:" + Guid.NewGuid().ToString("N"),
                    target.Host,
                    target.AbsoluteUri,
                    _workspacePanes.Count,
                    usePrimaryView: false);
                popupPane.IsBubbleWindow = pane.IsBubbleWindow;
                popupPane.BubbleId = pane.IsBubbleWindow ? pane.BubbleId : "";
                popupPane.BubbleName = pane.IsBubbleWindow ? pane.BubbleName : "";
                var popupCore = popupPane.View.CoreWebView2
                    ?? throw new InvalidOperationException("The popup browser surface did not initialise.");
                args.NewWindow = popupCore;
                ActivateWorkspacePane(popupPane);
                StatusText.Text = "Opened link in a new LifeLink browser window.";
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not open a website popup in the LifeLink workspace.", ex);
            if (ReferenceEquals(pane, _activeWorkspacePane))
                StatusText.Text = "The website popup could not be opened: " + ex.Message;
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void PostWebNotificationMessage(object message)
    {
        var payload = JsonSerializer.Serialize(message);
        if (!_shellReady || LifeLinkView.CoreWebView2 is null)
        {
            if (_pendingWebNotificationMessages.Count >= 100)
                _pendingWebNotificationMessages.Dequeue();
            _pendingWebNotificationMessages.Enqueue(payload);
            return;
        }

        try { LifeLinkView.CoreWebView2.PostWebMessageAsJson(payload); }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not forward a WebView2 notification to the LifeLink notification centre.", ex);
        }
    }

    private void HandleWebNotificationReceived(
        CoreWebView2NotificationReceivedEventArgs args,
        WorkspacePane? pane)
    {
        var notification = args.Notification;
        // LifeLink already owns and displays its own notifications in the shell.
        // Suppress its legacy Notification() popups to avoid a duplicate OS alert.
        if (IsLifeLinkShellOrigin(args.SenderOrigin))
        {
            args.Handled = true;
            try { notification.ReportShown(); notification.ReportClosed(); }
            catch (Exception ex) { StartupDiagnostics.Write("Could not acknowledge an internal LifeLink notification.", ex); }
            return;
        }

        args.Handled = true;
        var id = Guid.NewGuid().ToString("N");
        var origin = args.SenderOrigin ?? "";
        var pageUrl = pane?.View.CoreWebView2?.Source ?? origin;
        if (!TryGetSafeWebUri(pageUrl, out _)) pageUrl = origin;
        var pending = new PendingWebNotification { Notification = notification, Pane = pane, Origin = origin, PageUrl = pageUrl };
        _pendingWebNotifications[id] = pending;

        // Keep native notification objects bounded; LifeLink's persisted notification
        // record remains available even after the WebView2 callback is retired.
        while (_pendingWebNotifications.Count > 100)
        {
            var oldest = _pendingWebNotifications.First();
            _pendingWebNotifications.Remove(oldest.Key);
            PostWebNotificationMessage(new { type = "lifelink.webNotificationDetached", id = oldest.Key });
            try { oldest.Value.Notification.ReportClosed(); } catch { }
        }

        notification.CloseRequested += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_pendingWebNotifications.Remove(id)) return;
            PostWebNotificationMessage(new { type = "lifelink.webNotificationClosed", id });
        }));

        PostWebNotificationMessage(new
        {
            type = "lifelink.webNotification",
            id,
            origin,
            url = pageUrl,
            paneId = pane?.Id ?? "",
            title = notification.Title ?? "",
            body = notification.Body ?? "",
            tag = notification.Tag ?? "",
            timestamp = notification.Timestamp > DateTime.MinValue
                ? new DateTimeOffset(notification.Timestamp.ToUniversalTime()).ToUnixTimeMilliseconds()
                : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            requiresInteraction = notification.RequiresInteraction,
            silent = notification.IsSilent
        });

        try { notification.ReportShown(); }
        catch (Exception ex)
        {
            _pendingWebNotifications.Remove(id);
            PostWebNotificationMessage(new { type = "lifelink.webNotificationDetached", id });
            StartupDiagnostics.Write("Could not acknowledge a WebView2 notification as displayed.", ex);
        }
    }

    private void PostBubblePaneState(string type, string bubbleId, string url)
    {
        if (string.IsNullOrWhiteSpace(bubbleId) || !TryGetSafeWebUri(url, out var safeUrl) ||
            LifeLinkView.CoreWebView2 is null)
            return;

        try
        {
            LifeLinkView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                type,
                bubbleId,
                url = safeUrl.AbsoluteUri
            }));
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not reconcile a Task Bubble WebView2 pane with the LifeLink UI.", ex);
        }
    }

    private void CloseWebNotificationsForPane(WorkspacePane pane)
    {
        foreach (var entry in _pendingWebNotifications
            .Where(item => ReferenceEquals(item.Value.Pane, pane))
            .ToArray())
        {
            _pendingWebNotifications.Remove(entry.Key);
            PostWebNotificationMessage(new { type = "lifelink.webNotificationDetached", id = entry.Key });
            try { entry.Value.Notification.ReportClosed(); }
            catch (Exception ex)
            {
                StartupDiagnostics.Write("Could not close a website notification when its WebView2 pane closed.", ex);
            }
        }
    }

    private void HandleWebNotificationAction(JsonElement message)
    {
        var id = GetString(message, "id");
        var action = GetString(message, "action");
        if (string.IsNullOrWhiteSpace(id) || !_pendingWebNotifications.Remove(id, out var pending))
            return;

        try
        {
            if (string.Equals(action, "click", StringComparison.OrdinalIgnoreCase))
                pending.Notification.ReportClicked();
            pending.Notification.ReportClosed();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not report a WebView2 notification interaction.", ex);
        }

        if (string.Equals(action, "click", StringComparison.OrdinalIgnoreCase))
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Show();
            Activate();
            if (pending.Pane is not null && _workspacePanes.Contains(pending.Pane))
                ActivateWorkspacePane(pending.Pane);
            else if (TryGetSafeWebUri(pending.PageUrl, out var target))
                OpenWebApp(target.AbsoluteUri, target.Host, LifeLinkUrl);
        }
    }

    private void App_PermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        var host = Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) ? uri.Host : "this website";
        var choice = MessageBox.Show(
            host + " is requesting " + e.PermissionKind + ".\n\nAllow this permission for this request?",
            "Website permission",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        e.State = choice == MessageBoxResult.Yes
            ? CoreWebView2PermissionState.Allow
            : CoreWebView2PermissionState.Deny;
        e.Handled = true;
    }

    private void OpenDesktopProgramFolder()
    {
        try
        {
            var executable = Environment.ProcessPath ?? AppContext.BaseDirectory;
            var arguments = executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? "/select,\"" + executable + "\""
                : "\"" + AppContext.BaseDirectory + "\"";
            Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true });
            StatusText.Text = "Opened the LifeLink program folder";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not open the program folder: " + ex.Message;
        }
    }


    private void ApplyViewerTheme(bool dark)
    {
        if (_lastViewerThemeDark == dark) return;
        _lastViewerThemeDark = dark;
        var edgeColor = dark ? Color.FromArgb(52, 255, 255, 255) : Colors.White;
        var foregroundColor = dark ? Color.FromRgb(245, 245, 247) : Color.FromRgb(32, 41, 56);
        var mutedColor = dark ? Color.FromRgb(161, 169, 183) : Color.FromRgb(100, 116, 139);
        var surfaceColor = dark ? Color.FromArgb(244, 24, 26, 31) : Color.FromArgb(244, 255, 255, 255);
        var innerColor = dark ? Color.FromArgb(232, 37, 40, 47) : Color.FromArgb(232, 248, 250, 253);
        var panelColor = dark ? Color.FromArgb(234, 20, 22, 27) : Color.FromArgb(221, 242, 245, 250);
        var panelBackdropColor = dark ? Color.FromArgb(206, 28, 31, 38) : Color.FromArgb(191, 234, 240, 248);
        var homeBackdropColor = dark ? Color.FromArgb(210, 29, 32, 39) : Color.FromArgb(200, 245, 247, 250);
        var edge = new SolidColorBrush(edgeColor);
        var foreground = new SolidColorBrush(foregroundColor);
        var muted = new SolidColorBrush(mutedColor);
        var surface = new SolidColorBrush(surfaceColor);
        var inner = new SolidColorBrush(innerColor);
        var panel = new SolidColorBrush(panelColor);
        var panelBackdrop = new SolidColorBrush(panelBackdropColor);
        var homeBackdrop = new SolidColorBrush(homeBackdropColor);
        Background = new SolidColorBrush(dark ? Color.FromRgb(9, 10, 13) : Color.FromRgb(238, 243, 251));
        AppPane.Background = new SolidColorBrush(dark ? Color.FromRgb(13, 14, 18) : Colors.White);
        AppPane.BorderBrush = Brushes.Transparent;
        AppPane.BorderThickness = new Thickness(0);
        AppToolbar.BorderBrush = edge;
        AppToolbar.Background = surface;
        AppToolbarBackdrop.Background = panelBackdrop;
        CloseAppButton.BorderBrush = edge;
        CloseAppButton.Background = surface;
        CloseAppButton.Foreground = foreground;
        AddressBox.Background = inner;
        AddressBox.Foreground = foreground;
        AddressBox.CaretBrush = foreground;
        AddressBox.BorderBrush = edge;
        AppDockPanel.Background = panel;
        AppDockPanel.BorderBrush = edge;
        AppDockBackdrop.Background = panelBackdrop;
        AppDockTitle.Foreground = foreground;
        AppDockSubtitle.Foreground = muted;
        AppDockCloseButton.Background = inner;
        AppDockCloseButton.BorderBrush = edge;
        AppDockCloseButton.Foreground = foreground;
        AppRailPanel.Background = panel;
        AppRailPanel.BorderBrush = edge;
        AppRailBackdrop.Background = panelBackdrop;
        AppRailTitle.Foreground = foreground;
        AppRailSubtitle.Foreground = muted;
        AppHomeBar.Background = panel;
        AppHomeBar.BorderBrush = edge;
        AppHomeBackdrop.Background = homeBackdrop;
        AppHomeBrand.Foreground = foreground;
        ToggleBottomBarButton.Background = inner;
        ToggleBottomBarButton.BorderBrush = edge;
        ToggleBottomBarButton.Foreground = foreground;
        ToggleBottomBarEyeIcon.Stroke = foreground;
        ToggleBottomBarEyePupil.Stroke = foreground;
        ToggleBottomBarEyeSlash.Stroke = foreground;
        AppHomeReturnButton.Background = inner;
        AppHomeReturnButton.BorderBrush = edge;
        AppHomeReturnButton.Foreground = foreground;
        AppBottomBar.Background = panel;
        AppBottomBar.BorderBrush = edge;
        AppBottomBackdrop.Background = homeBackdrop;
        var workspaceSurface = new SolidColorBrush(dark ? Color.FromRgb(13, 14, 18) : Colors.White);
        foreach (var pane in _workspacePanes)
            pane.Frame.Background = workspaceSurface;
        var workspaceDivider = new SolidColorBrush(dark ? Color.FromRgb(55, 62, 74) : Color.FromRgb(205, 216, 232));
        foreach (var splitter in BrowserWorkspaceGrid.Children.OfType<GridSplitter>())
            splitter.Background = workspaceDivider;
        BottomBarAppsButton.Foreground = foreground;
        BottomBarHideButton.Foreground = foreground;
        foreach (var button in new[]
        {
            BackButton, ForwardButton, RefreshButton, AppDockLauncherButton,
            FillLoginButton, ProxyButton, BookmarkButton
        })
        {
            button.Background = inner;
            button.Foreground = foreground;
            button.BorderBrush = edge;
        }
        // Rebuild dynamic cards with the same palette as the surrounding chrome.
        RefreshAppRail();
        RefreshAppDock();
    }

    private void UpdateNavigationButtons()
    {
        if (ActiveAppCore is not { } core) return;
        BackButton.IsEnabled = core.CanGoBack ||
            AppOverlayCanvas.Visibility == Visibility.Visible;
        ForwardButton.IsEnabled = core.CanGoForward;
        RefreshButton.IsEnabled = true;
    }

    private void SetToolbarVisible(bool visible)
    {
        // MouseMove can fire dozens of times per second. Only start a new
        // animation when the visibility state actually changes.
        if (_toolbarVisible == visible)
        {
            if (visible && AppToolbar.IsMouseOver)
                _toolbarHideTimer.Stop();
            return;
        }

        _toolbarVisible = visible;
        if (visible) _toolbarHideTimer.Stop();

        var transform = AppToolbar.RenderTransform as TranslateTransform;
        if (transform is null)
        {
            transform = new TranslateTransform(0, -58);
            AppToolbar.RenderTransform = transform;
        }

        transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation
        {
            To = visible ? 0 : -58,
            Duration = LifeLinkMotion.Normal,
            EasingFunction = LifeLinkMotion.Easing(visible)
        });

        if (visible && !AppToolbar.IsMouseOver)
        {
            _toolbarHideTimer.Stop();
            _toolbarHideTimer.Start();
        }
    }

    private void AppPane_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (AppPane.Visibility != Visibility.Visible) return;
        if (e.GetPosition(AppPane).Y <= 30) SetToolbarVisible(true);
        else if (!AppToolbar.IsMouseOver && !_toolbarHideTimer.IsEnabled) _toolbarHideTimer.Start();
    }

    private void AppToolbar_MouseEnter(object sender, MouseEventArgs e)
    {
        _toolbarHideTimer.Stop();
        SetToolbarVisible(true);
    }

    private void AppToolbar_MouseLeave(object sender, MouseEventArgs e)
    {
        _toolbarHideTimer.Stop();
        _toolbarHideTimer.Start();
    }


    private void SaveBrowserBookmark(string rawUrl, string title)
    {
        if (!TryGetSafeWebUri(rawUrl, out var target))
        {
            StatusText.Text = "Only HTTP and HTTPS websites can be bookmarked.";
            return;
        }

        if (LifeLinkView.CoreWebView2 is null) return;
        LifeLinkView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
        {
            type = "lifelink.websiteBookmark",
            url = target.AbsoluteUri,
            title = string.IsNullOrWhiteSpace(title) ? target.Host : title.Trim()[..Math.Min(title.Trim().Length, 220)],
            savedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        }));
        StatusText.Text = "Saved website to the LifeLink Browser Data Library";
    }

    private void Bookmark_Click(object sender, RoutedEventArgs e)
    {
        var core = ActiveAppCore;
        if (core is null || !TryGetSafeWebUri(core.Source, out var current))
        {
            StatusText.Text = "Open a website before saving a bookmark.";
            return;
        }
        SaveBrowserBookmark(current.AbsoluteUri, core.DocumentTitle);
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveAppCore?.CanGoBack == true)
        {
            ActiveAppCore!.GoBack();
            return;
        }

        // The LifeLink search/results/workspace page is the first history entry
        // outside the dedicated WebView2 surface. Back returns there when the
        // embedded website has no earlier navigation entry.
        if (AppOverlayCanvas.Visibility == Visibility.Visible)
            ReturnToLifeLink();
        UpdateNavigationButtons();
    }

    private void Forward_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveAppCore?.CanGoForward == true) ActiveAppCore.GoForward();
        UpdateNavigationButtons();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => ActiveAppCore?.Reload();

    private void Proxy_Click(object sender, RoutedEventArgs e)
    {
        var websiteUrl = _activeWorkspacePane?.FailedUrl ?? _failedWebsiteUrl;
        if (string.IsNullOrWhiteSpace(websiteUrl) &&
            Uri.TryCreate(ActiveAppCore?.Source, UriKind.Absolute, out var current) &&
            current.Scheme is "http" or "https")
            websiteUrl = current.AbsoluteUri;

        if (string.IsNullOrWhiteSpace(websiteUrl))
        {
            StatusText.Text = "There is no website address available to send to CroxyProxy.";
            return;
        }

        try
        {
            Clipboard.SetText(websiteUrl);
            ActiveAppCore?.Navigate("https://www.croxyproxy.com/");

            StatusText.Text = "Website address copied. CroxyProxy opened — paste the address into its input.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not copy the website address: " + ex.Message;
        }
    }

    private async void FillLogin_Click(object sender, RoutedEventArgs e)
    {
        var shell = LifeLinkView.CoreWebView2;
        var website = ActiveAppCore;
        if (!_shellReady || shell is null)
        {
            StatusText.Text = "LifeLink workspace is not ready for vault autofill";
            return;
        }
        if (website is null || !Uri.TryCreate(website.Source, UriKind.Absolute, out var current) ||
            current.Scheme is not ("http" or "https"))
        {
            StatusText.Text = "Open a website in the LifeLink viewer before using Fill.";
            return;
        }

        try
        {
            // Keep the live website WebView2 visible and alive. The passphrase
            // prompt is a native owned dialog placed above this window; no
            // switching surfaces or WebView2 teardown is involved.
            Activate();
            Topmost = true;
            Topmost = false;

            if (!await UnlockBrowserVaultAboveWorkspaceAsync(shell))
            {
                StatusText.Text = "Login fill cancelled · the website remains open.";
                return;
            }

            var url = JsonSerializer.Serialize(current.AbsoluteUri);
            var script =
                "(async()=>{" +
                "try{" +
                "if(typeof lifeLinkBrowserVaultFillWebsiteLogin!=='function')throw new Error('LifeLink Browser Vault login-fill is unavailable.');" +
                "await lifeLinkBrowserVaultFillWebsiteLogin(null," + url + ");" +
                "}catch(error){" +
                "console.error('LifeLink Browser Vault fill failed:',error);" +
                "if(typeof toast==='function')toast(String(error?.message||error));" +
                "}" +
                "})();";
            await shell.ExecuteScriptAsync(script);
            ActiveAppView.Focus();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not start login autofill: " + ex.Message;
        }
    }

    private async Task<bool> AwaitBrowserVaultUnlockAsync(CoreWebView2 shell)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnUnlockMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            if (!IsLifeLinkShellUri(args.Source)) return;
            try
            {
                using var message = JsonDocument.Parse(args.WebMessageAsJson);
                var root = message.RootElement;
                if (!string.Equals(GetString(root, "type"), "lifelink.browserHistoryUnlockResult", StringComparison.Ordinal))
                    return;
                var unlocked = root.TryGetProperty("unlocked", out var value) &&
                               value.ValueKind == JsonValueKind.True;
                completion.TrySetResult(unlocked);
            }
            catch (JsonException)
            {
                // Ignore unrelated or malformed page messages.
            }
        }

        shell.WebMessageReceived += OnUnlockMessage;
        try
        {
            await shell.ExecuteScriptAsync(@"
                (async()=>{
                    let unlocked=false;
                    try {
                        unlocked=typeof lifeLinkBrowserVaultUnlockPrompt==='function'
                            ? await lifeLinkBrowserVaultUnlockPrompt()
                            : false;
                    } catch(error) {
                        console.error('LifeLink Browser History unlock failed:',error);
                    }
                    window.chrome.webview.postMessage({
                        type:'lifelink.browserHistoryUnlockResult',
                        unlocked:!!unlocked
                    });
                })();
            ");
            return await completion.Task;
        }
        finally
        {
            shell.WebMessageReceived -= OnUnlockMessage;
        }
    }

    private async Task OpenBrowserHistoryAsync()
    {
        var historyIsBubbleWindow = _activeWorkspacePane?.IsBubbleWindow == true;
        var historyBubbleId = historyIsBubbleWindow ? _activeWorkspacePane?.BubbleId ?? "" : "";
        var shell = LifeLinkView.CoreWebView2;
        if (!_shellReady || shell is null)
        {
            StatusText.Text = "LifeLink workspace is not ready for browser history";
            return;
        }

        try
        {
            // WebView2 ExecuteScriptAsync does not await JavaScript Promises.
            // Start the page-owned prompt and wait for its explicit postMessage
            // result; otherwise the prompt appears but this method returns early.
            if (!await AwaitBrowserVaultUnlockAsync(shell))
            {
                StatusText.Text = "History cancelled · the Browser Vault remains locked.";
                return;
            }

            const string historyScript =
                "JSON.stringify((Array.isArray(lifeLinkBrowserVaultRecords)?lifeLinkBrowserVaultRecords:[])" +
                ".filter(item=>item&&item.kind==='history'&&/^https?:/i.test(String(item.url||'')))" +
                ".sort((a,b)=>Number(b.lastVisitedAt||b.updatedAt||0)-Number(a.lastVisitedAt||a.updatedAt||0))" +
                ".slice(0,500).map(item=>({title:String(item.title||item.url||'Website'),url:String(item.url||'')," +
                "visitedAt:Number(item.lastVisitedAt||item.updatedAt||0)})))";
            var raw = await shell.ExecuteScriptAsync(historyScript);
            var json = JsonDocument.Parse(raw).RootElement.GetString() ?? "[]";
            using var document = JsonDocument.Parse(json);
            var entries = document.RootElement.EnumerateArray().Select(item => new
            {
                Title = item.TryGetProperty("title", out var title) ? title.GetString() ?? "Website" : "Website",
                Url = item.TryGetProperty("url", out var url) ? url.GetString() ?? "" : "",
                VisitedAt = item.TryGetProperty("visitedAt", out var visited) && visited.TryGetInt64(out var timestamp) ? timestamp : 0L
            }).Where(item => Uri.TryCreate(item.Url, UriKind.Absolute, out var parsed) &&
                parsed.Scheme is "http" or "https").ToArray();

            Activate();
            Topmost = true;
            Topmost = false;
            var dark = _lastViewerThemeDark == true;
            var historyForeground = new SolidColorBrush(dark ? Colors.White : Color.FromRgb(32, 41, 56));
            var historyMuted = new SolidColorBrush(dark ? Color.FromRgb(160, 174, 195) : Color.FromRgb(100, 116, 139));
            var historySurface = new SolidColorBrush(dark ? Color.FromRgb(15, 23, 42) : Color.FromRgb(247, 249, 253));
            var historyCard = new SolidColorBrush(dark ? Color.FromRgb(27, 39, 59) : Colors.White);
            var historyBorder = new SolidColorBrush(dark ? Color.FromRgb(52, 70, 98) : Color.FromRgb(220, 228, 239));
            var window = new Window
            {
                Title = "LifeLink · Browsing history",
                Owner = this,
                Width = 620,
                Height = 720,
                MinWidth = 420,
                MinHeight = 420,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = historySurface,
                Foreground = historyForeground,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                ShowInTaskbar = false,
                Topmost = true
            };
            var root = new DockPanel { Margin = new Thickness(22) };
            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
            heading.Children.Add(new TextBlock { Text = "Browsing history", FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = historyForeground });
            heading.Children.Add(new TextBlock { Text = "Your encrypted LifeLink WebView2 history", Margin = new Thickness(0, 5, 0, 0), FontSize = 12, Foreground = historyMuted });
            DockPanel.SetDock(heading, Dock.Top);
            root.Children.Add(heading);

            var close = new Button { Content = "Close", Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, Background = new SolidColorBrush(dark ? Color.FromRgb(47, 69, 102) : Color.FromRgb(230, 237, 247)), Foreground = historyForeground, BorderBrush = historyBorder, BorderThickness = new Thickness(1) };
            close.Click += (_, _) => window.Close();
            DockPanel.SetDock(close, Dock.Bottom);
            root.Children.Add(close);

            var list = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden };
            var items = new StackPanel();
            if (entries.Length == 0)
                items.Children.Add(new TextBlock { Text = "No saved browsing history yet.", Foreground = historyMuted, Margin = new Thickness(4, 18, 4, 4) });
            foreach (var entry in entries)
            {
                var card = new Button
                {
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(13, 11, 13, 11),
                    Margin = new Thickness(0, 0, 0, 8),
                    Background = historyCard,
                    Foreground = historyForeground,
                    BorderBrush = historyBorder,
                    BorderThickness = new Thickness(1),
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = entry.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                            new TextBlock { Text = entry.Url, FontSize = 11, Foreground = historyMuted, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) },
                            new TextBlock { Text = entry.VisitedAt > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(entry.VisitedAt).ToLocalTime().ToString("ddd, d MMM · h:mm tt") : "", FontSize = 10, Foreground = historyMuted, Margin = new Thickness(0, 5, 0, 0) }
                        }
                    }
                };
                card.Click += (_, _) =>
                {
                    if (TryGetSafeWebUri(entry.Url, out var target))
                    {
                        if (historyIsBubbleWindow)
                        {
                            // A history item opened from a Bubble is a new,
                            // persistent Bubble switcher entry, not a navigation
                            // that replaces the currently open resource window.
                            _ = OpenWebAppAsync(
                                target.AbsoluteUri,
                                entry.Title,
                                LifeLinkUrl,
                                "bubble-history:" + Guid.NewGuid().ToString("N"),
                                createNewPane: true,
                                insertIndex: _workspacePanes.Count,
                                showAsSingleWindow: true,
                                isBubbleWindow: true,
                                bubbleId: historyBubbleId);
                        }
                        else
                        {
                            // Standalone WebView2 history keeps its established
                            // in-place navigation behaviour.
                            ActiveAppCore?.Navigate(target.AbsoluteUri);
                        }
                        window.Close();
                        ActiveAppView.Focus();
                    }
                };
                items.Children.Add(card);
            }
            list.Content = items;
            root.Children.Add(list);
            window.Content = root;
            window.Loaded += (_, _) => { window.Activate(); window.Focus(); };
            window.ShowDialog();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not open browser history: " + ex.Message;
        }
    }

    private async Task<bool> UnlockBrowserVaultAboveWorkspaceAsync(CoreWebView2 shell)
    {
        // The passphrase dialog is LifeLink's existing in-page modal. Temporarily
        // bring only its central dialog region above the native WebView2 workspace;
        // clipping prevents the full LifeLink homepage from covering the website.
        var width = Math.Max(1, LifeLinkView.ActualWidth);
        var height = Math.Max(1, LifeLinkView.ActualHeight);
        var overlayWidth = Math.Min(560, width);
        var overlayHeight = Math.Min(500, height);
        var left = Math.Max(0, (width - overlayWidth) / 2);
        var top = Math.Max(0, (height - overlayHeight) / 2);
        var previousClip = LifeLinkView.Clip;
        var previousZIndex = Panel.GetZIndex(LifeLinkView);
        try
        {
            LifeLinkView.Clip = new RectangleGeometry(
                new Rect(left, top, overlayWidth, overlayHeight), 20, 20);
            Panel.SetZIndex(LifeLinkView, 100);
            LifeLinkView.UpdateLayout();
            return await AwaitBrowserVaultUnlockAsync(shell);
        }
        finally
        {
            LifeLinkView.Clip = previousClip;
            Panel.SetZIndex(LifeLinkView, previousZIndex);
        }
    }

    private async Task<bool> EnsureBrowserVaultUnlockedForToolbarAsync(CoreWebView2 shell)
    {
        const string statusScript =
            "({unlocked:typeof lifeLinkBrowserVaultIsUnlocked==='function'&&lifeLinkBrowserVaultIsUnlocked()," +
            "exists:typeof lifeLinkBrowserVaultHasStored==='function'&&lifeLinkBrowserVaultHasStored()})";

        bool exists;
        try
        {
            var rawStatus = await shell.ExecuteScriptAsync(statusScript);
            using var status = JsonDocument.Parse(rawStatus);
            var root = status.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (root.TryGetProperty("unlocked", out var unlocked) &&
                unlocked.ValueKind == JsonValueKind.True)
                return true;
            exists = root.TryGetProperty("exists", out var stored) &&
                     stored.ValueKind == JsonValueKind.True;
        }
        catch (Exception ex)
        {
            StatusText.Text = "LifeLink could not check the Browser Vault: " + ex.Message;
            return false;
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var passphrase = ShowBrowserVaultPassphraseDialog(exists);
            if (passphrase is null) return false;

            var operation = exists ? "lifeLinkBrowserVaultUnlock" : "lifeLinkBrowserVaultCreate";
            var encodedPassphrase = JsonSerializer.Serialize(passphrase);
            var script =
                "(async()=>{try{await " + operation + "(" + encodedPassphrase + ");" +
                "try{if(typeof al==='function')al();}catch(refreshError){console.warn('Vault unlocked; browser UI refresh will retry:',refreshError);}" +
                "return {ok:true};}" +
                "catch(error){return {ok:false,message:String(error?.message||error)};}})()";

            try
            {
                var rawResult = await shell.ExecuteScriptAsync(script);
                using var result = JsonDocument.Parse(rawResult);
                if (result.RootElement.TryGetProperty("ok", out var ok) &&
                    ok.ValueKind == JsonValueKind.True)
                    return true;

                var message = result.RootElement.TryGetProperty("message", out var errorMessage)
                    ? errorMessage.GetString()
                    : "The Browser Vault could not be unlocked.";
                MessageBox.Show(this, message ?? "The Browser Vault could not be unlocked.",
                    "Browser Vault", MessageBoxButton.OK, MessageBoxImage.Warning);

                var rawStatus = await shell.ExecuteScriptAsync(statusScript);
                using var refreshed = JsonDocument.Parse(rawStatus);
                exists = refreshed.RootElement.TryGetProperty("exists", out var stillExists) &&
                         stillExists.ValueKind == JsonValueKind.True;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Browser Vault",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        return false;
    }

    private string? ShowBrowserVaultPassphraseDialog(bool exists)
    {
        var dark = _lastViewerThemeDark == true;
        var dialogForeground = new SolidColorBrush(dark ? Color.FromRgb(245, 245, 247) : Color.FromRgb(28, 37, 54));
        var dialogMuted = new SolidColorBrush(dark ? Color.FromRgb(170, 181, 198) : Color.FromRgb(86, 98, 119));
        var dialogSurface = new SolidColorBrush(dark ? Color.FromRgb(24, 27, 34) : Color.FromRgb(247, 249, 253));
        var inputSurface = new SolidColorBrush(dark ? Color.FromRgb(37, 41, 49) : Colors.White);
        var inputBorder = new SolidColorBrush(dark ? Color.FromRgb(76, 84, 98) : Color.FromRgb(205, 216, 232));
        var dialog = new Window
        {
            Title = exists ? "Unlock Browser Vault" : "Create Browser Vault",
            Owner = this,
            Topmost = true,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = dialogSurface,
            Foreground = dialogForeground,
            WindowStyle = WindowStyle.ToolWindow
        };

        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock
        {
            Text = exists ? "Unlock your Browser Vault" : "Create your Browser Vault passphrase",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = dialogForeground,
            Margin = new Thickness(0, 0, 0, 8)
        });
        panel.Children.Add(new TextBlock
        {
            Text = exists
                ? "Enter the passphrase for your encrypted browser data. Your website remains open."
                : "Use at least 12 characters and confirm your passphrase. LifeLink cannot recover a forgotten passphrase.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = dialogMuted,
            Margin = new Thickness(0, 0, 0, 16)
        });

        var password = new PasswordBox
        {
            MinHeight = 40,
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 10),
            Background = inputSurface,
            Foreground = dialogForeground,
            BorderBrush = inputBorder
        };
        panel.Children.Add(password);

        PasswordBox? confirmation = null;
        if (!exists)
        {
            confirmation = new PasswordBox
            {
                MinHeight = 40,
                Padding = new Thickness(10, 7, 10, 7),
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 10),
                Background = inputSurface,
                Foreground = dialogForeground,
                BorderBrush = inputBorder
            };
            panel.Children.Add(confirmation);
        }

        var error = new TextBlock
        {
            Foreground = new SolidColorBrush(dark ? Color.FromRgb(255, 130, 130) : Colors.Firebrick),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };
        panel.Children.Add(error);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var cancel = new Button
        {
            Content = "Cancel",
            MinWidth = 90,
            Margin = new Thickness(0, 0, 8, 0),
            IsCancel = true,
            Background = inputSurface,
            Foreground = dialogForeground,
            BorderBrush = inputBorder
        };
        var submit = new Button
        {
            Content = exists ? "Unlock" : "Create vault",
            MinWidth = 110,
            IsDefault = true,
            Background = new SolidColorBrush(dark ? Color.FromRgb(53, 103, 183) : Color.FromRgb(63, 112, 207)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(dark ? Color.FromRgb(77, 128, 208) : Color.FromRgb(63, 112, 207))
        };
        string? result = null;
        submit.Click += (_, _) =>
        {
            var phrase = password.Password;
            if (phrase.Length < 12)
            {
                error.Text = "Use a passphrase with at least 12 characters.";
                password.Focus();
                return;
            }
            if (!exists && !string.Equals(phrase, confirmation?.Password, StringComparison.Ordinal))
            {
                error.Text = "The passphrases do not match.";
                confirmation?.Focus();
                return;
            }

            result = phrase;
            dialog.DialogResult = true;
        };
        actions.Children.Add(cancel);
        actions.Children.Add(submit);
        panel.Children.Add(actions);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => { dialog.Activate(); dialog.Focus(); password.Focus(); };
        return dialog.ShowDialog() == true ? result : null;
    }

    private async void ReadPage_Click(object sender, RoutedEventArgs e)
    {
        await ReadCurrentWebsiteIntoLifeLinkAsync();
    }

    private async Task ReadCurrentWebsiteIntoLifeLinkAsync()
    {
        var core = ActiveAppCore;
        if (core is null || LifeLinkView.CoreWebView2 is null)
        {
            StatusText.Text = "The website reader is not ready yet.";
            return;
        }

        StatusText.Text = "Reading the rendered website into LifeLink…";

        try
        {
            // Runs in the isolated website WebView2. It reads rendered DOM only;
            // cookies, storage and site scripts are never transferred to LifeLink.
            var raw = await core.ExecuteScriptAsync(@"(() => {
                const source = document.documentElement;
                if (!source) return { error: 'The page has no document root.' };
                const clone = source.cloneNode(true);

                const copyOpenShadowRoots = (from, to) => {
                    const sourceChildren = Array.from(from.children || []);
                    const targetChildren = Array.from(to.children || []);
                    if (from.shadowRoot) {
                        const holder = document.createElement('div');
                        holder.setAttribute('data-lpe-shadow-root', 'open');
                        for (const child of Array.from(from.shadowRoot.children || []))
                            holder.appendChild(child.cloneNode(true));
                        to.appendChild(holder);
                    }
                    for (let i = 0; i < Math.min(sourceChildren.length, targetChildren.length); i++)
                        copyOpenShadowRoots(sourceChildren[i], targetChildren[i]);
                };
                copyOpenShadowRoots(source, clone);

                // Copy the responsive source selected by the live browser before
                // sanitising the clone; lazy-loading attributes alone are unreliable.
                const liveImages = Array.from(document.images);
                const clonedImages = Array.from(clone.querySelectorAll('img'));
                for (let i = 0; i < Math.min(liveImages.length, clonedImages.length); i++) {
                    const current = liveImages[i].currentSrc || '';
                    if (current && !/^data:/i.test(current)) clonedImages[i].setAttribute('src', current);
                }

                // Keep metadata links, noscript text and canvas placeholders.
                // LifeLink renders embeds as safe links/cards rather than executing them.
                clone.querySelectorAll('script:not([type=""application/ld+json""]),style,template,object,embed,svg,iframe')
                    .forEach(node => node.remove());
                clone.querySelectorAll('[hidden],[aria-hidden=""true""]').forEach(node => node.remove());
                clone.querySelectorAll('input,textarea,select').forEach(node => {
                    node.removeAttribute('value');
                    node.removeAttribute('selected');
                    if (node.tagName === 'TEXTAREA') node.textContent = '';
                });
                clone.querySelectorAll('*').forEach(node => {
                    for (const attribute of Array.from(node.attributes || [])) {
                        const name = attribute.name.toLowerCase();
                        if (name.startsWith('on') || name === 'srcdoc' || name === 'nonce' || name === 'integrity')
                            node.removeAttribute(attribute.name);
                    }
                    for (const name of ['src','data-src','data-lazy-src','data-original','poster']) {
                        const value = node.getAttribute(name) || '';
                        if (/^data:/i.test(value)) node.removeAttribute(name);
                    }
                });

                const html = '<!doctype html>' + clone.outerHTML;
                if (html.length > 4500000) return {
                    error: 'This page is too large for a single reader snapshot (' + html.length + ' characters).',
                    tooLarge: true,
                    url: location.href
                };
                return { url: location.href, title: document.title || '', html,
                    capturedAt: Date.now(), truncated: false };
            })()");

            using var snapshot = JsonDocument.Parse(raw);
            var root = snapshot.RootElement;
            var error = root.TryGetProperty("error", out var errorValue) ? errorValue.GetString() : null;
            if (!string.IsNullOrWhiteSpace(error))
            {
                StatusText.Text = error;
                return;
            }

            var url = GetString(root, "url");
            if (!TryGetSafeWebUri(url, out var safeUrl) ||
                !Uri.TryCreate(core.Source, UriKind.Absolute, out var currentUrl) ||
                !string.Equals(safeUrl.AbsoluteUri, currentUrl.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
            {
                StatusText.Text = "The page changed during capture. Try Read again.";
                return;
            }

            var pageTitle = GetString(root, "title");
            var pageHtml = GetString(root, "html");
            if (string.IsNullOrWhiteSpace(pageHtml))
            {
                StatusText.Text = "LifeLink could not find a readable page document.";
                return;
            }

            var htmlBytes = Encoding.UTF8.GetBytes(pageHtml);
            using var compressed = new MemoryStream();
            using (var gzip = new GZipStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
                gzip.Write(htmlBytes, 0, htmlBytes.Length);

            var payload = JsonSerializer.Serialize(new
            {
                type = "lifelink.websiteSnapshot",
                url = safeUrl.AbsoluteUri,
                title = pageTitle,
                htmlGzipBase64 = Convert.ToBase64String(compressed.ToArray()),
                capturedAt = root.TryGetProperty("capturedAt", out var captured) ? captured.GetInt64() : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                truncated = false
            });

            LifeLinkView.CoreWebView2.PostWebMessageAsJson(payload);
            StatusText.Text = "Page snapshot sent to LifeLink · " + pageTitle;
            await Task.Delay(140);
            ReturnToLifeLink(preservePageReader: true);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not read this website: " + ex.Message;
        }
        finally
        {
        }
    }


    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        NavigateAddress();
        e.Handled = true;
    }

    private void AddressBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => AddressBox.SelectAll();

    private void NavigateAddress()
    {
        var raw = AddressBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(raw)) return;
        var candidate = raw.Contains("://", StringComparison.Ordinal)
            ? raw
            : raw.Contains(".", StringComparison.Ordinal) && !raw.Contains(" ", StringComparison.Ordinal)
                ? "https://" + raw
                : "https://www.google.com/search?q=" + Uri.EscapeDataString(raw);
        if (!TryGetSafeWebUri(candidate, out var target))
        {
            StatusText.Text = "Enter a valid HTTP or HTTPS address";
            return;
        }
        ActiveAppCore?.Navigate(target.AbsoluteUri);
        ActiveAppView.Focus();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows)) == (ModifierKeys.Alt | ModifierKeys.Shift) && e.Key == Key.H)
        {
            // Open native browsing history above the active WebView2 surface.
            if (_shellReady && LifeLinkView.CoreWebView2 is not null)
                _ = OpenBrowserHistoryAsync();
            e.Handled = true;
            return;
        }

        if (AppPane.Visibility != Visibility.Visible) return;
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (control && e.Key == Key.W)
        {
            var activePane = _activeWorkspacePane;
            if (activePane?.IsBubbleWindow == true)
            {
                // Bubble windows are persistent switcher entries. Ctrl+W must
                // not dismiss one; Ctrl+Shift+W closes only the active Bubble
                // window and leaves every other Bubble/standalone pane intact.
                if (shift)
                    CloseWorkspacePane(activePane);
                e.Handled = true;
                return;
            }

            if (shift)
            {
                foreach (var pane in _workspacePanes.ToArray())
                    CloseWorkspacePane(pane, returnToHomeWhenEmpty: false);
                AppView.CoreWebView2?.Navigate("about:blank");
                _activeWorkspacePane = null;
                RefreshAppRail();
                ReturnToLifeLink();
            }
            else if (_activeWorkspacePane is not null)
            {
                CloseWorkspacePane(_activeWorkspacePane);
            }
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            ReturnToLifeLink();
            e.Handled = true;
        }
        else if (control && e.Key == Key.L)
        {
            SetToolbarVisible(true);
            AddressBox.Focus();
            AddressBox.SelectAll();
            e.Handled = true;
        }
        else if (alt && e.Key == Key.F)
        {
            FillLogin_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (alt && e.Key == Key.Left)
        {
            Back_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (alt && e.Key == Key.Right)
        {
            Forward_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (control && shift && e.Key == Key.R)
        {
            ReadPage_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if ((control && e.Key == Key.R) || e.Key == Key.F5)
        {
            Refresh_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }


    private void AnimateAppPaneIn()
    {
        var wasVisible = AppPane.Visibility == Visibility.Visible &&
                         AppOverlayCanvas.Visibility == Visibility.Visible;
        var currentY = wasVisible ? _appPaneMotion.Y : 12d;
        var transition = ++_overlayTransitionVersion;

        StopOverlayAnimations();
        _appPaneMotion.Y = currentY;
        _toolbarHideTimer.Stop();
        ResetToolbarPosition();

        AppOverlayCanvas.Visibility = Visibility.Visible;
        RefreshLifeLinkNativeOverlayBounds();
        AppOverlayScrim.BeginAnimation(UIElement.OpacityProperty, null);
        AppOverlayScrim.Opacity = 0;
        AppOverlayScrim.Visibility = Visibility.Collapsed;
        AppPane.Visibility = Visibility.Visible;
        AppPane.Opacity = 1;
        LifeLinkView.Visibility = Visibility.Visible;
        foreach (var pane in _workspacePanes)
            pane.View.Visibility = Visibility.Visible;
        if (_workspacePanes.Count == 0)
            AppView.Visibility = Visibility.Visible;

        PositionAppPane(center: false);

        var slide = new DoubleAnimation
        {
            To = 0,
            Duration = LifeLinkMotion.Enter,
            EasingFunction = LifeLinkMotion.Easing(true)
        };
        slide.Completed += (_, _) =>
        {
            if (transition != _overlayTransitionVersion) return;
            _appPaneMotion.BeginAnimation(TranslateTransform.YProperty, null);
            _appPaneMotion.Y = 0;
        };
        _appPaneMotion.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    private void AnimateAppPaneOut()
    {
        if (AppPane.Visibility != Visibility.Visible)
        {
            CollapseAppPaneImmediately();
            return;
        }

        var currentY = _appPaneMotion.Y;
        var transition = ++_overlayTransitionVersion;
        StopOverlayAnimations();
        _appPaneMotion.Y = currentY;
        _toolbarHideTimer.Stop();
        _appRailHideTimer.Stop();
        _homeBarHideTimer.Stop();

        var slide = new DoubleAnimation
        {
            To = 12,
            Duration = LifeLinkMotion.Exit,
            EasingFunction = LifeLinkMotion.Easing(false)
        };
        slide.Completed += (_, _) =>
        {
            if (transition != _overlayTransitionVersion) return;
            CollapseAppPaneImmediately();
        };
        _appPaneMotion.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    private void StopOverlayAnimations()
    {
        _appPaneMotion.BeginAnimation(TranslateTransform.YProperty, null);
        AppOverlayScrim.BeginAnimation(UIElement.OpacityProperty, null);
    }

    private void ResetToolbarPosition()
    {
        _toolbarHideTimer.Stop();
        _toolbarVisible = false;
        if (AppToolbar.RenderTransform is TranslateTransform transform)
        {
            transform.BeginAnimation(TranslateTransform.YProperty, null);
            transform.Y = -58;
        }
    }

    private void CollapseAppPaneImmediately()
    {
        ++_overlayTransitionVersion;
        StopOverlayAnimations();
        _toolbarHideTimer.Stop();
        _appRailHideTimer.Stop();
        _homeBarHideTimer.Stop();
        ResetToolbarPosition();

        if (AppRailPanel.RenderTransform is TranslateTransform railTransform)
        {
            railTransform.BeginAnimation(TranslateTransform.XProperty, null);
            railTransform.X = -290;
        }
        if (AppHomeBar.RenderTransform is TranslateTransform homeTransform)
        {
            homeTransform.BeginAnimation(TranslateTransform.YProperty, null);
            homeTransform.Y = -58;
        }
        _appRailVisible = false;
        _homeBarVisible = false;
        _bottomBarVisible = false;
        SetAppDockVisible(false);
        AppBottomBar.BeginAnimation(UIElement.OpacityProperty, null);
        if (AppBottomBar.RenderTransform is TranslateTransform bottomTransform)
        {
            bottomTransform.BeginAnimation(TranslateTransform.YProperty, null);
            bottomTransform.Y = 76;
        }
        AppBottomBar.Opacity = 0;
        AppBottomBar.IsHitTestVisible = false;
        AppBottomBar.Visibility = Visibility.Collapsed;
        _appPaneMotion.Y = 0;
        AppOverlayScrim.BeginAnimation(UIElement.OpacityProperty, null);
        AppOverlayScrim.Opacity = 0;
        AppOverlayScrim.Visibility = Visibility.Collapsed;
        AppPane.Opacity = 1;
        AppPane.Visibility = Visibility.Collapsed;
        AppOverlayCanvas.Visibility = Visibility.Collapsed;
        LifeLinkView.Clip = null;
        Panel.SetZIndex(LifeLinkView, 0);
        LifeLinkView.Visibility = Visibility.Visible;
    }

    private void RefreshLifeLinkNativeOverlayBounds()
    {
        if (LifeLinkView.CoreWebView2 is not { } core) return;
        _ = core.ExecuteScriptAsync("window.LifeLinkNativeOverlay?.publish?.();");
    }

    private void ApplyLifeLinkNativeOverlayBounds(JsonElement message)
    {
        void ClearOverlay()
        {
            LifeLinkView.Clip = null;
            Panel.SetZIndex(LifeLinkView, 0);
            AppPane.Effect = null;
            if (LifeLinkView.CoreWebView2 is { } core)
                _ = core.ExecuteScriptAsync("document.documentElement.classList.remove('lifelink-native-overlay-active')");
        }

        if (AppOverlayCanvas.Visibility != Visibility.Visible ||
            !message.TryGetProperty("overlays", out var overlayValues) ||
            overlayValues.ValueKind != JsonValueKind.Array)
        {
            ClearOverlay();
            return;
        }

        static double ReadFraction(JsonElement value, string name)
        {
            return value.TryGetProperty(name, out var field) &&
                   field.TryGetDouble(out var number) &&
                   double.IsFinite(number)
                ? Math.Clamp(number, 0d, 1d)
                : 0d;
        }

        var width = LifeLinkView.ActualWidth;
        var height = LifeLinkView.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            ClearOverlay();
            return;
        }

        // Multiple LifeLink dialogs and islands can coexist over the native
        // browser workspace. Compose their visible regions without exposing
        // the rest of the homepage above the independent WebView2 surfaces.
        var overlayClip = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var overlay in overlayValues.EnumerateArray())
        {
            if (overlay.ValueKind != JsonValueKind.Object) continue;

            var left = ReadFraction(overlay, "left") * width;
            var top = ReadFraction(overlay, "top") * height;
            var overlayWidth = Math.Min(width - left, ReadFraction(overlay, "width") * width);
            var overlayHeight = Math.Min(height - top, ReadFraction(overlay, "height") * height);
            if (overlayWidth < 1 || overlayHeight < 1) continue;

            var radiusFraction = ReadFraction(overlay, "radius");
            var radius = Math.Min(
                Math.Min(overlayWidth, overlayHeight) / 2d,
                radiusFraction * Math.Min(width, height));
            overlayClip.Children.Add(new RectangleGeometry(
                new Rect(left, top, overlayWidth, overlayHeight), radius, radius));
        }

        if (overlayClip.Children.Count == 0)
        {
            ClearOverlay();
            return;
        }

        overlayClip.Freeze();
        LifeLinkView.Clip = overlayClip;
        Panel.SetZIndex(LifeLinkView, 100);
        if (LifeLinkView.CoreWebView2 is { } core)
            _ = core.ExecuteScriptAsync("document.documentElement.classList.add('lifelink-native-overlay-active')");

        // WebView2's backdrop-filter cannot sample pixels from a separate WPF
        // composition surface. Blur the independently hosted workspace beneath
        // the clipped, translucent LifeLink shell overlays instead.
        AppPane.Effect = new BlurEffect
        {
            Radius = 18,
            KernelType = KernelType.Gaussian,
            RenderingBias = RenderingBias.Performance
        };
    }

    private void AppOverlayCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Keep the rail inside the same top/bottom insets as the workspace pane.
        // The previous -80 calculation let it extend 8px beyond the Canvas.
        var height = Math.Max(300,
            AppOverlayCanvas.ActualHeight - AppWorkspaceTopInset - AppWorkspaceBottomInset);
        AppRailPanel.Height = height;
        AppRailEdgeZone.Height = height;
        PositionAppPane(center: false);
    }

    private void PositionAppPane(bool center)
    {
        var width = AppOverlayCanvas.ActualWidth;
        var height = AppOverlayCanvas.ActualHeight;
        if (width <= 0 || height <= 0) return;

        const double left = 18;
        const double right = 18;
        const double top = AppWorkspaceTopInset;
        const double bottom = AppWorkspaceBottomInset;
        AppPane.Width = Math.Max(520, width - left - right);
        AppPane.Height = Math.Max(360, height - top - bottom);
        AppDockPanel.Width = Math.Max(360, (AppPane.Width - 36) / 2);
        AppDockPanel.Height = Math.Max(300, AppPane.Height - 94);
        AppPane.Clip = new RectangleGeometry(new Rect(0, 0, AppPane.Width, AppPane.Height), 28, 28);
        Canvas.SetLeft(AppPane, left);
        Canvas.SetTop(AppPane, top);
        Canvas.SetLeft(AppHomeBar, Math.Max(8, (width - AppHomeBar.Width) / 2));
        Canvas.SetTop(AppHomeBar, 8);
        Canvas.SetTop(AppRailPanel, top);
        Canvas.SetLeft(AppRailPanel, 18);
        Canvas.SetTop(AppRailEdgeZone, top);
        Canvas.SetLeft(AppRailEdgeZone, 0);
        // Match the original LifeLink #dock: a compact, horizontally centred
        // glass capsule sitting 18px above the bottom edge.
        AppBottomBar.Width = 260;
        AppBottomBar.Height = 56;
        Canvas.SetLeft(AppBottomBar, Math.Max(8, (width - AppBottomBar.Width) / 2));
        Canvas.SetTop(AppBottomBar, Math.Max(0, height - 74));
    }

    private void Return_Click(object sender, RoutedEventArgs e) => ReturnToLifeLink();

    private static bool TryGetSafeWebUri(string raw, out Uri target)
    {
        if (Uri.TryCreate(raw, UriKind.Absolute, out var parsed) &&
            string.IsNullOrEmpty(parsed.UserInfo) &&
            (parsed.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
             parsed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            target = parsed;
            return true;
        }

        target = null!;
        return false;
    }

    private static bool IsLifeLinkShellOrigin(string? raw)
    {
        return Uri.TryCreate(raw, UriKind.Absolute, out var uri) &&
            uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
            uri.Host.Equals(LifeLinkRoot.Host, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLifeLinkShellUri(string? raw)
    {
        return Uri.TryCreate(raw, UriKind.Absolute, out var uri) && IsLifeLinkShellUri(uri);
    }

    private static bool IsLifeLinkShellUri(Uri uri)
    {
        var path = uri.AbsolutePath;
        var isLifeLinkPath = path.Equals("/LifeLink", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/LifeLink/", StringComparison.OrdinalIgnoreCase);
        return uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
            uri.Host.Equals(LifeLinkRoot.Host, StringComparison.OrdinalIgnoreCase) &&
            isLifeLinkPath;
    }

    private static string GetString(JsonElement root, string property)
    {
        return root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";
    }

    private static bool TryOpenSystemBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch
        {
            // Never execute an arbitrary command or scheme supplied by a website.
            return false;
        }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_shutdownSoundStarted && _systemSoundsEnabled && _soundVolume > 0)
        {
            e.Cancel = true;
            _shutdownSoundStarted = true;
            IsEnabled = false;
            LifeLinkNativeSound.Play("shutdown", _soundVolume, () =>
                Dispatcher.BeginInvoke(() =>
                {
                    IsEnabled = true;
                    Close();
                }));
            return;
        }

        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            var manager = CreateDesktopUpdateManager();
            var pending = manager.UpdatePendingRestart;
            if (pending is not null)
            {
                // Do not suppress the updater UI: per-machine MSI installations live
                // under Program Files and may need the Windows elevation prompt.
                manager.WaitExitThenApplyUpdates(pending, silent: false, restart: false);
                StartupDiagnostics.Write("Launching Velopack to apply the verified update after LifeLink exits.");
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not schedule the pending LifeLink update.", ex);
        }
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _webViewMaintenanceTimer.Stop();
        try
        {
            _toolbarHideTimer.Stop();
            _appRailHideTimer.Stop();
            _homeBarHideTimer.Stop();
            _appRailClickSuppressionTimer.Stop();
            _backgroundAgentBridge?.Dispose();
            foreach (var pane in _workspacePanes)
                if (pane.View != AppView)
                    pane.View.Dispose();
            _workspacePanes.Clear();
            LifeLinkView.Dispose();
            AppView.Dispose();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not fully dispose the LifeLink WebView2 workspace.", ex);
        }
    }
}
