using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace LifeLink.Desktop;

public partial class MainWindow : Window
{
    private const string LifeLinkUrl = "https://rhaque300.github.io/LifeLink/";
    private static readonly Uri LifeLinkRoot = new(LifeLinkUrl);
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
    private string _activeAppName = "App";
    private bool _shellReady;
    private bool _initializing;
    private bool _appPaneMaximized;
    private bool _appViewConfigured;
    private Rect _appPaneRestoreBounds;
    private Point _appDragStart;
    private double _appDragLeft;
    private double _appDragTop;
    private bool _appDragging;
    private readonly DispatcherTimer _chromeAutoHideTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    public MainWindow()
    {
        InitializeComponent();
        Title = "LifeLink";
        _chromeAutoHideTimer.Tick += (_, _) => HideAppChrome();
        _profileDirectory = Path.Combine(_appDataDirectory, "WebView2");
        _recoveryProfileDirectory = Path.Combine(_appDataDirectory, "WebView2-Recovery");
        _profileRecoveryMarker = Path.Combine(_appDataDirectory, "use-recovery-profile");
        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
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
            AppToolbar.Visibility = Visibility.Visible;
            ChromeRevealZone.Visibility = Visibility.Collapsed;
            StatusText.Text = "LifeLink ready · native website viewer available" +
                (_usingRecoveryProfile ? " · recovery profile" : " · saved profile");
            LifeLinkView.CoreWebView2.Navigate(LifeLinkUrl);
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
        core.NavigationCompleted += (_, args) =>
        {
            if (args.IsSuccess)
                StatusText.Text = "LifeLink ready · " + LifeLinkRoot.Host;
            else
                StatusText.Text = "LifeLink could not finish loading · " + args.WebErrorStatus;
        };
        core.NewWindowRequested += (_, args) =>
        {
            // Pop-ups from the LifeLink shell open in the system browser. The native
            // website surface handles its own pop-ups through the shared WebView2 profile.
            args.Handled = true;
            if (TryGetSafeWebUri(args.Uri, out var popupTarget))
                TryOpenSystemBrowser(popupTarget.AbsoluteUri);
        };
    }

