using System.Text.RegularExpressions;

namespace LifeLink.Desktop;

/// <summary>
/// Conservative sign-in heuristics shared by the main website surface and
/// unprivileged WebView2 popup windows.
/// </summary>
internal static class BrowserNavigationPolicy
{
    private static readonly Regex SignInPath = new(
        @"(?:^|/)(?:sign[-_]?in|log[-_]?in|authenticate|authorize|sso)(?:/|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool IsLikelySignInUrl(Uri uri)
    {
        var host = uri.Host;
        if (host.Equals("accounts.google.com", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("login.microsoftonline.com", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("login.live.com", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("appleid.apple.com", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".okta.com", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".auth0.com", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".onelogin.com", StringComparison.OrdinalIgnoreCase))
            return true;

        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        if (SignInPath.IsMatch(path)) return true;

        var query = uri.Query;
        return query.Contains("prompt=login", StringComparison.OrdinalIgnoreCase) ||
               query.Contains("screen_hint=login", StringComparison.OrdinalIgnoreCase);
    }

    // Only identify forms that contain a password field and an explicit login
    // cue. This avoids treating ordinary registration/password-reset forms as
    // sign-in pages merely because they ask for a password.
    public const string SignInFormDetectionScript = """
        (() => {
          try {
            const forms = Array.from(document.querySelectorAll('form'));
            for (const form of forms) {
              if (!form.querySelector('input[type="password"]')) continue;
              const submitText = Array.from(form.querySelectorAll(
                'button,[type="submit"],input[type="submit"]'
              )).map(el => [
                el.innerText || el.value || '',
                el.getAttribute('aria-label') || ''
              ].join(' ')).join(' ').toLowerCase();
              const formText = (form.innerText || form.textContent || '')
                .toLowerCase().slice(0, 2400);

              if (/\b(create account|sign up|register)\b/.test(submitText)) continue;
              if (/\b(sign in|log in|continue|next|verify|authenticate)\b/.test(submitText))
                return true;
              if (/\b(sign in|log in|welcome back|enter your password)\b/.test(formText) &&
                  !/\b(create account|sign up|register)\b/.test(formText))
                return true;
            }
          } catch (_) {}
          return false;
        })()
        """;
}
