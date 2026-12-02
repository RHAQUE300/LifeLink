using System.Diagnostics;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace LifeLink.Desktop;

public partial class BrowserPopupWindow : Window
{
    private readonly CoreWebView2Environment _environment;
    private readonly Uri _initialUri;

    public BrowserPopupWindow(CoreWebView2Environment environment, Uri initialUri)
    {
        InitializeComponent();
        _environment = environment;
        _initialUri = initialUri;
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
            if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) ||
                !(uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                args.Cancel = true;
                if (uri is not null && uri.Scheme is "mailto" or "tel")
                    TryOpenExternal(uri.AbsoluteUri);
            }
        };
        PopupView.CoreWebView2.SourceChanged += (_, _) => UpdateAddress();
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
