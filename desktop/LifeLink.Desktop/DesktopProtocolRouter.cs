using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace LifeLink.Desktop;

/// <summary>
/// Per-user LifeLink URL protocol registration and single-instance handoff.
/// The only accepted external route is lifelink://open/apps.
/// </summary>
internal static class DesktopProtocolRouter
{
    private const string Scheme = "lifelink";
    private static readonly string PipeName = "LifeLink.Protocol." +
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(Environment.UserName + "|" + Assembly.GetExecutingAssembly().Location)))[..20];

    public static string? GetSupportedLaunchUri(IEnumerable<string> arguments) =>
        arguments.FirstOrDefault(IsSupportedLaunchUri);

    public static bool IsSupportedLaunchUri(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            !uri.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase))
            return false;

        return uri.Host.Equals("open", StringComparison.OrdinalIgnoreCase) &&
               uri.AbsolutePath.Trim('/').Equals("apps", StringComparison.OrdinalIgnoreCase);
    }

    public static void RegisterForCurrentUser()
    {
        if (!OperatingSystem.IsWindows()) return;

        var processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath)) return;

        // Published builds have a native apphost. The dotnet-host fallback keeps
        // local development registration functional too.
        var executableName = Path.GetFileNameWithoutExtension(processPath);
        var command = executableName.Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? Quote(processPath) + " " + Quote(Assembly.GetExecutingAssembly().Location) + " \"%1\""
            : Quote(processPath) + " \"%1\"";

        using var scheme = Registry.CurrentUser.CreateSubKey(@"Software\Classes\lifelink", writable: true);
        if (scheme is null) return;
        scheme.SetValue("", "URL:LifeLink application link");
        scheme.SetValue("URL Protocol", "");
        using var icon = scheme.CreateSubKey("DefaultIcon");
        icon?.SetValue("", Quote(processPath) + ",0");
        using var commandKey = scheme.CreateSubKey(@"shell\open\command");
        commandKey?.SetValue("", command);
    }

    public static bool TryBecomePrimary(out Mutex mutex)
    {
        mutex = new Mutex(false, "Local\\LifeLink.Desktop." + PipeName);
        try { return mutex.WaitOne(0); }
        catch (AbandonedMutexException) { return true; }
    }

    public static async Task ForwardToPrimaryAsync(string? uri, CancellationToken cancellationToken)
    {
        var payload = IsSupportedLaunchUri(uri) ? uri! : "lifelink://open/apps";
        Exception? last = null;

        for (var attempt = 0; attempt < 8; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await using var client = new NamedPipeClientStream(
                    ".", PipeName, PipeDirection.Out, PipeOptions.Asynchronous);
                await client.ConnectAsync(900, cancellationToken);
                await using var writer = new StreamWriter(client, new UTF8Encoding(false), 1024, leaveOpen: true)
                { AutoFlush = true };
                await writer.WriteLineAsync(payload.AsMemory(), cancellationToken);
                return;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                last = ex;
                await Task.Delay(180, cancellationToken);
            }
        }

        throw new IOException("The running LifeLink window could not be reached. Start LifeLink Desktop and retry.", last);
    }

    public static async Task RunServerAsync(
        Action<string> onLaunch,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await using var server = new NamedPipeServerStream(
                PipeName, PipeDirection.In, 1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

            try
            {
                await server.WaitForConnectionAsync(cancellationToken);
                using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
                var line = await reader.ReadLineAsync(cancellationToken);
                if (IsSupportedLaunchUri(line)) onLaunch(line!);
                else if (string.Equals(line, "lifelink://activate", StringComparison.OrdinalIgnoreCase))
                    onLaunch("lifelink://open/apps");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (IOException)
            {
                // A client that exits mid-request must not stop the protocol listener.
            }
        }
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";
}
