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
    private bool _toolbarVisible;
    private readonly TranslateTransform _appPaneMotion = new(0, 0);
    private int _overlayTransitionVersion;

    public MainWindow()
    {
        InitializeComponent();
        AppPane.RenderTransform = _appPaneMotion;
        Title = "LifeLink";
        _profileDirectory = Path.Combine(_appDataDirectory, "WebView2");
        _recoveryProfileDirectory = Path.Combine(_appDataDirectory, "WebView2-Recovery");
        _profileRecoveryMarker = Path.Combine(_appDataDirectory, "use-recovery-profile");
        Loaded += MainWindow_Loaded;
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
            if (LifeLinkView.CoreWebView2 is not null)
                LifeLinkView.CoreWebView2.Navigate(destination);
            else
                _pendingDesktopDestination = destination;
        }, DispatcherPriority.Normal);
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _initializing = true;

        try
        {
            Directory.CreateDirectory(_appDataDirectory);
            _localApps = LocalAppLauncher.Load(_appDataDirectory);

            StatusText.Text = "Checking the Microsoft Edge browser runtime…";
            var availableBrowserVersion = CoreWebView2Environment.GetAvailableBrowserVersionString();
            if (string.IsNullOrWhiteSpace(availableBrowserVersion))
                throw new InvalidOperationException("The Microsoft Edge WebView2 Evergreen Runtime was not found.");

            StatusText.Text = "Preparing the local browser profile…";
            _environment = await CreateBrowserEnvironmentAsync();

            StatusText.Text = "Connecting the LifeLink workspace…";
            await LifeLinkView.EnsureCoreWebView2Async(_environment)
                .WaitAsync(TimeSpan.FromSeconds(BrowserInitializationTimeoutSeconds));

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
        }
        catch (Exception ex)
        {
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
        core.NavigationCompleted += async (_, args) =>
        {
            if (Uri.TryCreate(core.Source, UriKind.Absolute, out var current))
            {
                AddressBox.Text = current.AbsoluteUri;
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

                case "lifelink.theme":
                    ApplyViewerTheme(string.Equals(GetString(root, "theme"), "dark", StringComparison.OrdinalIgnoreCase));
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

                case "lifelink.refreshDeviceInventory":
                    _localApps = LocalAppLauncher.Load(_appDataDirectory);
                    SendHostReady();
                    break;

                case "lifelink.importBrowserData":
                    ImportBrowserData(root);
                    break;

                case "lifelink.openBrowserProfile":
                    OpenBrowserProfile(root);
                    break;

                case "lifelink.applyBrowserCookies":
                    ApplyBrowserCookies(root);
                    break;

                case "lifelink.fillWebsiteCredential":
                    _ = FillWebsiteCredentialAsync(root.Clone());
                    break;

                case "lifelink.exportWebsiteCookies":
                    _ = ExportWebsiteCookiesAsync(GetString(root, "requestId"));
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

    private void SendHostReady()
    {
        if (!_shellReady || LifeLinkView.CoreWebView2 is null) return;
        var payload = JsonSerializer.Serialize(new
        {
            type = "lifelink.hostReady",
            version = 2,
            runtime = "WebView2",
            nativeWebsiteViewer = _environment is not null,
            localApps = _localApps.Select(app => new
            {
                id = app.Id,
                name = app.Name,
                category = app.Category,
                detail = app.Detail,
                kind = app.Kind,
                isPwa = app.IsPwa
            }),
            browserProfiles = DeviceInventory.DiscoverBrowserProfiles().Select(profile => new
            {
                id = profile.Id,
                browser = profile.Browser,
                profile = profile.Profile,
                account = profile.Account,
                email = profile.Email,
                bookmarkCount = profile.BookmarkCount,
                hasHistory = profile.HasHistory,
                canLaunch = profile.CanLaunch,
                adapter = profile.CanLaunch ? "native-profile" : "discovery-only"
            }),
            // The desktop's native import vault is separate from the web vault.
            // Report its real DPAPI-backed state so the workspace never mistakes
            // an existing local vault for an empty one.
            localBrowserVault = GetLocalBrowserVaultStatus()
        });
        LifeLinkView.CoreWebView2.PostWebMessageAsJson(payload);
    }

    private object GetLocalBrowserVaultStatus()
    {
        try
        {
            var status = BrowserVault.GetStatus(_appDataDirectory);
            return new
            {
                exists = status.Exists,
                itemCount = status.ItemCount,
                updatedAt = status.UpdatedAt,
                location = "Local Windows user vault",
                protectedBy = "Windows DPAPI",
                error = (string?)null
            };
        }
        catch (Exception ex)
        {
            return new
            {
                exists = true,
                itemCount = (int?)null,
                updatedAt = (DateTimeOffset?)null,
                location = "Local Windows user vault",
                protectedBy = "Windows DPAPI",
                error = "Existing vault could not be read; it has not been replaced. " + ex.Message
            };
        }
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

    private async Task<bool> IsSignInFormAsync(CoreWebView2 core)
    {
        try
        {
            var result = await core.ExecuteScriptAsync(BrowserNavigationPolicy.SignInFormDetectionScript);
            return string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void RedirectSignInToSystemBrowser(Uri target)
    {
        if (!TryOpenSystemBrowser(target.AbsoluteUri))
        {
            StatusText.Text = "Sign-in detected, but LifeLink could not open your default browser";
            return;
        }

        // Keep the original LifeLink website surface and its return context alive.
        // Closing the app pane here used to discard the only in-app continuation
        // point, leaving users on the LifeLink home screen after external sign-in.
        // The user can return to this still-open browser surface after completing
        // the provider flow; the website can then continue its own callback/refresh.
        LifeLinkView.Visibility = Visibility.Visible;
        AppOverlayCanvas.Visibility = Visibility.Visible;
        AppOverlayScrim.Visibility = Visibility.Visible;
        SetToolbarVisible(true);
        StatusText.Text = "Sign-in opened in your default browser · return here to continue";
    }

    private void App_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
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

    private void OpenBrowserProfile(JsonElement message)
    {
        var requestId = GetString(message, "requestId");
        var profileId = GetString(message, "profileId");
        var targetUrl = GetString(message, "url");

        var result = DeviceInventory.LaunchBrowserProfile(profileId, targetUrl);
        StatusText.Text = result.Message;
        if (!_shellReady || LifeLinkView.CoreWebView2 is null) return;
        var payload = JsonSerializer.Serialize(new
        {
            type = "lifelink.browserProfileLaunchResult",
            requestId,
            profileId,
            browser = result.Browser,
            profile = result.Profile,
            success = result.Success,
            message = result.Message,
            url = result.Success ? targetUrl : ""
        });
        LifeLinkView.CoreWebView2.PostWebMessageAsJson(payload);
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
                  current.Host.EndsWith("." + savedSite.Host, StringComparison.OrdinalIgnoreCase) ||
                  savedSite.Host.EndsWith("." + current.Host, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("The selected login does not match the active website.");
            if (username.Length > 1024 || password.Length > 8192 || (username.Length == 0 && password.Length == 0))
                throw new InvalidOperationException("The saved login record is empty or exceeds the allowed size.");

            var payload = JsonSerializer.Serialize(new { username, password });
            var script = """
                (data => {
                  const visible = el => !!(el.offsetWidth || el.offsetHeight || el.getClientRects().length);
                  const fields = Array.from(document.querySelectorAll('input')).filter(el =>
                    visible(el) && !el.disabled && !el.readOnly &&
                    !['hidden','submit','button','checkbox','radio'].includes((el.type || '').toLowerCase()));
                  const pass = fields.find(el => el.type === 'password');
                  const user = fields.find(el => /email|user|login/i.test(
                    [el.name,el.id,el.autocomplete,el.placeholder].join(' '))) ||
                    fields.find(el => el !== pass && ['text','email','tel'].includes((el.type || 'text').toLowerCase()));
                  const set = (el,value) => {
                    if (!el) return;
                    const setter = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el),'value')?.set;
                    if (setter) setter.call(el,value); else el.value=value;
                    el.dispatchEvent(new Event('input',{bubbles:true}));
                    el.dispatchEvent(new Event('change',{bubbles:true}));
                  };
                  if (!pass && !user) return {filled:false,reason:'No visible login fields were found.'};
                  if (user) set(user,data.username);
                  if (pass) set(pass,data.password);
                  return {filled:true,username:!!user,password:!!pass};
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

    private void ApplyBrowserCookies(JsonElement message)
    {
        try
        {
            var core = AppView.CoreWebView2 ?? throw new InvalidOperationException(
                "Open a website in the LifeLink browser before applying a session.");
            if (!Uri.TryCreate(core.Source, UriKind.Absolute, out var current) ||
                current.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("The current LifeLink browser page is not an HTTP(S) website.");

            if (!message.TryGetProperty("cookies", out var cookies) ||
                cookies.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("No cookie records were supplied.");

            var manager = core.CookieManager;
            var sessionHost = string.IsNullOrWhiteSpace(_activeWebsiteOrigin) ? current.Host : _activeWebsiteOrigin;
            var applied = 0;
            var skipped = 0;
            foreach (var item in cookies.EnumerateArray().Take(2000))
            {
                var name = GetString(item, "name");
                var value = GetString(item, "value");
                var domain = GetString(item, "domain").Trim().TrimStart('.');
                var path = GetString(item, "path");
                if (string.IsNullOrWhiteSpace(name) || name.Length > 256 ||
                    name.Any(char.IsWhiteSpace) || value.Length > 4096 ||
                    string.IsNullOrWhiteSpace(domain) || domain.Length > 255 ||
                    !(sessionHost.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                      sessionHost.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)) ||
                    !domain.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-'))
                {
                    skipped++;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(path) || !path.StartsWith('/')) path = "/";
                var hostOnly = item.TryGetProperty("hostOnly", out var hostOnlyValue) &&
                               hostOnlyValue.ValueKind == JsonValueKind.True;
                var cookieDomain = hostOnly ? domain : "." + domain;
                var cookie = manager.CreateCookie(name, value, cookieDomain, path);
                cookie.IsSecure = item.TryGetProperty("secure", out var secure) &&
                                  secure.ValueKind == JsonValueKind.True;
                cookie.IsHttpOnly = item.TryGetProperty("httpOnly", out var httpOnly) &&
                                    httpOnly.ValueKind == JsonValueKind.True;
                var sameSiteText = GetString(item, "sameSite");
                var normalizedSameSite = sameSiteText.Equals("no_restriction", StringComparison.OrdinalIgnoreCase)
                    ? "None" : sameSiteText;
                if (Enum.TryParse<CoreWebView2CookieSameSiteKind>(normalizedSameSite, true, out var sameSite))
                    cookie.SameSite = sameSite;
                if (item.TryGetProperty("expirationDate", out var expiry) &&
                    expiry.TryGetDouble(out var seconds) && seconds > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                {
                    try { cookie.Expires = DateTimeOffset.FromUnixTimeSeconds((long)seconds).UtcDateTime; }
                    catch (ArgumentOutOfRangeException) { }
                }
                try
                {
                    manager.AddOrUpdateCookie(cookie);
                    applied++;
                }
                catch
                {
                    skipped++;
                }
            }

            Uri? returnTarget = null;
            var returnUrlText = GetString(message, "returnUrl");
            if (!string.IsNullOrWhiteSpace(returnUrlText))
            {
                if (!TryGetSafeWebUri(returnUrlText, out var parsedReturn) ||
                    !(sessionHost.Equals(parsedReturn.Host, StringComparison.OrdinalIgnoreCase) ||
                      sessionHost.EndsWith("." + parsedReturn.Host, StringComparison.OrdinalIgnoreCase) ||
                      parsedReturn.Host.EndsWith("." + sessionHost, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("The captured sign-in return URL must remain on the current website's domain.");
                returnTarget = parsedReturn;
            }

            if (applied == 0 && returnTarget is null)
                throw new InvalidOperationException("No compatible cookies matched the current website. Check that you are on the same site as the captured session.");

            if (returnTarget is not null)
            {
                _pendingAuthCallbackUrl = returnTarget.AbsoluteUri;
                core.Navigate(returnTarget.AbsoluteUri);
            }
            else
                core.Reload();
            StatusText.Text = "Applied " + applied + " site cookie(s) to the LifeLink browser" +
                              (skipped > 0 ? " · " + skipped + " skipped" : "") +
                              " · website reloaded";
            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                type = "lifelink.browserCookiesApplied",
                applied,
                skipped
            }));
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not apply browser cookies: " + ex.Message;
            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                type = "lifelink.browserCookiesApplied",
                applied = 0,
                skipped = 0,
                error = ex.Message
            }));
        }
    }

    private async Task ExportWebsiteCookiesAsync(string requestId)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(requestId) || requestId.Length > 100)
                throw new InvalidOperationException("The cookie export request identifier is invalid.");
            var core = AppView.CoreWebView2 ?? throw new InvalidOperationException(
                "Open a website in the LifeLink browser before exporting its session.");
            if (!Uri.TryCreate(core.Source, UriKind.Absolute, out var current) ||
                current.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("The current LifeLink browser page is not an HTTP(S) website.");

            var cookies = await core.CookieManager.GetCookiesAsync(current.AbsoluteUri);
            var items = cookies.Take(2000).Select(cookie => new
            {
                id = "webview2-" + cookie.Name + "-" + cookie.Domain + cookie.Path,
                kind = "cookie",
                title = cookie.Name,
                url = current.GetLeftPart(UriPartial.Authority) + "/",
                name = cookie.Name,
                value = cookie.Value,
                domain = cookie.Domain.TrimStart('.'),
                path = cookie.Path,
                hostOnly = !cookie.Domain.StartsWith(".", StringComparison.Ordinal),
                secure = cookie.IsSecure,
                httpOnly = cookie.IsHttpOnly,
                session = cookie.IsSession,
                sameSite = cookie.SameSite.ToString() switch { "None" => "no_restriction", "Lax" => "lax", "Strict" => "strict", _ => "unspecified" },
                expirationDate = cookie.IsSession ? (double?)null : new DateTimeOffset(cookie.Expires).ToUnixTimeSeconds()
            }).ToArray();

            var payload = JsonSerializer.Serialize(new
            {
                type = "lifelink.websiteCookiesResult",
                requestId,
                url = current.AbsoluteUri,
                items,
                warnings = Array.Empty<string>()
            });
            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(payload);
            StatusText.Text = "Exported " + items.Length + " LifeLink website cookie(s) to the encrypted vault workspace";
        }
        catch (Exception ex)
        {
            var payload = JsonSerializer.Serialize(new
            {
                type = "lifelink.websiteCookiesResult",
                requestId,
                items = Array.Empty<object>(),
                warnings = new[] { "Website cookie export failed: " + ex.Message }
            });
            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(payload);
            StatusText.Text = "Website cookie export failed: " + ex.Message;
        }
    }

    private void ImportBrowserData(JsonElement message)
    {
        try
        {
            var ids = new List<string>();
            if (message.TryGetProperty("profileIds", out var profileIds) &&
                profileIds.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in profileIds.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String &&
                        item.GetString() is { Length: > 0 } id)
                        ids.Add(id);
                }
            }

            var includeHistory = message.TryGetProperty("includeHistory", out var history) &&
                                 history.ValueKind == JsonValueKind.True;
            var result = DeviceInventory.ImportBrowserData(ids, includeHistory);
            // Persist the imported records in a Windows DPAPI-protected vault before
            // returning them to the workspace. The vault is scoped to this Windows user.
            var vault = BrowserVault.Store(_appDataDirectory, result.Items);
            var payload = JsonSerializer.Serialize(new
            {
                type = "lifelink.browserImportResult",
                vaultProtected = true,
                vaultItemCount = vault.Stored,
                profilesRead = result.ProfilesRead,
                items = result.Items.Select(item => new
                {
                    title = item.Title,
                    url = item.Url,
                    folder = item.Folder,
                    browser = item.Browser,
                    profile = item.Profile,
                    kind = item.Kind,
                    lastVisitedAt = item.LastVisitedAt
                }),
                warnings = result.Warnings
            }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(payload);
            StatusText.Text = "Browser data encrypted in the local vault · " + vault.Stored +
                              " item(s) across " + result.ProfilesRead + " profile(s)";
        }
        catch (Exception ex)
        {
            var payload = JsonSerializer.Serialize(new
            {
                type = "lifelink.browserImportResult",
                profilesRead = 0,
                items = Array.Empty<object>(),
                warnings = new[] { "Browser import failed: " + ex.Message }
            });
            LifeLinkView.CoreWebView2?.PostWebMessageAsJson(payload);
            StatusText.Text = "Browser import failed: " + ex.Message;
        }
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
            AppView.CoreWebView2?.Navigate(target.AbsoluteUri);
            StatusText.Text = "Opened link in the current LifeLink browser";
        }
    }

    private async Task CreatePopupAsync(
        Uri target,
        CoreWebView2NewWindowRequestedEventArgs args,
        CoreWebView2Deferral deferral)
    {
        try
        {
            if (_environment is null) throw new InvalidOperationException("The browser environment is not ready.");
            var popup = new BrowserPopupWindow(
                _environment,
                target,
                (window, destination) => Dispatcher.BeginInvoke(() =>
                {
                    window.Close();
                    ReturnToLifeLink(destination.AbsoluteUri);
                }, DispatcherPriority.Normal),
                (window, destination) => Dispatcher.BeginInvoke(() =>
                {
                    window.Close();
                    // Preserve the parent website pane while its sign-in popup
                    // is completed in the system browser.
                    LifeLinkView.Visibility = Visibility.Visible;
                    AppOverlayCanvas.Visibility = Visibility.Visible;
                    AppOverlayScrim.Visibility = Visibility.Visible;
                    SetToolbarVisible(true);
                    StatusText.Text = "Sign-in opened in your default browser · return here to continue";
                }, DispatcherPriority.Normal));
            popup.Owner = this;
            await popup.InitializeAsync();
            args.NewWindow = popup.PopupView.CoreWebView2;
            args.Handled = true;
            popup.Show();
        }
        catch (Exception ex)
        {
            args.Handled = true;
            StatusText.Text = "The popup could not open inside LifeLink: " + ex.Message;
            TryOpenSystemBrowser(target.AbsoluteUri);
        }
        finally
        {
            deferral.Complete();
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
        BackButton.IsEnabled = core.CanGoBack;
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
        if (AppView.CoreWebView2?.CanGoBack == true) AppView.CoreWebView2.GoBack();
        UpdateNavigationButtons();
    }

    private void Forward_Click(object sender, RoutedEventArgs e)
    {
        if (AppView.CoreWebView2?.CanGoForward == true) AppView.CoreWebView2.GoForward();
        UpdateNavigationButtons();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => AppView.CoreWebView2?.Reload();

    private void FillLogin_Click(object sender, RoutedEventArgs e)
    {
        if (!_shellReady || LifeLinkView.CoreWebView2 is null)
        {
            StatusText.Text = "LifeLink workspace is not ready for vault autofill";
            return;
        }

        LifeLinkView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
        {
            type = "lifelink.requestCredentialFill"
        }));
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

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        try
        {
            _toolbarHideTimer.Stop();
            LifeLinkView.Dispose();
            AppView.Dispose();
        }
        catch { }
    }
}
