using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace LifeLink.Desktop;

internal static class LifeLinkNativeSound
{
    private static MediaPlayer? _player;
    private static readonly object Sync = new();

    public static void Play(string assetName, double volume, Action? completed = null)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            completed?.Invoke();
            return;
        }

        void Start()
        {
            MediaPlayer? player = null;
            DispatcherTimer? timeout = null;
            var finished = false;

            void Finish()
            {
                if (finished) return;
                finished = true;
                timeout?.Stop();
                if (player is not null)
                {
                    player.MediaEnded -= OnEnded;
                    player.MediaFailed -= OnFailed;
                    try { player.Stop(); player.Close(); } catch { }
                }
                lock (Sync)
                {
                    if (ReferenceEquals(_player, player)) _player = null;
                }
                completed?.Invoke();
            }

            void OnEnded(object? sender, EventArgs args) => Finish();
            void OnFailed(object? sender, ExceptionEventArgs args) => Finish();

            try
            {
                var safeName = Path.GetFileNameWithoutExtension(assetName);
                if (safeName != assetName || string.IsNullOrWhiteSpace(safeName) ||
                    safeName.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
                {
                    Finish();
                    return;
                }

                var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Sounds", safeName + ".wav");
                if (!File.Exists(path))
                {
                    Finish();
                    return;
                }

                lock (Sync)
                {
                    try { _player?.Stop(); _player?.Close(); } catch { }
                    player = new MediaPlayer { Volume = Math.Clamp(volume, 0d, 1d) };
                    _player = player;
                }

                player.MediaEnded += OnEnded;
                player.MediaFailed += OnFailed;
                player.MediaOpened += (_, _) => player.Play();
                timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                timeout.Tick += (_, _) => Finish();
                timeout.Start();
                player.Open(new Uri(path, UriKind.Absolute));
            }
            catch
            {
                Finish();
            }
        }

        if (dispatcher.CheckAccess()) Start();
        else dispatcher.BeginInvoke(Start);
    }
}
