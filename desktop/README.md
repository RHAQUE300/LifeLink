# LifeLink

The LifeLink Windows app is an optional local companion for the LifeLink PWA. It adds a real, local browser runtime and a small native app-launch bridge without replacing the hosted PWA or adding a paid browser/proxy service.

## Why this exists

A browser-only PWA cannot run arbitrary cross-origin websites inside ordinary page elements: browser origin rules, site authentication and provider policies prevent a faithful general-purpose Div clone. LifeLink Desktop therefore uses Microsoft Edge WebView2 as the real website runtime, composited inside the LifeLink window. The PWA uses its Div-based Page Engine only for pages that it is permitted to read and reconstruct.

- Websites run their original HTML, CSS, JavaScript, navigation and form controls in WebView2.
- The LifeLink PWA remains underneath while the original website runs in a floating island inside the LifeLink window. It is a native WebView2 composition surface, not a separate browser window. Drag its toolbar to move it, use the lower-right grip to resize, maximize it when needed, or close it to return to the workspace. The translucent controls bar auto-hides and reappears when the pointer reaches the top edge.
- The original website runs in its own top-level browser context with its real HTML, CSS, JavaScript, forms, sign-in, navigation, cookies and browser APIs. LifeLink does not rewrite the site or bypass its security policies.
- In browser-only LifeLink, the Page Engine can reconstruct readable HTML into native Div-based content when the site allows cross-origin reads. That reconstruction is a content view: source JavaScript, protected sessions and live widgets are not executed there.
- WebView2 uses a persistent local profile at `%LOCALAPPDATA%\LifeLink\WebView2`. Site sessions are separate from your normal Edge profile; sign in to each site once in LifeLink.
- The website viewer is a single LifeLink-owned browsing surface. HTTP/HTTPS `target=_blank` and `window.open(url)` requests are redirected into the current WebView2 surface so Back returns to the page that opened the link. Script-created `about:blank` popups cannot be safely merged into the current document; LifeLink keeps the current page and reports the limitation rather than spawning a separate browser window.
- LifeLink registers the per-user `lifelink://open/apps` URL protocol and uses a single-instance handoff. The hosted Apps area can request the installed desktop app; an existing LifeLink window is activated and navigated to Apps instead of opening a second instance.
- The Browser Runtime tile contains a unified Browser Data Library. Bookmarks, the active WebView2 tab and download references are kept in the normal local library; browsing history, saved credentials, cookies/session records, autofill and payment records are held in the passphrase-encrypted library. The shared passphrase is not stored.
- Native browser discovery currently imports supported bookmarks and recent HTTP/HTTPS history from detected Chromium-family and Firefox-family profiles, plus download references from Chromium-family History databases. It does not bulk-extract browser password stores, payment details, autofill secrets, or authentication cookies. Users can explicitly import common Chrome/Edge/Firefox password-export CSV files and Netscape-format cookies.txt files into the encrypted library; these are never auto-filled or applied on import.
- While WebView2 is active, successful navigation updates LifeLink's current-tab record and queues history for the encrypted library. The toolbar's bookmark control saves directly into the normal library; download events add a download reference. History is encrypted once the protected library is unlocked; queued history remains in memory until it can be encrypted.
- Local Windows and Waydroid app launchers can be configured in `%LOCALAPPDATA%\LifeLink\local-apps.json`. LifeLink discovers installed Start-menu applications and registered desktop programs through the 64-bit, 32-bit and current-user uninstall registry views; launch is only available after the user selects Launch.
- The **Apps → Browser** view is the browser control centre in both LifeLink for Windows and the hosted PWA. When running in LifeLink Desktop it receives a native inventory of supported browser profiles under the current Windows user, shows the account/profile labels that the browser exposes, and marks each profile as launchable or discovery/import-only.
- When a detected browser executable is available, a website can be assigned to that profile and opened in its original browser with the exact profile directory selected. Chromium-family browsers use an explicit user-data directory and profile folder; Firefox-family browsers use an explicit profile path. A missing executable or unavailable profile is reported rather than silently launching another profile.
- The native Windows inventory supports Microsoft Edge, Google Chrome, Brave, Vivaldi, Chromium, Yandex Browser, Opera, Opera GX, Mozilla Firefox, LibreWolf, Waterfox and Floorp when their profile and executable paths can be resolved. With explicit approval, it imports bookmarks and recent HTTP/HTTPS history into the currently signed-in LifeLink account, grouped by browser and profile.
- Native profile discovery does not extract browser-saved passwords, payment information, autofill secrets or protected cookie stores. Imported bookmarks and history do not carry a sign-in session. The separately installed browser companion can access optional browser APIs, including cookies, only after the user grants the relevant permission and site access.
- The external website view does not receive LifeLink's native message bridge. The host only accepts native launch messages from the LifeLink Pages origin.
- **Desktop app-surface rule:** Web launches open the destination's original website in WebView2; Desktop launches execute the selected installed app. Google Workspace destinations (including Gmail, Drive and Calendar) always use Google's official website in Desktop. Desktop does not render LifeLink-made replacements for Google interfaces. The normal browser/PWA edition may continue to offer its existing connected-service panels.
- The everyday installed-app inventory is filtered to user-facing applications; Windows administration panels, settings pages, installers, runtimes, driver packages and maintenance utilities are not presented as ordinary apps. Launches resolve through the original Windows app identity or original PWA shortcut rather than recreating the app UI.

