using System.Diagnostics;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace LifeLink.Desktop;

public partial class BrowserPopupWindow : Window
{
    private readonly CoreWebView2Environment _environment;
    private readonly Uri _initialUri;
    private readonly Action<BrowserPopupWindow, Uri>? _lifeLinkReturn;

    public BrowserPopupWindow(
        CoreWebView2Environment environment,
        Uri initialUri,
        Action<BrowserPopupWindow, Uri>? lifeLinkReturn = null)
    {
        InitializeComponent();
        _environment = environment;
        _initialUri = initialUri;
        _lifeLinkReturn = lifeLinkReturn;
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
        PopupView.CoreWebView2.NewWindowRequested += (_, args) =>
        {
            var raw = args.Uri;
            Uri target;
            if (string.Equals(raw, "about:blank", StringComparison.OrdinalIgnoreCase))
                target = new Uri("about:blank");
            else if (!TryGetSafeWebUri(raw, out target))
            {
                args.Handled = true;
                return;
            }

            var deferral = args.GetDeferral();
            _ = OpenChildPopupAsync(args, deferral, target);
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

    private async Task OpenChildPopupAsync(
        CoreWebView2NewWindowRequestedEventArgs args,
        CoreWebView2Deferral deferral,
        Uri target)
    {
        try
        {
            var child = new BrowserPopupWindow(_environment, target, (window, destination) =>
            {
                window.Close();
                Close();
                _lifeLinkReturn?.Invoke(this, destination);
            });
            child.Owner = this;
            await child.InitializeAsync();
            args.NewWindow = child.PopupView.CoreWebView2;
            args.Handled = true;
            child.Show();
        }
        catch
        {
            // Keep the failure inside LifeLink; never launch an external browser
            // as an automatic fallback for a login or popup flow.
            args.Handled = true;
        }
        finally
        {
            deferral.Complete();
        }
    }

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
