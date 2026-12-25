using System.IO;
using System.Windows;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Velopack;

namespace LifeLink.Desktop;

public partial class App : Application
{
    private const string LifeLinkApplicationUserModelId = "RHAQUE300.LifeLink";

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    private static string[] _startupArguments = Array.Empty<string>();
    private Mutex? _instanceMutex;
    private readonly CancellationTokenSource _protocolShutdown = new();

    // Keep Velopack first: it must process update/install hooks before WPF owns
    // windows, browser resources, or the background agent.
    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
            StartupDiagnostics.Write("Unhandled AppDomain exception", eventArgs.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, eventArgs) =>
        {
            StartupDiagnostics.Write("Unobserved task exception", eventArgs.Exception);
            eventArgs.SetObserved();
        };

        StartupDiagnostics.Write(
            $"Process entry. Executable={Environment.ProcessPath ?? "(unknown)"}; BaseDirectory={AppContext.BaseDirectory}; Architecture={RuntimeInformation.ProcessArchitecture}");

        try
        {
            VelopackApp.Build().Run();
            StartupDiagnostics.Write("Velopack startup hooks completed.");
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Velopack startup hooks failed.", ex);
            ShowStartupFailure(ex);
            return;
        }

        try
        {
            // Every Windows Velopack full release carries the architecture-matched,
            // signature-verified OpenVPN MSI. Apply/verify it before LifeLink starts.
            OpenVpnDependencyInstaller.EnsureInstalled();
        }
        catch (Exception ex)
        {
            // OpenVPN only powers the VPN Gate and imported OpenVPN profile paths.
            // It is not a workspace prerequisite: a failed or declined OpenVPN
            // repair must not prevent LifeLink or the WireGuard engine from starting.
            StartupDiagnostics.Write("OpenVPN is unavailable; its provider options will remain disabled until the runtime is repaired. Continuing LifeLink startup.", ex);
        }

        // WireGuard is an optional second engine. A cancelled optional install must
        // not stop LifeLink from starting or disable existing OpenVPN functionality.
        try { WireGuardDependencyInstaller.EnsureInstalled(); }
        catch (Exception ex) { StartupDiagnostics.Write("WireGuard dependency is unavailable; WireGuard profile imports will remain disabled until it is repaired. Continuing LifeLink startup.", ex); }

        try
        {
            var appIdResult = SetCurrentProcessExplicitAppUserModelID(LifeLinkApplicationUserModelId);
            if (appIdResult != 0)
                StartupDiagnostics.Write($"Windows AppUserModelID call returned HRESULT 0x{appIdResult:X8}.");
        }
        catch (Exception ex)
        {
            // App identity is cosmetic and must never prevent the desktop app starting.
            StartupDiagnostics.Write("Windows AppUserModelID registration failed.", ex);
        }

        _startupArguments = args;
        var appDataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LifeLink");
        BackgroundAgentBridge.EnsureAgentRunning(appDataDirectory, AppContext.BaseDirectory);

        try
        {
            var app = new App();
            app.DispatcherUnhandledException += (_, eventArgs) =>
                StartupDiagnostics.Write("Unhandled WPF dispatcher exception", eventArgs.Exception);
            app.InitializeComponent();
            StartupDiagnostics.Write("WPF application resources initialized.");
            app.Run();
            StartupDiagnostics.Write("WPF message loop ended.");
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Fatal exception while creating or running the WPF application.", ex);
            ShowStartupFailure(ex);
        }
    }

    private static void ShowStartupFailure(Exception exception)
    {
        try
        {
            MessageBox.Show(
                "LifeLink could not start.\n\n" + exception.Message +
                "\n\nA diagnostic log was written to:\n" + StartupDiagnostics.LogPath,
                "LifeLink startup error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch
        {
            // Logging remains available even if Windows cannot create a message box.
        }
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        StartupDiagnostics.Write("WPF OnStartup entered.");

        try
        {
            var initialUri = DesktopProtocolRouter.GetSupportedLaunchUri(_startupArguments);
            if (!DesktopProtocolRouter.TryBecomePrimary(out _instanceMutex))
            {
                StartupDiagnostics.Write("A primary LifeLink process already owns the single-instance mutex.");
                try
                {
                    await DesktopProtocolRouter.ForwardToPrimaryAsync(initialUri, _protocolShutdown.Token);
                }
                catch (Exception ex)
                {
                    StartupDiagnostics.Write("Could not forward activation to the primary process.", ex);
                    MessageBox.Show(ex.Message, "LifeLink is already running",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                Shutdown();
                return;
            }

            StartupDiagnostics.Write("Single-instance mutex acquired.");

            try { DesktopProtocolRouter.RegisterForCurrentUser(); }
            catch (Exception ex)
            {
                // Protocol registration is a convenience; it must never prevent the
                // desktop app from starting when a managed-device policy blocks HKCU writes.
                StartupDiagnostics.Write("LifeLink URL protocol registration failed.", ex);
            }

            StartupDiagnostics.Write("Creating the main window.");
            var window = new MainWindow();
            MainWindow = window;
            StartupDiagnostics.Write("Main window constructed; showing it.");
            window.Show();

            if (initialUri is not null)
                window.HandleProtocolLaunch(initialUri);

            _ = DesktopProtocolRouter.RunServerAsync(
                uri => Dispatcher.BeginInvoke(() => window.HandleProtocolLaunch(uri)),
                _protocolShutdown.Token);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Fatal exception during WPF OnStartup.", ex);
            MessageBox.Show(
                "LifeLink could not finish starting.\n\n" + ex.Message +
                "\n\nSee the diagnostic log:\n" + StartupDiagnostics.LogPath,
                "LifeLink startup error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        StartupDiagnostics.Write("WPF OnExit.");
        _protocolShutdown.Cancel();
        try { _instanceMutex?.ReleaseMutex(); } catch { }
        _instanceMutex?.Dispose();
        _protocolShutdown.Dispose();
        base.OnExit(e);
    }
}