    private void ConfigureAppView()
    {
        var core = AppView.CoreWebView2;
        ConfigureCommonSettings(core, enableBridge: false);
        core.NavigationStarting += App_NavigationStarting;
        core.SourceChanged += (_, _) => UpdateAppAddress();
        core.NavigationCompleted += (_, args) =>
        {
            UpdateAppAddress();
            StatusText.Text = args.IsSuccess
                ? _activeAppName + " · page loaded"
                : _activeAppName + " · navigation error: " + args.WebErrorStatus;
            UpdateNavigationButtons();
        };
        core.NewWindowRequested += (_, args) => HandlePopupRequest(args);
        core.PermissionRequested += App_PermissionRequested;
        core.DownloadStarting += (_, args) =>
        {
            StatusText.Text = "Download requested · WebView2 will use the Windows download flow";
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

                case "lifelink.openWebApp":
                    OpenWebApp(
                        GetString(root, "url"),
                        GetString(root, "name"),
                        GetString(root, "returnUrl"));
                    break;

                case "lifelink.launchLocalApp":
                    LaunchLocalApp(GetString(root, "appId"));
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
            version = 1,
            runtime = "WebView2",
            nativeWebsiteViewer = _environment is not null,
            localApps = _localApps.Select(app => new
            {
                id = app.Id,
                name = app.Name,
                category = app.Category,
                detail = app.Detail
            })
        });
        LifeLinkView.CoreWebView2.PostWebMessageAsJson(payload);
    }

    private void LifeLink_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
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
        _activeAppName = string.IsNullOrWhiteSpace(name)
            ? target.Host
            : name.Trim()[..Math.Min(name.Trim().Length, 80)];

        try
        {
            if (_environment is null)
                throw new InvalidOperationException("The LifeLink browser environment is not ready.");

            AppOverlayCanvas.Visibility = Visibility.Visible;
            AppOverlayScrim.Visibility = Visibility.Visible;
            AppPane.Visibility = Visibility.Visible;
            AppView.Visibility = Visibility.Visible;
            LifeLinkView.Visibility = Visibility.Visible;

            // The original website is rendered directly by WebView2, not by copied DOM.
            await AppView.EnsureCoreWebView2Async(_environment)
                .WaitAsync(TimeSpan.FromSeconds(BrowserInitializationTimeoutSeconds));

            if (!_appViewConfigured)
            {
                ConfigureAppView();
                _appViewConfigured = true;
            }

            AppTitleText.Text = _activeAppName;
            AppUrlText.Text = target.Host;
            if (!_appPaneMaximized) PositionAppPane(center: true);
            ShowAppChrome(scheduleHide: true);
            AppView.CoreWebView2.Navigate(target.AbsoluteUri);
            UpdateNavigationButtons();
            StatusText.Text = "Running " + _activeAppName + " in LifeLink's native website surface…";
        }
        catch (Exception ex)
        {
            _chromeAutoHideTimer.Stop();
            AppPane.Visibility = Visibility.Collapsed;
            AppOverlayCanvas.Visibility = Visibility.Collapsed;
            AppOverlayScrim.Visibility = Visibility.Collapsed;
            StatusText.Text = "The native website surface could not open " + _activeAppName + ": " + ex.Message;
            TryOpenSystemBrowser(target.AbsoluteUri);
        }
    }

    private void ReturnToLifeLink(string? destination = null)
    {
        var redirectedBackToLifeLink = IsLifeLinkShellUri(destination);
        var target = redirectedBackToLifeLink ? destination! : _returnUrl;
        if (!IsLifeLinkShellUri(target)) target = LifeLinkUrl;

        _chromeAutoHideTimer.Stop();
        AppToolbar.Visibility = Visibility.Visible;
        ChromeRevealZone.Visibility = Visibility.Collapsed;
        AppPane.Visibility = Visibility.Collapsed;
        AppOverlayCanvas.Visibility = Visibility.Collapsed;
        AppOverlayScrim.Visibility = Visibility.Collapsed;
        _appPaneMaximized = false;
        MaximizeButton.Content = "□";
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
        // A number of legitimate sign-in/payment flows open about:blank first
        // and navigate the new window after JavaScript has initialised it.
        // Allow that exact empty document, but no other non-HTTP(S) schemes.
        Uri target;
        if (string.Equals(args.Uri, "about:blank", StringComparison.OrdinalIgnoreCase))
            target = new Uri("about:blank");
        else if (!TryGetSafeWebUri(args.Uri, out target))
        {
            args.Handled = true;
            return;
        }

        // Use the same local WebView2 environment/profile for real popup flows.
        // Popups never receive the LifeLink native message bridge.
        var deferral = args.GetDeferral();
        _ = CreatePopupAsync(target, args, deferral);
    }

    private async Task CreatePopupAsync(
        Uri target,
        CoreWebView2NewWindowRequestedEventArgs args,
        CoreWebView2Deferral deferral)
    {
        try
        {
            if (_environment is null) throw new InvalidOperationException("The browser environment is not ready.");
            var popup = new BrowserPopupWindow(_environment, target, (window, destination) =>
                Dispatcher.BeginInvoke(() =>
                {
                    window.Close();
                    ReturnToLifeLink(destination.AbsoluteUri);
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

    private void ShowAppChrome(bool scheduleHide)
    {
        if (AppPane.Visibility != Visibility.Visible) return;
        _chromeAutoHideTimer.Stop();
        AppToolbar.Visibility = Visibility.Visible;
        ChromeRevealZone.Visibility = Visibility.Collapsed;
        if (scheduleHide) _chromeAutoHideTimer.Start();
    }

    private void HideAppChrome(bool force = false)
    {
        if (AppPane.Visibility != Visibility.Visible || _appDragging ||
            (!force && (AppToolbar.IsMouseOver || AppToolbar.IsKeyboardFocusWithin)))
            return;
        AppToolbar.Visibility = Visibility.Collapsed;
        ChromeRevealZone.Visibility = Visibility.Visible;
    }

    private void ChromeRevealZone_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        ShowAppChrome(scheduleHide: true);
    }

    private void AppToolbar_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _chromeAutoHideTimer.Stop();
        ShowAppChrome(scheduleHide: false);
    }

    private void AppToolbar_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        ShowAppChrome(scheduleHide: true);
    }

    private void AppView_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var point = e.GetPosition(AppPane);
        if (point.Y <= 14 && AppToolbar.Visibility != Visibility.Visible)
            ShowAppChrome(scheduleHide: true);
    }

    private void HideAppChrome_Click(object sender, RoutedEventArgs e)
    {
        _chromeAutoHideTimer.Stop();
        HideAppChrome(force: true);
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

    private void AppOverlayCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_appPaneMaximized)
        {
            AppPane.Width = Math.Max(520, AppOverlayCanvas.ActualWidth - 28);
            AppPane.Height = Math.Max(360, AppOverlayCanvas.ActualHeight - 28);
            Canvas.SetLeft(AppPane, 14);
            Canvas.SetTop(AppPane, 14);
        }
        else
        {
            PositionAppPane(center: false);
        }
    }

    private void PositionAppPane(bool center)
    {
        var width = AppOverlayCanvas.ActualWidth;
        var height = AppOverlayCanvas.ActualHeight;
        if (width <= 0 || height <= 0) return;
        AppPane.Width = Math.Min(1080, Math.Max(520, width - 48));
        AppPane.Height = Math.Min(760, Math.Max(360, height - 48));
        var left = center ? (width - AppPane.Width) / 2 : Canvas.GetLeft(AppPane);
        var top = center ? (height - AppPane.Height) / 2 : Canvas.GetTop(AppPane);
        if (double.IsNaN(left)) left = (width - AppPane.Width) / 2;
        if (double.IsNaN(top)) top = (height - AppPane.Height) / 2;
        Canvas.SetLeft(AppPane, Math.Clamp(left, 0, Math.Max(0, width - AppPane.Width)));
        Canvas.SetTop(AppPane, Math.Clamp(top, 0, Math.Max(0, height - AppPane.Height)));
    }

    private void AppToolbar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton != System.Windows.Input.MouseButton.Left || _appPaneMaximized) return;
        if (e.OriginalSource is System.Windows.Controls.Button) return;
        _appDragging = true;
        _appDragStart = e.GetPosition(AppOverlayCanvas);
        _appDragLeft = Canvas.GetLeft(AppPane);
        _appDragTop = Canvas.GetTop(AppPane);
        AppToolbar.CaptureMouse();
        e.Handled = true;
    }

    private void AppToolbar_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_appDragging || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
        var current = e.GetPosition(AppOverlayCanvas);
        var left = _appDragLeft + current.X - _appDragStart.X;
        var top = _appDragTop + current.Y - _appDragStart.Y;
        Canvas.SetLeft(AppPane, Math.Clamp(left, 0, Math.Max(0, AppOverlayCanvas.ActualWidth - AppPane.Width)));
        Canvas.SetTop(AppPane, Math.Clamp(top, 0, Math.Max(0, AppOverlayCanvas.ActualHeight - AppPane.Height)));
    }

    private void AppToolbar_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _appDragging = false;
        AppToolbar.ReleaseMouseCapture();
    }

    private void MaximizeAppPane_Click(object sender, RoutedEventArgs e)
    {
        if (!_appPaneMaximized)
        {
            _appPaneRestoreBounds = new Rect(Canvas.GetLeft(AppPane), Canvas.GetTop(AppPane), AppPane.Width, AppPane.Height);
            _appPaneMaximized = true;
            MaximizeButton.Content = "❐";
            PositionAppPane(center: false);
            AppPane.Width = Math.Max(520, AppOverlayCanvas.ActualWidth - 28);
            AppPane.Height = Math.Max(360, AppOverlayCanvas.ActualHeight - 28);
            Canvas.SetLeft(AppPane, 14);
            Canvas.SetTop(AppPane, 14);
        }
        else
        {
            _appPaneMaximized = false;
            MaximizeButton.Content = "□";
            AppPane.Width = _appPaneRestoreBounds.Width;
            AppPane.Height = _appPaneRestoreBounds.Height;
            Canvas.SetLeft(AppPane, _appPaneRestoreBounds.X);
            Canvas.SetTop(AppPane, _appPaneRestoreBounds.Y);
            PositionAppPane(center: false);
        }
    }

    private void AppResizeThumb_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (_appPaneMaximized) return;
        var maxWidth = Math.Max(520, AppOverlayCanvas.ActualWidth - Canvas.GetLeft(AppPane));
        var maxHeight = Math.Max(360, AppOverlayCanvas.ActualHeight - Canvas.GetTop(AppPane));
        AppPane.Width = Math.Clamp(AppPane.Width + e.HorizontalChange, 520, maxWidth);
        AppPane.Height = Math.Clamp(AppPane.Height + e.VerticalChange, 360, maxHeight);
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

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        AppView.CoreWebView2?.Reload();
    }

    private void Return_Click(object sender, RoutedEventArgs e) => ReturnToLifeLink();

    private void OpenInBrowser_Click(object sender, RoutedEventArgs e)
    {
        var current = AppView.Source?.AbsoluteUri;
        if (!string.IsNullOrWhiteSpace(current)) TryOpenSystemBrowser(current);
    }

    private void UpdateAppAddress()
    {
        if (AppView.Source is null) return;
        AppUrlText.Text = AppView.Source.Host;
        UpdateNavigationButtons();
    }

    private void UpdateNavigationButtons()
    {
        BackButton.IsEnabled = AppView.CoreWebView2?.CanGoBack == true;
        ForwardButton.IsEnabled = AppView.CoreWebView2?.CanGoForward == true;
    }

    private static bool TryGetSafeWebUri(string raw, out Uri target)
    {
        if (Uri.TryCreate(raw, UriKind.Absolute, out var parsed) &&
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

    private static void TryOpenSystemBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // The status text remains the recovery path; do not execute any
            // arbitrary command or scheme supplied by a website.
        }
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _chromeAutoHideTimer.Stop();
        try
        {
            LifeLinkView.Dispose();
            AppView.Dispose();
        }
        catch { }
    }
}
