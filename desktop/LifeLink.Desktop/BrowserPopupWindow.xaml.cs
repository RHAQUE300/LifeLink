using System.Diagnostics;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace LifeLink.Desktop;

public partial class BrowserPopupWindow : Window
{
    private readonly CoreWebView2Environment _environment;
    private readonly Uri _initialUri;
    private readonly Action<BrowserPopupWindow, Uri>? _lifeLinkReturn;
    private readonly Func<Uri, bool>? _siteDataConsent;

    public BrowserPopupWindow(
        CoreWebView2Environment environment,
        Uri initialUri,
        Action<BrowserPopupWindow, Uri>? lifeLinkReturn = null,
        Func<Uri, bool>? siteDataConsent = null)
    {
        InitializeComponent();
        _environment = environment;
        _initialUri = initialUri;
        _lifeLinkReturn = lifeLinkReturn;
        _siteDataConsent = siteDataConsent;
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

            // Keep normal links and redirects inside the persistent WebView2 profile,
            // but require the same per-origin site-data consent as the main viewer.
            if (uri.AbsoluteUri.Equals("about:blank", StringComparison.OrdinalIgnoreCase))
                return;
            if (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            {
                if (_siteDataConsent is not null && !_siteDataConsent(uri)) args.Cancel = true;
                return;
            }

            args.Cancel = true;
            if (uri.Scheme is "mailto" or "tel")
                TryOpenExternal(uri.AbsoluteUri);
        };
        PopupView.CoreWebView2.SourceChanged += (_, _) => UpdateAddress();
        PopupView.CoreWebView2.NewWindowRequested += (_, args) =>
        {
            Uri target;
            if (string.Equals(args.Uri, "about:blank", StringComparison.OrdinalIgnoreCase))
                target = new Uri("about:blank");
            else if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out target) ||
                     (target.Scheme != Uri.UriSchemeHttp && target.Scheme != Uri.UriSchemeHttps))
            {
                args.Handled = true;
                return;
            }

            if (!target.AbsoluteUri.Equals("about:blank", StringComparison.OrdinalIgnoreCase) &&
                _siteDataConsent is not null && !_siteDataConsent(target))
            {
                args.Handled = true;
                return;
            }

            var deferral = args.GetDeferral();
            _ = CreateChildPopupAsync(target, args, deferral);
        };
        PopupView.CoreWebView2.Navigate(_initialUri.AbsoluteUri);
        UpdateAddress();
    }

    private async Task CreateChildPopupAsync(
        Uri target, CoreWebView2NewWindowRequestedEventArgs args, CoreWebView2Deferral deferral)
    {
        try
        {
            var child = new BrowserPopupWindow(_environment, target, _lifeLinkReturn, _siteDataConsent)
            {
                Owner = this
            };
            await child.InitializeAsync();
            args.NewWindow = child.PopupView.CoreWebView2;
            args.Handled = true;
            child.Show();
        }
        catch
        {
            args.Handled = true;
            if (target.Scheme == Uri.UriSchemeHttp || target.Scheme == Uri.UriSchemeHttps)
                TryOpenExternal(target.AbsoluteUri);
        }
        finally
        {
            deferral.Complete();
        }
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
