using System.Windows;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;

namespace LifeLink.Desktop;

public partial class App : Application
{
    private const string LifeLinkApplicationUserModelId = "RHAQUE300.LifeLink";

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    private Mutex? _instanceMutex;
    private readonly CancellationTokenSource _protocolShutdown = new();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Use a stable Windows identity so the title bar and taskbar group as LifeLink.
        try
        {
            var appIdResult = SetCurrentProcessExplicitAppUserModelID(LifeLinkApplicationUserModelId);
            if (appIdResult != 0)
                System.Diagnostics.Debug.WriteLine($"LifeLink Windows app identity could not be set (HRESULT 0x{appIdResult:X8}).");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("LifeLink Windows app identity registration failed: " + ex.Message);
        }

        var initialUri = DesktopProtocolRouter.GetSupportedLaunchUri(e.Args);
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