## Build

Requirements: Windows 11, .NET 10 SDK, and Microsoft Edge WebView2 Evergreen Runtime.

From the repository root:

```powershell
dotnet restore .\desktop\LifeLink.Desktop\LifeLink.Desktop.csproj
dotnet publish .\desktop\LifeLink.Desktop\LifeLink.Desktop.csproj -c Release -r win-arm64 --self-contained true
```

For a conventional x64 Windows system, replace `win-arm64` with `win-x64`.

The GitHub Actions workflow `.github/workflows/build-desktop.yml` publishes both architectures and stores the results as ZIP-downloadable build artifacts. The executable inside the ZIP is named `LifeLink.exe`; the ZIP retains its architecture-specific `LifeLink-Desktop` artifact name. The app is self-contained for .NET; WebView2 Evergreen Runtime remains a Windows prerequisite. Windows 11 normally includes the runtime. If it is missing, install the official Evergreen Runtime from Microsoft.

## Run

1. Download the `LifeLink-Desktop-win-arm64` workflow artifact for the Surface Pro 11.
2. Extract it and run `LifeLink.exe`.
3. Sign in to LifeLink in the app window. This is a separate browser profile from Edge.
4. Open **Apps** and use **Open app**. LifeLink stays underneath and the original app opens in a centered floating window. Drag the title bar to move it, resize from the lower-right corner, maximize it, or close it to return to the workspace.
5. Try a site that previously refused to load as an inline preview (for example, a Google account page or another app you use). Its original sign-in and controls now run in the native floating website surface where the provider permits WebView2. If the provider requires the system browser, use **Open in browser**.
6. Open **Apps → Browser → Browser runtime** to review connected browser companions and detected Windows profiles. Expand a website tile, select its preferred browser profile, and choose **Open in [browser] profile** when that profile is launchable. Otherwise, use **Open in WebView2**.
7. Use **Import from all detected Windows profiles** to import bookmarks and recent history after reviewing the consent prompt. Automatic refresh is off until you enable it.

## Browser runtime and profile launch

The Browser tab is part of the same LifeLink web workspace embedded inside the Windows desktop window; it is not a second, disconnected browser-management screen.

- **WebView2** is the integrated website renderer inside LifeLink for Windows and uses the private persistent profile at `%LOCALAPPDATA%\\LifeLink\\WebView2`.
- **Native profile launch** opens a website in an installed Windows browser with a specific discovered profile directory. This is a real external browser window, not an embedded replacement for WebView2.
- **Browser companion** connects a supported browser's own tabs, bookmarks and history APIs to LifeLink. It supports optional permission grants and site-by-site session operations. It does not grant another browser access to a different browser's protected data.
- **Per-website assignment** stores the selected runtime for a website in the LifeLink account. It controls where that website is opened; it does not transfer a password, cookie or sign-in session between profiles.
- **Import sources** that have no matching executable are still available for bookmark/history import, but are labelled as discovery/import sources and cannot be selected for native launch.

