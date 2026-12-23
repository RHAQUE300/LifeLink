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
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;
using Velopack;
using Velopack.Sources;

namespace LifeLink.Desktop;

public partial class MainWindow : Window
{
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
    private string _returnUrl = LifeLinkUrl;
    private string? _pendingAuthCallbackUrl;
    private string _activeWebsiteOrigin = "";
    private string _activeAppName = "App";
    private bool _shellReady;
    private bool _initializing;
    private bool _appViewConfigured;
    private string? _pendingDesktopDestination;
    private readonly DispatcherTimer _toolbarHideTimer = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private bool _updateCheckInProgress;
    private bool _recentSnapshotsEnabled = true;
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
        _toolbarHideTimer.Tick += (_, _) => { _toolbarHideTimer.Stop(); if (!AppToolbar.IsMouseOver) SetToolbarVisible(false); };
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
            _localApps = LocalAppLauncher.Load(_appDataDirectory);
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
            await LifeLinkView.EnsureCoreWebView2Async(_environment)
                .WaitAsync(TimeSpan.FromSeconds(BrowserInitializationTimeoutSeconds));
            StartupDiagnostics.Write("LifeLink WebView2 control initialized.");

            // Keep startup responsive. The real website surface is initialized lazily
            // on first use and shares this browser profile with the LifeLink workspace.
            SaveSuccessfulProfilePreference();
            ConfigureLifeLinkView();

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
        SendDesktopUpdateStatus("checking", "Checking the official LifeLink update feed…");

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
        core.WebMessageReceived += LifeLink_WebMessageReceived;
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

