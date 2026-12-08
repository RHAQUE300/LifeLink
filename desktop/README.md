# LifeLink Desktop

LifeLink Desktop is the native Windows host for the LifeLink web workspace. It adds a real Microsoft Edge WebView2 browsing surface inside the LifeLink window, a local Windows-app launcher, and the Browser Data Library.

## Integrated browsing

- Websites run as their original pages in WebView2: their own HTML, CSS, JavaScript, forms, navigation and sign-in flows are preserved.
- LifeLink owns the browsing surface. Normal HTTP/HTTPS links that request a new window are redirected into the current WebView2 view; they do not open Edge or a separate LifeLink popup window.
- Back and Forward use the WebView2 history. When there is no earlier website entry, Back returns to the LifeLink workspace/search page that opened the website.
- Address/search, refresh, bookmark, download handling and the existing LifeLink page-reading actions are available in the native toolbar.
- WebView2 uses a persistent local profile at `%LOCALAPPDATA%\LifeLink\WebView2`. Its sessions are separate from your normal Edge profile; sign in to a website once in LifeLink.
- Script-created `about:blank` popups that later navigate themselves cannot currently be merged into the active document. LifeLink keeps the current page and reports the limitation rather than opening a separate window. Ordinary `target=_blank` links and `window.open(url)` are handled in the same view.
- LifeLink does not rewrite websites or bypass authentication, provider policies, DRM, anti-bot checks or OAuth rules. Some providers may still refuse to run in an embedded WebView2.

## Experimental Embedded Edge Mode

- LifeLink starts an Edge `--app` window using the normal Windows Edge user-data directory and the last-used Edge profile discovered from Edge's `Local State` file.
- This is intended to share the same cookies, site storage, sign-in state, cache and browser profile as ordinary Edge windows. It does not copy or decrypt browser data.
- The Edge window is hosted inside the LifeLink browser panel using native Windows window parenting; its separate taskbar presence is hidden while attached and its normal window styles are restored when detached. This is a best-effort experiment, not a Microsoft-supported Edge embedding API. Windows/Edge updates, DPI differences, profile policies, or window-manager behavior may prevent attachment.
- The LifeLink toolbar remains visible above the hosted Edge surface and provides basic navigation shortcuts and address entry. In this prototype, the native host cannot reliably read the current URL after a website navigates itself, intercept all popup/new-window requests, or expose the page DOM to LifeLink's Read / Fill actions. Those actions remain available in WebView2 backup mode.
- The mode switch returns the Edge window to the desktop and switches to the original isolated WebView2 profile. The original `%LOCALAPPDATA%\\LifeLink\\WebView2` and recovery profiles are not deleted, copied over, or modified by Embedded Edge Mode.
- If Edge cannot be attached, LifeLink automatically falls back to WebView2. The Edge app window may remain as a normal desktop window if Windows created it but refused reparenting; LifeLink does not forcibly terminate the Edge process.

**Profile safety:** Embedded Edge Mode targets the ordinary Edge profile. Do not use it with an untrusted LifeLink build or share the Windows account with untrusted users. LifeLink does not access the profile's raw cookie database or password database.

**Testing status:** This feature requires hands-on testing on the target Windows device. Build success alone does not verify native window attachment, touch/pen input, focus, DPI scaling, popups, or real-time session sharing with normal Edge.

## Apps tab handoff

The hosted HTML version cannot create a native WebView2 control or launch arbitrary Windows apps by itself.

- The hosted Apps tab has **Open in LifeLink Desktop**. Individual app-launch actions also request the desktop handoff.
- LifeLink registers the per-user `lifelink://open/apps` URL protocol on first desktop launch.
- If LifeLink Desktop is already running, the protocol activates the existing window and opens Apps. If it is installed but closed, the protocol starts it and navigates to Apps.
- If the protocol is unavailable, the hosted page offers the desktop download workflow.
- LifeLink uses a per-user single-instance mutex and named-pipe handoff, so protocol links do not create duplicate desktop windows.

## Browser Data Library

The **Apps → Browser → Browser Runtime** tile contains one unified, collapsible library. It discovers supported browser profiles under the current Windows user and imports all detected profiles when requested.

### Normal local data

- **Bookmarks & favourites:** imported from supported browser profiles and saved from the LifeLink WebView2 toolbar.
- **Open tabs & sessions:** tracks the current LifeLink WebView2 tab. External browsers' live tabs are not imported in this version.
- **Downloads:** records downloads from LifeLink WebView2 and imports download references from Chromium-family History databases.

Normal records are stored separately from protected records. Bookmarks are also included in the signed-in LifeLink account data; active-tab and download tracking remain local to the device.

### Passphrase-protected data

