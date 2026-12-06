using System.Diagnostics;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace LifeLink.Desktop;

public partial class BrowserPopupWindow : Window
{
    private readonly CoreWebView2Environment _environment;
    private readonly Uri _initialUri;
    private readonly Action<BrowserPopupWindow, Uri>? _lifeLinkReturn;
    private readonly Action<BrowserPopupWindow, Uri>? _signInDetected;
    private bool _signInRedirected;

    public BrowserPopupWindow(
        CoreWebView2Environment environment,
        Uri initialUri,
        Action<BrowserPopupWindow, Uri>? lifeLinkReturn = null,
        Action<BrowserPopupWindow, Uri>? signInDetected = null)
    {
        InitializeComponent();
        _environment = environment;
        _initialUri = initialUri;
        _lifeLinkReturn = lifeLinkReturn;
        _signInDetected = signInDetected;
    }

    public async Task InitializeAsync()
    {
        await PopupView.EnsureCoreWebView2Async(_environment);
        PopupView.CoreWebView2.Settings.IsWebMessageEnabled = false;
        PopupView.CoreWebView2.Settings.AreDevToolsEnabled = false;
        PopupView.CoreWebView2.Settings.IsStatusBarEnabled = false;
        PopupView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
        PopupView.CoreWebView2.NavigationStarting += (_, args) =>
        {
            if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri))
            {
                args.Cancel = true;
                return;
            }

            if (IsLifeLinkShellUri(uri))
            {
                args.Cancel = true;
                _lifeLinkReturn?.Invoke(this, uri);
                return;
            }

            if (BrowserNavigationPolicy.IsLikelySignInUrl(uri))
            {
                args.Cancel = true;
                RedirectSignIn(uri);
                return;
            }

            // This popup is intentionally unprivileged. Allow only the initial
            // blank document and standard web navigation.
            if (uri.AbsoluteUri.Equals("about:blank", StringComparison.OrdinalIgnoreCase) ||
                uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                return;

            args.Cancel = true;
            if (uri.Scheme is "mailto" or "tel")
                TryOpenExternal(uri.AbsoluteUri);
        };
        PopupView.CoreWebView2.SourceChanged += (_, _) => UpdateAddress();
        PopupView.CoreWebView2.NavigationCompleted += async (_, args) =>
        {
            if (!args.IsSuccess || _signInRedirected) return;
            try
            {
                var result = await PopupView.CoreWebView2.ExecuteScriptAsync(
                    BrowserNavigationPolicy.SignInFormDetectionScript);
                if (string.Equals(result, "true", StringComparison.OrdinalIgnoreCase) &&
                    PopupView.Source is Uri current)
                    RedirectSignIn(current);
            }
            catch { }
        };
        PopupView.CoreWebView2.NewWindowRequested += (_, args) =>
        {
            args.Handled = true;
            if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                TryOpenExternal(uri.AbsoluteUri);
        };
        PopupView.CoreWebView2.Navigate(_initialUri.AbsoluteUri);
        UpdateAddress();
    }

    private static bool IsLifeLinkShellUri(Uri uri)
    {
        var path = uri.AbsolutePath;
        var isLifeLinkPath = path.Equals("/LifeLink", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/LifeLink/", StringComparison.OrdinalIgnoreCase);
        return uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
            uri.Host.Equals("rhaque300.github.io", StringComparison.OrdinalIgnoreCase) &&
            isLifeLinkPath;
    }

    private void RedirectSignIn(Uri uri)
    {
        if (_signInRedirected) return;
        _signInRedirected = true;
        TryOpenExternal(uri.AbsoluteUri);
        _signInDetected?.Invoke(this, uri);
        if (_signInDetected is null) Close();
    }

    private void UpdateAddress()
    {
        if (PopupView.Source is not null) PopupAddress.Text = PopupView.Source.AbsoluteUri;
    }

    private void OpenInBrowser_Click(object sender, RoutedEventArgs e)
    {
        if (PopupView.Source is not null) TryOpenExternal(PopupView.Source.AbsoluteUri);
    }

    private static void TryOpenExternal(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }
}