    private void ConfigureAppView()
    {
        var core = AppView.CoreWebView2;
        ConfigureCommonSettings(core, enableBridge: false);
        core.NavigationStarting += App_NavigationStarting;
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
                _failedWebsiteUrl = failedUri.AbsoluteUri;
                Dispatcher.BeginInvoke(() =>
                {
                    if (Uri.TryCreate(AppView.CoreWebView2?.Source, UriKind.Absolute, out var active) &&
                        string.Equals(active.AbsoluteUri, _failedWebsiteUrl, StringComparison.OrdinalIgnoreCase))
                        CroxyFallbackButton.Visibility = Visibility.Visible;
                }, DispatcherPriority.Normal);
            }
        };
        core.NavigationCompleted += async (_, args) =>
        {
            if (Uri.TryCreate(core.Source, UriKind.Absolute, out var current))
            {
                AddressBox.Text = current.AbsoluteUri;
                var documentReturnedError = string.Equals(
                    current.AbsoluteUri, _failedWebsiteUrl, StringComparison.OrdinalIgnoreCase);
                CroxyFallbackButton.Visibility = (!args.IsSuccess || documentReturnedError) &&
                    current.Scheme is "http" or "https"
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                if (!args.IsSuccess && current.Scheme is "http" or "https")
                    _failedWebsiteUrl = current.AbsoluteUri;
                if (!string.IsNullOrWhiteSpace(_pendingAuthCallbackUrl) &&
                    string.Equals(current.AbsoluteUri, _pendingAuthCallbackUrl, StringComparison.OrdinalIgnoreCase))
                {
                    _pendingAuthCallbackUrl = null;
                    SendWebsiteNavigation(current.AbsoluteUri, args.IsSuccess, core.DocumentTitle);
                    UpdateNavigationButtons();
                    StatusText.Text = args.IsSuccess ? "Sign-in callback returned to LifeLink" : "Sign-in callback navigation failed";
                    return;
                }
                SendWebsiteNavigation(current.AbsoluteUri, args.IsSuccess, core.DocumentTitle);
                if (args.IsSuccess)
                    _ = SendRecentWebsiteSnapshotAsync(core, current.AbsoluteUri, core.DocumentTitle);
            }
            UpdateNavigationButtons();
            StatusText.Text = args.IsSuccess ? "Website ready" : "Website navigation error: " + args.WebErrorStatus;
        };
        core.NewWindowRequested += (_, args) => HandlePopupRequest(args);
        core.PermissionRequested += App_PermissionRequested;
        core.DownloadStarting += (_, args) =>
        {
            var operation = args.DownloadOperation;
            var sourceUrl = operation?.Uri ?? "";
            var fileName = Path.GetFileName(args.ResultFilePath);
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
    }

    private static void ConfigureCommonSettings(CoreWebView2 core, bool enableBridge)
    {
        core.Settings.IsWebMessageEnabled = enableBridge;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = true;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.AreDefaultScriptDialogsEnabled = true;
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

                case "lifelink.recentSnapshotsPreference":
                    if (root.TryGetProperty("enabled", out var snapshotsEnabled) &&
                        (snapshotsEnabled.ValueKind == JsonValueKind.True || snapshotsEnabled.ValueKind == JsonValueKind.False))
                    {
                        _recentSnapshotsEnabled = snapshotsEnabled.GetBoolean();
                        if (!_recentSnapshotsEnabled)
                            Interlocked.Increment(ref _recentSnapshotCaptureSequence);
                    }
                    break;

                case "lifelink.openWebApp":
                    OpenWebApp(
                        GetString(root, "url"),
                        GetString(root, "name"),
                        GetString(root, "returnUrl"));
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
                    _localApps = LocalAppLauncher.Load(_appDataDirectory);
                    SendHostReady();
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

                case "lifelink.browserVaultFillPromptCompleted":
                    if (AppView.CoreWebView2 is not null) AnimateAppPaneIn();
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
        try { browserProfiles = await Task.Run(DeviceInventory.DiscoverBrowserProfiles); }
        catch (Exception ex)
        {
            Debug.WriteLine("LifeLink browser profile discovery failed: " + ex.Message);
            browserProfiles = Array.Empty<BrowserProfileCard>();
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
                iconDataUri = app.IconDataUri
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

    private void App_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        _failedWebsiteUrl = null;
        CroxyFallbackButton.Visibility = Visibility.Collapsed;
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
            AddressBox.Text = target.AbsoluteUri;
            return;
        }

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

    private async void OpenWebApp(string rawUrl, string name, string returnUrl)
    {
        if (!TryGetSafeWebUri(rawUrl, out var target))
        {
            SendLaunchResult(false, "LifeLink rejected that URL. Only normal HTTP and HTTPS websites can open here.");
            return;
        }

        if (IsLifeLinkShellUri(target))
        {
            ReturnToLifeLink(target.AbsoluteUri);
            return;
        }

        _returnUrl = IsLifeLinkShellUri(returnUrl) ? returnUrl : LifeLinkUrl;
        _activeWebsiteOrigin = target.Host;
        _pendingAuthCallbackUrl = null;
        _activeAppName = string.IsNullOrWhiteSpace(name)
            ? target.Host
            : name.Trim()[..Math.Min(name.Trim().Length, 80)];

        try
        {
            if (_environment is null)
                throw new InvalidOperationException("The LifeLink browser environment is not ready.");

            // Reveal the visual host before initialising WebView2. The viewer
            // canvas starts Collapsed, and the composition control must enter
            // the loaded visual tree before its first EnsureCoreWebView2Async call.
            AnimateAppPaneIn();

            await AppView.EnsureCoreWebView2Async(_environment)
                .WaitAsync(TimeSpan.FromSeconds(BrowserInitializationTimeoutSeconds));

            if (!_appViewConfigured)
            {
                ConfigureAppView();
                _appViewConfigured = true;
            }
            PositionAppPane(center: true);
            AddressBox.Text = target.AbsoluteUri;
            UpdateNavigationButtons();
            SetToolbarVisible(false);
            AppView.CoreWebView2.Navigate(target.AbsoluteUri);
            StatusText.Text = "Running " + _activeAppName + " in LifeLink's native website surface…";
        }
        catch (Exception ex)
        {
            CollapseAppPaneImmediately();
            StatusText.Text = "The native website surface could not open " + _activeAppName + ": " + ex.Message;
        }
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
                GetString(message, "returnUrl"));
            return;
        }

        SendLaunchResult(false, "LifeLink received an unsupported app launch mode.");
    }

    private async Task FillWebsiteCredentialAsync(JsonElement message)
    {
        try
        {
            var core = AppView.CoreWebView2 ?? throw new InvalidOperationException(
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
            var core = AppView.CoreWebView2 ?? throw new InvalidOperationException(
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

    private void HandlePopupRequest(CoreWebView2NewWindowRequestedEventArgs args)
    {
        // LifeLink deliberately has one browsing surface. A target=_blank link or
        // window.open URL becomes navigation in that same WebView2, so Back returns
        // to the page that initiated it. An about:blank script-created popup cannot
        // be faithfully merged into the current document; keep the current page and
        // explain the limitation rather than creating a stray window.
        args.Handled = true;
        if (string.Equals(args.Uri, "about:blank", StringComparison.OrdinalIgnoreCase))
        {
            StatusText.Text = "This site requested a script-created blank popup. Its content was kept in the current LifeLink window for safety.";
            return;
        }

        if (TryGetSafeWebUri(args.Uri, out var target))
        {
            AddressBox.Text = target.AbsoluteUri;
            Dispatcher.BeginInvoke(() => AppView.CoreWebView2?.Navigate(target.AbsoluteUri),
                DispatcherPriority.Normal);
            StatusText.Text = "Opened link in the current LifeLink browser";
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
        var edge = new SolidColorBrush(dark ? Colors.Black : Colors.White);
        var foreground = new SolidColorBrush(dark ? Color.FromRgb(245, 245, 247) : Color.FromRgb(32, 41, 56));
        var surface = new SolidColorBrush(dark ? Color.FromArgb(244, 20, 20, 22) : Color.FromArgb(244, 255, 255, 255));
        var inner = new SolidColorBrush(dark ? Color.FromArgb(232, 42, 42, 45) : Color.FromArgb(232, 248, 250, 253));
        // The outer native window is intentionally frameless; only its controls keep themed edges.
        AppPane.BorderBrush = Brushes.Transparent;
        AppPane.BorderThickness = new Thickness(0);
        AppToolbar.BorderBrush = edge;
        AppToolbar.Background = surface;
        CloseAppButton.BorderBrush = edge;
        CloseAppButton.Background = surface;
        CloseAppButton.Foreground = foreground;
        AddressBox.Background = inner;
        AddressBox.Foreground = foreground;
        AddressBox.CaretBrush = foreground;
        AddressBox.BorderBrush = edge;
        foreach (var button in new[] { BackButton, ForwardButton, RefreshButton })
        {
            button.Background = inner;
            button.Foreground = foreground;
            button.BorderBrush = edge;
        }
    }

    private void UpdateNavigationButtons()
    {
        if (AppView.CoreWebView2 is not { } core) return;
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
            Duration = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 190 : 0),
            EasingFunction = new CubicEase { EasingMode = visible ? EasingMode.EaseOut : EasingMode.EaseIn }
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
        var core = AppView.CoreWebView2;
        if (core is null || !TryGetSafeWebUri(core.Source, out var current))
        {
            StatusText.Text = "Open a website before saving a bookmark.";
            return;
        }
        SaveBrowserBookmark(current.AbsoluteUri, core.DocumentTitle);
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (AppView.CoreWebView2?.CanGoBack == true)
        {
            AppView.CoreWebView2.GoBack();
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
        if (AppView.CoreWebView2?.CanGoForward == true) AppView.CoreWebView2.GoForward();
        UpdateNavigationButtons();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => AppView.CoreWebView2?.Reload();

    private void CroxyFallback_Click(object sender, RoutedEventArgs e)
    {
        var websiteUrl = _failedWebsiteUrl;
        if (string.IsNullOrWhiteSpace(websiteUrl) &&
            Uri.TryCreate(AppView.CoreWebView2?.Source, UriKind.Absolute, out var current) &&
            current.Scheme is "http" or "https")
            websiteUrl = current.AbsoluteUri;

        if (string.IsNullOrWhiteSpace(websiteUrl))
        {
            CroxyFallbackButton.Visibility = Visibility.Collapsed;
            StatusText.Text = "There is no failed website address to send to CroxyProxy.";
            return;
        }

        try
        {
            Clipboard.SetText(websiteUrl);
            AppView.CoreWebView2?.Navigate("https://www.croxyproxy.com/");
            CroxyFallbackButton.Visibility = Visibility.Collapsed;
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
        var website = AppView.CoreWebView2;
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
            // Remove the website WebView2 composition surface from the visual
            // tree before revealing the LifeLink shell. Hiding only its parent
            // Canvas can leave the composition surface visually above the
            // shell on some WebView2/WPF transitions, obscuring the Vault modal.
            // Collapsing the control does not dispose its CoreWebView2 or unload
            // the active website; AnimateAppPaneIn restores it after the prompt.
            AppView.Visibility = Visibility.Collapsed;
            CollapseAppPaneImmediately();
            LifeLinkView.Visibility = Visibility.Visible;

            // The Fill click already activates this window, but explicitly
            // reclaim foreground/focus before asking the shell to show its modal.
            Activate();
            LifeLinkView.Focus();

            var url = JsonSerializer.Serialize(current.AbsoluteUri);
            var script =
                "(async()=>{" +
                "try{" +
                "if(typeof lifeLinkBrowserVaultFillWebsiteLogin!=='function')throw new Error('LifeLink Browser Vault login-fill is unavailable.');" +
                "await lifeLinkBrowserVaultFillWebsiteLogin(null," + url + ");" +
                "}catch(error){" +
                "console.error('LifeLink Browser Vault fill failed:',error);" +
                "if(typeof toast==='function')toast(String(error?.message||error));" +
                "}finally{" +
                "window.chrome.webview.postMessage({type:'lifelink.browserVaultFillPromptCompleted'});" +
                "}" +
                "})();";
            await shell.ExecuteScriptAsync(script);
        }
        catch (Exception ex)
        {
            if (AppView.CoreWebView2 is not null) AnimateAppPaneIn();
            StatusText.Text = "Could not start login autofill: " + ex.Message;
        }
    }

    private async Task OpenBrowserHistoryAsync()
    {
        var shell = LifeLinkView.CoreWebView2;
        if (!_shellReady || shell is null)
        {
            StatusText.Text = "LifeLink workspace is not ready for browser history";
            return;
        }

        try
        {
            if (!await EnsureBrowserVaultUnlockedForToolbarAsync(shell))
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

            var window = new Window
            {
                Title = "LifeLink · Browsing history",
                Owner = this,
                Width = 620,
                Height = 720,
                MinWidth = 420,
                MinHeight = 420,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                Foreground = Brushes.White,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                ShowInTaskbar = false
            };
            var root = new DockPanel { Margin = new Thickness(22) };
            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
            heading.Children.Add(new TextBlock { Text = "Browsing history", FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
            heading.Children.Add(new TextBlock { Text = "Your encrypted LifeLink WebView2 history", Margin = new Thickness(0, 5, 0, 0), FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(160, 174, 195)) });
            DockPanel.SetDock(heading, Dock.Top);
            root.Children.Add(heading);

            var close = new Button { Content = "Close", Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, Background = new SolidColorBrush(Color.FromRgb(47, 69, 102)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
            close.Click += (_, _) => window.Close();
            DockPanel.SetDock(close, Dock.Bottom);
            root.Children.Add(close);

            var list = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var items = new StackPanel();
            if (entries.Length == 0)
                items.Children.Add(new TextBlock { Text = "No saved browsing history yet.", Foreground = new SolidColorBrush(Color.FromRgb(185, 198, 216)), Margin = new Thickness(4, 18, 4, 4) });
            foreach (var entry in entries)
            {
                var card = new Button
                {
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(13, 11, 13, 11),
                    Margin = new Thickness(0, 0, 0, 8),
                    Background = new SolidColorBrush(Color.FromRgb(27, 39, 59)),
                    Foreground = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(52, 70, 98)),
                    BorderThickness = new Thickness(1),
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = entry.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                            new TextBlock { Text = entry.Url, FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(155, 174, 199)), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) },
                            new TextBlock { Text = entry.VisitedAt > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(entry.VisitedAt).ToLocalTime().ToString("ddd, d MMM · h:mm tt") : "", FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(128, 148, 175)), Margin = new Thickness(0, 5, 0, 0) }
                        }
                    }
                };
                card.Click += (_, _) =>
                {
                    if (TryGetSafeWebUri(entry.Url, out var target))
                    {
                        AppView.CoreWebView2?.Navigate(target.AbsoluteUri);
                        window.Close();
                        AppView.Focus();
                    }
                };
                items.Children.Add(card);
            }
            list.Content = items;
            root.Children.Add(list);
            window.Content = root;
            window.ShowDialog();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not open browser history: " + ex.Message;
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
        var dialog = new Window
        {
            Title = exists ? "Unlock Browser Vault" : "Create Browser Vault",
            Owner = this,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = new SolidColorBrush(Color.FromRgb(247, 249, 253)),
            WindowStyle = WindowStyle.ToolWindow
        };

        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock
        {
            Text = exists ? "Unlock your Browser Vault" : "Create your Browser Vault passphrase",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(28, 37, 54)),
            Margin = new Thickness(0, 0, 0, 8)
        });
        panel.Children.Add(new TextBlock
        {
            Text = exists
                ? "Enter the passphrase for your encrypted browser data. Your website remains open."
                : "Use at least 12 characters and confirm your passphrase. LifeLink cannot recover a forgotten passphrase.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(86, 98, 119)),
            Margin = new Thickness(0, 0, 0, 16)
        });

        var password = new PasswordBox
        {
            MinHeight = 40,
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 10)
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
                Margin = new Thickness(0, 0, 0, 10)
            };
            panel.Children.Add(confirmation);
        }

        var error = new TextBlock
        {
            Foreground = Brushes.Firebrick,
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
            IsCancel = true
        };
        var submit = new Button
        {
            Content = exists ? "Unlock" : "Create vault",
            MinWidth = 110,
            IsDefault = true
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
        dialog.Loaded += (_, _) => password.Focus();
        return dialog.ShowDialog() == true ? result : null;
    }

    private async void ReadPage_Click(object sender, RoutedEventArgs e)
    {
        await ReadCurrentWebsiteIntoLifeLinkAsync();
    }

    private async Task ReadCurrentWebsiteIntoLifeLinkAsync()
    {
        var core = AppView.CoreWebView2;
        if (core is null || LifeLinkView.CoreWebView2 is null)
        {
            StatusText.Text = "The website reader is not ready yet.";
            return;
        }

        ReadPageButton.IsEnabled = false;
        StatusText.Text = "Reading the rendered website into LifeLink…";

        try
        {
            // Runs in the isolated website WebView2. It reads rendered DOM only;
            // cookies, storage and site scripts are never transferred to LifeLink.
            var raw = await core.ExecuteScriptAsync(@"(() => {
                const source = document.documentElement;
                if (!source) return { error: 'The page has no document root.' };
                const clone = source.cloneNode(true);
                const originalFrames = document.querySelectorAll('iframe').length;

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

                // Keep metadata links, noscript text, iframes and canvas placeholders.
                // LifeLink renders embeds as safe links/cards rather than executing them.
                clone.querySelectorAll('script:not([type=""application/ld+json""]),style,template,object,embed,svg')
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
                    unavailableFrames: originalFrames, capturedAt: Date.now(), truncated: false };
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
                unavailableFrames = root.TryGetProperty("unavailableFrames", out var frames) ? frames.GetInt32() : 0,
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
            ReadPageButton.IsEnabled = true;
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
        AppView.CoreWebView2?.Navigate(target.AbsoluteUri);
        AppView.Focus();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows)) == (ModifierKeys.Alt | ModifierKeys.Shift) && e.Key == Key.H)
        {
            // Alt+Shift+H belongs to LifeLink's built-in Browser Vault prompt,
            // not the native WebView2 Browser History/passphrase dialog.
            if (_shellReady && LifeLinkView.CoreWebView2 is { } lifeLinkShell)
            {
                _ = lifeLinkShell.ExecuteScriptAsync(
                    "if(typeof lifeLinkBrowserVaultUnlockPrompt==='function')" +
                    "lifeLinkBrowserVaultUnlockPrompt().catch(error=>console.warn('Browser Vault shortcut failed:',error));");
            }
            e.Handled = true;
            return;
        }

        if (AppPane.Visibility != Visibility.Visible) return;
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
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
        var currentScrimOpacity = wasVisible ? AppOverlayScrim.Opacity : 0d;
        var transition = ++_overlayTransitionVersion;

        StopOverlayAnimations();
        _appPaneMotion.Y = currentY;
        AppOverlayScrim.Opacity = currentScrimOpacity;
        _toolbarHideTimer.Stop();
        ResetToolbarPosition();

        AppOverlayCanvas.Visibility = Visibility.Visible;
        AppOverlayScrim.Visibility = Visibility.Visible;
        AppPane.Visibility = Visibility.Visible;
        AppPane.Opacity = 1;
        AppView.Visibility = Visibility.Visible;
        LifeLinkView.Visibility = Visibility.Hidden;

        // Only translate the already-composited WebView by a few pixels. No
        // scale, blur, shadow, or opacity animation is applied to the web surface.
        var slide = new DoubleAnimation
        {
            To = 0,
            Duration = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 230 : 0),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        slide.Completed += (_, _) =>
        {
            if (transition != _overlayTransitionVersion) return;
            _appPaneMotion.BeginAnimation(TranslateTransform.YProperty, null);
            _appPaneMotion.Y = 0;
        };
        _appPaneMotion.BeginAnimation(TranslateTransform.YProperty, slide);

        var dim = new DoubleAnimation
        {
            To = 1,
            Duration = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 210 : 0),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        dim.Completed += (_, _) =>
        {
            if (transition != _overlayTransitionVersion) return;
            AppOverlayScrim.BeginAnimation(UIElement.OpacityProperty, null);
            AppOverlayScrim.Opacity = 1;
        };
        AppOverlayScrim.BeginAnimation(UIElement.OpacityProperty, dim);
    }

    private void AnimateAppPaneOut()
    {
        if (AppPane.Visibility != Visibility.Visible)
        {
            CollapseAppPaneImmediately();
            return;
        }

        var currentY = _appPaneMotion.Y;
        var currentScrimOpacity = AppOverlayScrim.Opacity;
        var transition = ++_overlayTransitionVersion;

        StopOverlayAnimations();
        _appPaneMotion.Y = currentY;
        AppOverlayScrim.Opacity = currentScrimOpacity;
        _toolbarHideTimer.Stop();

        // Esc/Close reverses the same short slide and fades the dimmer. The
        // website stays at native size and full opacity for the entire motion.
        var slide = new DoubleAnimation
        {
            To = 12,
            Duration = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 190 : 0),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        slide.Completed += (_, _) =>
        {
            if (transition != _overlayTransitionVersion) return;
            CollapseAppPaneImmediately();
        };
        _appPaneMotion.BeginAnimation(TranslateTransform.YProperty, slide);

        var dim = new DoubleAnimation
        {
            To = 0,
            Duration = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 180 : 0),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        dim.Completed += (_, _) =>
        {
            if (transition != _overlayTransitionVersion) return;
            AppOverlayScrim.BeginAnimation(UIElement.OpacityProperty, null);
            AppOverlayScrim.Opacity = 0;
        };
        AppOverlayScrim.BeginAnimation(UIElement.OpacityProperty, dim);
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
        ResetToolbarPosition();
        _appPaneMotion.Y = 0;
        AppOverlayScrim.BeginAnimation(UIElement.OpacityProperty, null);
        AppOverlayScrim.Opacity = 1;
        AppPane.Opacity = 1;
        AppPane.Visibility = Visibility.Collapsed;
        AppOverlayCanvas.Visibility = Visibility.Collapsed;
        AppOverlayScrim.Visibility = Visibility.Collapsed;
    }

    private void AppOverlayCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        PositionAppPane(center: true);
    }

    private void PositionAppPane(bool center)
    {
        const double inset = 18;
        var width = AppOverlayCanvas.ActualWidth;
        var height = AppOverlayCanvas.ActualHeight;
        if (width <= 0 || height <= 0) return;
        AppPane.Width = Math.Max(520, width - inset * 2);
        AppPane.Height = Math.Max(360, height - inset * 2);
        AppPane.Clip = new RectangleGeometry(new Rect(0, 0, AppPane.Width, AppPane.Height), 20, 20);
        Canvas.SetLeft(AppPane, Math.Max(0, (width - AppPane.Width) / 2));
        Canvas.SetTop(AppPane, Math.Max(0, (height - AppPane.Height) / 2));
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
        try
        {
            _toolbarHideTimer.Stop();
            _backgroundAgentBridge?.Dispose();
            LifeLinkView.Dispose();
            AppView.Dispose();
        }
        catch { }
    }
}
