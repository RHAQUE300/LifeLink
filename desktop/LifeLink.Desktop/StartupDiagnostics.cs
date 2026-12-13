using System.IO;
using System.Text;

namespace LifeLink.Desktop;

internal static class StartupDiagnostics
{
    private static readonly object Gate = new();

    public static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LifeLink", "Logs", "startup.log");

    public static void Write(string message, Exception? exception = null)
    {
        try
        {
            lock (Gate)
            {
                var directory = Path.GetDirectoryName(LogPath)!;
                Directory.CreateDirectory(directory);

                var builder = new StringBuilder()
                    .Append(DateTimeOffset.Now.ToString("O"))
                    .Append(" [")
                    .Append(Environment.ProcessId)
                    .Append("] ")
                    .AppendLine(message);

                if (exception is not null)
                    builder.AppendLine(exception.ToString());

                var line = builder.ToString();
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 1_048_576)
                {
                    var previous = File.ReadAllText(LogPath);
                    var keepFrom = Math.Max(0, previous.Length - 262_144);
                    File.WriteAllText(LogPath, previous[keepFrom..], new UTF8Encoding(false));
                }

                File.AppendAllText(LogPath, line, new UTF8Encoding(false));
            }
        }
        catch
        {
            // Diagnostics must never make startup less reliable.
        }
    }
}