One shared passphrase unlocks the sensitive library. Sensitive records use AES-256-GCM encryption with a password-derived key; the passphrase itself is not stored.

- **Browsing history:** imported from supported Chromium/Firefox profiles and recorded from LifeLink WebView2 only while the protected library is unlocked. History capture pauses while locked; it is never queued in plaintext.
- **Saved passwords:** import a user-exported Chrome, Edge or Firefox password CSV. Passwords are encrypted and are never revealed or filled automatically. The user can explicitly reveal or use the existing Fill action.
- **Cookies & website sessions:** import a user-exported Netscape-format `cookies.txt` file. Cookie values are encrypted and are never applied to websites automatically.
- **Autofill & personal information** and **Payment information:** reserved protected categories. Native browser profile extraction for these data types is not supported yet; LifeLink does not claim to have imported them.

Native profile import currently supports bookmarks and recent HTTP/HTTPS history from detected Chromium-family and Firefox-family profiles, plus download references from Chromium-family History databases. Supported browser families include Edge, Chrome, Brave, Vivaldi, Chromium, Yandex, Opera/Opera GX and Firefox-family profiles when their paths can be resolved. Import is read-only and never modifies the source browser profile.

The Browser Data Library does not require a browser companion extension. Password CSV and cookies.txt imports are explicit user-selected files. Sensitive records are not written to the normal bookmark/tab/download store.

## Workspace persistence

The existing LifeLink workspace save path remains separate from browser-library storage:

- Task, note, settings and account changes continue to persist through the normal account save function.
- A final `pagehide` save and a background visibility save provide additional flush points.
- The destructive one-time global activity cleanup migration has been removed; the browser/runtime update does not clear notifications or recent activity.
- Browser bookmarks are saved to the normal library and signed-in account data. Protected records remain in the encrypted library.

## Build

Requirements: Windows 11, .NET 10 SDK, and Microsoft Edge WebView2 Evergreen Runtime.

From the repository root:

```powershell
dotnet restore .\desktop\LifeLink.Desktop\LifeLink.Desktop.csproj
dotnet publish .\desktop\LifeLink.Desktop\LifeLink.Desktop.csproj -c Release -r win-arm64 --self-contained true
```

For a conventional x64 Windows system, replace `win-arm64` with `win-x64`.

The GitHub Actions workflow `.github/workflows/build-desktop.yml` publishes both architectures and stores the results as ZIP-downloadable build artifacts. The executable inside the ZIP is `LifeLink.exe`; the ZIP retains its architecture-specific `LifeLink-Desktop` artifact name. The app is self-contained for .NET; WebView2 Evergreen Runtime remains a Windows prerequisite.

## Run

1. Download the `LifeLink-Desktop-win-arm64` workflow artifact for the Surface Pro 11, or the x64 artifact for an x64 Windows device.
2. Extract it and run `LifeLink.exe`. The first launch registers the `lifelink://` protocol for the current Windows user.
3. Sign in to LifeLink in the desktop window. Website sessions are stored in the LifeLink WebView2 profile, separate from Edge.
4. Open **Apps → Browser → Browser Runtime** to review detected browser profiles and import bookmarks, history and supported Chromium download references.
5. Unlock or create the shared Browser Data Library passphrase before importing protected history. Password CSV and Netscape `cookies.txt` imports are available inside their protected categories.
6. Open a website from LifeLink. It stays in the native browsing surface; Back returns through website history and then to the workspace/search page.

## Local apps

Local Windows and Waydroid app launchers can be configured in `%LOCALAPPDATA%\LifeLink\local-apps.json`. The starter file includes the existing Waydroid package examples. The file supports:

- `kind: "windows"` with an absolute `.exe` path. Environment variables such as `%WINDIR%` are expanded. Optional `args` are passed as separate process arguments.
- `kind: "waydroid"` with an Android package ID and WSL distribution name.

Native Windows and Android apps launch as their own windows. They are not composited inside the WebView2 surface.

## Boundaries and remaining work

- The integrated WebView2 browser, Apps handoff and Browser Data Library are the first implementation stage.
- LifeLink Network proxy/VPN routing, per-website Direct → Proxy → VPN fallback, pre-flight compatibility assessment and automated connection recommendations are not implemented in this stage.
- External browsers' live open tabs, saved passwords databases, cookie stores, autofill secrets and payment stores are not bulk-decrypted. Use supported explicit exports where available.
- The hosted PWA cannot host the native WebView2 surface. It hands browser/app actions to LifeLink Desktop or offers the desktop download workflow.
- WebView2 permissions such as camera, microphone and location are requested per website.

The normal LifeLink website remains usable in Edge, mobile browsers and as an installed PWA. The full native browsing surface requires LifeLink Desktop.
