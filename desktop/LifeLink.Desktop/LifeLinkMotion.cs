using System.Windows;
using System.Windows.Media.Animation;

namespace LifeLink.Desktop;

/// <summary>
/// Shared timing and accessibility policy for native LifeLink chrome.
/// Web surfaces use the matching tokens in lifelink-motion.css.
/// </summary>
internal static class LifeLinkMotion
{
    private static int _userReducedMotion;

    internal static bool IsReducedMotion =>
        Volatile.Read(ref _userReducedMotion) != 0 || !SystemParameters.ClientAreaAnimation;

    internal static void SetUserReducedMotion(bool reduced) =>
        Volatile.Write(ref _userReducedMotion, reduced ? 1 : 0);

    internal static TimeSpan Fast => Duration(140);
    internal static TimeSpan Normal => Duration(220);
    internal static TimeSpan Slow => Duration(340);
    internal static TimeSpan Enter => Duration(300);
    internal static TimeSpan Exit => Duration(180);

    internal static TimeSpan Duration(int milliseconds) =>
        IsReducedMotion ? TimeSpan.Zero : TimeSpan.FromMilliseconds(milliseconds);

    internal static CubicEase Easing(bool entering) => new()
    {
        EasingMode = entering ? EasingMode.EaseOut : EasingMode.EaseIn
    };
}