The Chromium companion is built for Edge, Chrome and compatible Chromium browsers. The Firefox companion uses a Firefox-specific Manifest V3 configuration. Firefox's MV3 background context uses event-page scripts, while Chromium uses an extension service worker; the packages share the same vault and browser-operation code. See Mozilla's current [background manifest documentation](https://developer.mozilla.org/en-US/docs/Mozilla/Add-ons/WebExtensions/manifest.json/background).

## Configure local apps

On first run, the companion creates:

`%LOCALAPPDATA%\LifeLink\local-apps.json`

The starter file includes Microsoft Edge for Android and Google Play Store package IDs for the existing `Ubuntu-24.04` Waydroid setup. Verify those packages are present on this device, then use [local-apps.example.json](local-apps.example.json) as a template for additional Windows or Android apps. The file supports:

- `kind: "windows"` with an absolute `.exe` path. Environment variables such as `%WINDIR%` are expanded. Optional `args` are passed as separate process arguments.
- `kind: "waydroid"` with an Android package ID and WSL distribution name. For example, use `Ubuntu-24.04` for a Waydroid installation in that distro.

The Waydroid system tile opens the Android environment using `waydroid show-full-ui`. Package launchers call `waydroid app launch <packageId>`. Android apps appear in their own WSLg windows; they are launched by LifeLink but are not composited inside the WebView2 surface. Waydroid must be installed and usable in the selected WSL distribution.

Restart LifeLink after editing the local app list.

## Remove LifeLink for Windows

The current release is a portable ZIP, not a system installer. In **Settings → Uninstall LifeLink**, choose **Open program folder**, close LifeLink, then delete the extracted program folder. The separate `%LOCALAPPDATA%\\LifeLink` folder contains the WebView2 profile and local launcher configuration; delete it only when you also want to remove those local settings and site sessions. The one-file downloader/installer is deferred; this release continues to use ZIP artifacts.

## Boundaries

- This is a Windows desktop runtime, not a web-only embedded frame workaround. It does not bypass site authentication, provider policy, DRM, anti-bot checks, or OAuth rules. Some identity providers require the system browser; use **Open in browser** where a provider blocks embedded authentication.
- Apps that require camera, microphone, location or other WebView2 permissions ask before access.
- Native Windows/Android apps launch as separate windows. Embedding arbitrary native app windows inside a browser surface requires app-specific window hosting or a remote-display protocol and is not part of this first version.
- Browser discovery is limited to profiles under the current Windows user. It does not read other Windows user accounts, browser passwords, cookies, private browsing sessions or protected account data. History import uses the Windows SQLite runtime when available; unsupported profiles are reported as skipped rather than guessed.
- Content read from a website is available to LifeLink AI as context while the Page Engine reader remains open. This is a read-only content integration, not a generic API integration; an app-specific backend still needs a supported API or explicit connector contract.
- The normal LifeLink website remains usable in Edge, mobile browsers and as an installed PWA. Those browser-only environments cannot host this unrestricted second browser surface, so external apps open in a regular browser tab there. The integrated floating viewer requires LifeLink for Windows.

No passwords are collected by the local launcher. Browser cookies and site storage stay in WebView2's user data folder on this PC.


## Semantic reading and connected services

The native Page Engine now performs a read-only semantic pass over the HTML it has captured. It recognises supported Schema.org page types such as Recipe, HowTo, FAQPage, article, Product and Course; extracts headings, selected metadata and structured facts; and offers conservative instructions as a LifeLink checklist. This analysis never runs a source website's scripts and cannot access protected frames or private application state.

**Apps → Connected services** supports user-configured REST API backends. It accepts public APIs, API-key headers and OAuth 2.0 Authorization Code with PKCE for public clients; connector actions are relative to the configured API origin. Write methods prompt for confirmation. API keys and OAuth tokens live in the WebView2 session storage and are not copied into the account's synced data. A result is only sent to AI after the user chooses **Use result in AI**.

OAuth providers must register the exact redirect URI shown in LifeLink and permit the browser-based PKCE token exchange. The desktop app can open the Windows default browser. When that browser has a separate session from WebView2, paste the full redirect URL back into the connector's **Finish sign-in** field. In LifeLink Desktop, API calls and token exchanges use a constrained local HttpClient transport with HTTPS-only targets, connector-origin matching, a restricted method/header set, no redirects, no cookies/default credentials, and bounded body/response sizes. This avoids browser CORS for desktop-hosted connectors without a remote proxy. The hosted PWA still needs provider CORS permission. Provider authentication, scopes, IP restrictions and network policy continue to apply.

The expanded device inventory still does not enumerate every possible Windows app, scan other Windows accounts, or embed arbitrary native app windows. Browser imports remain bookmarks and recent history only. Credentials, cookies, autofill and payment details are intentionally excluded. These boundaries are deliberate security choices, not incomplete import toggles.
