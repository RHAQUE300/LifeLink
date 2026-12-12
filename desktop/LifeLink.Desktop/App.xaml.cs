using System.Windows;
using System.Threading;
using System.Threading.Tasks;
using Velopack;

namespace LifeLink.Desktop;

public partial class App : Application
{
    private static string[] _startupArguments = Array.Empty<string>();
    private Mutex? _instanceMutex;

    // Run Velopack before WPF creates windows or WebView2 resources. Its hook
    // arguments are handled here, before normal application startup continues.
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().Run();
        _startupArguments = args;

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
    private readonly CancellationTokenSource _protocolShutdown = new();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var initialUri = DesktopProtocolRouter.GetSupportedLaunchUri(_startupArguments);
        if (!DesktopProtocolRouter.TryBecomePrimary(out _instanceMutex))
        {
            try
            {
                await DesktopProtocolRouter.ForwardToPrimaryAsync(initialUri, _protocolShutdown.Token);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "LifeLink is already running",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Shutdown();
            return;
        }

        try { DesktopProtocolRouter.RegisterForCurrentUser(); }
        catch (Exception ex)
        {
            // Protocol registration is a convenience; it must never prevent the
            // desktop app from starting when a managed-device policy blocks HKCU writes.
            System.Diagnostics.Debug.WriteLine("LifeLink URL protocol registration failed: " + ex.Message);
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (initialUri is not null)
            window.HandleProtocolLaunch(initialUri);

        _ = DesktopProtocolRouter.RunServerAsync(
            uri => Dispatcher.BeginInvoke(() => window.HandleProtocolLaunch(uri)),
            _protocolShutdown.Token);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _protocolShutdown.Cancel();
        try { _instanceMutex?.ReleaseMutex(); } catch { }
        _instanceMutex?.Dispose();
        _protocolShutdown.Dispose();
        base.OnExit(e);
    }
}
