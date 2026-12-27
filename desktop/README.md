# LifeLink Desktop

LifeLink Desktop is the native Windows host for the LifeLink web workspace. It adds a real Microsoft Edge WebView2 browsing surface inside the LifeLink window, a local Windows-app launcher, and the Browser Data Library.

## App and website icon sources

LifeLink uses Windows Shell icons for installed desktop and packaged apps, and the installed shortcut plus Windows app identity for PWAs. Website entries try supplied favicon metadata and then the site's `/favicon.ico`, `/favicon.svg` and `/apple-touch-icon.png` endpoints. A neutral diamond is shown only when those sources return no usable image; hover it to see which source could not provide an icon. Android/Waydroid package icons are not currently exported by the Windows app inventory, so those entries use the neutral fallback until an Android-side icon bridge is added.

## Integrated browsing

- Websites run as their original pages in WebView2: their own HTML, CSS, JavaScript, forms, navigation and sign-in flows are preserved.
- LifeLink owns the browsing surface. Normal HTTP/HTTPS links that request a new window are redirected into the current WebView2 view; they do not open Edge or a separate LifeLink popup window.
- Back and Forward use the WebView2 history. When there is no earlier website entry, Back returns through website history and then to the workspace/search page that opened the website.
- Address/search, refresh, bookmark, download handling and the existing LifeLink page-reading actions are available in the native toolbar.
- WebView2 uses a persistent local profile at `%LOCALAPPDATA%\LifeLink\WebView2`. Its sessions are separate from your normal Edge profile; sign in to a website once in LifeLink.
- Script-created `about:blank` popups are assigned their own initialized WebView2 surface inside the LifeLink workspace. This preserves the opener relationship and lets the popup populate itself or navigate later without creating an untracked native window. The workspace's four-pane limit still applies; close an existing pane if a site needs another popup.
- LifeLink does not rewrite websites or bypass authentication, provider policies, DRM, anti-bot checks or OAuth rules. Some providers may still refuse to run in an embedded WebView2.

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

## WebView2 storage maintenance

LifeLink Desktop maintains its persistent WebView2 profile conservatively. Once every seven days, when Windows has reported at least five minutes without keyboard or mouse input and the external WebView2 workspace is closed, the desktop host:

- Clears the WebView2 HTTP disk cache, which can be downloaded again.
- Removes browsing-history entries older than 90 days while retaining newer history.
- Expires device-local Recents webpage screenshots older than 90 days.

The maintenance timestamp is stored separately under `%LOCALAPPDATA%\\LifeLink\\Maintenance`. A failed cleanup is logged and retried on a later idle check; it never blocks startup or interrupts the workspace.

Automatic maintenance deliberately does **not** clear service-worker registrations, CacheStorage, cookies, saved credentials, IndexedDB, Local Storage, or other persistent site data. Those stores may contain sign-in sessions, offline resources, connected-app state, and LifeLink data. Recent snapshots are stored separately in the account-scoped Recents local-storage key and are pruned by capture timestamp.

The WebView2 public browsing-data API exposes disk-cache and history cleanup, but not an independent Code Cache cleanup operation. LifeLink therefore does not delete Chromium profile directories or manipulate open browser databases directly. Service Worker and Code Cache storage may remain substantial; reducing those safely requires separate profiling and targeted app/site changes rather than blanket deletion. Each scheduled run also records the measured sizes of the Disk Cache, Code Cache, Service Worker (including CacheStorage, ScriptCache, and Database subfolders), IndexedDB, and Local Storage directories before and after cleanup. This makes it possible to verify which stores are growing without modifying protected data.

## VPN uninstall safety

LifeLink's Velopack before-uninstall and before-update hooks invoke the normal verified VPN disconnect path. Machine-wide cleanup may request administrator approval to ask the official WireGuard client to stop its SYSTEM-owned tunnel service and remove the firewall policy. Disconnect manually before uninstalling whenever possible. If elevation is cancelled, the hook times out, or the process is forcibly terminated, cleanup is not guaranteed and the fail-closed firewall policy may remain. Reinstall the same package and use **Disconnect** to recover. Validate this lifecycle on real Windows installations before production release.
## Native LifeLink VPN

LifeLink's current user-facing VPN workspace is WireGuard-only. Imported provider profiles use the official WireGuard for Windows installation and its documented `wireguard.exe` and `wg.exe` command-line tools. WireGuard owns its driver and tunnel service; LifeLink provides the integrated controls, status, telemetry, activity history and diagnostics in its own VPN workspace and suppresses the vendor tray UI during installation. The official WireGuard package remains installed if LifeLink is later removed. Legacy Windows RAS SSTP/L2TP connectors and VPN Gate directory adapters remain internal compatibility code, but the current UI does not expose them, does not fetch the relay directory, and does not use them as automatic fallback paths.

The current Windows connectors support SSTP and L2TP/IPsec when the official relay listing explicitly advertises that protocol, plus imported WireGuard profiles supplied by the user’s VPN provider. WireGuard imports currently support one peer with full-tunnel IPv4 and optional IPv6 routing; split-tunnel, multi-peer, hook-based and IPv6 outer-endpoint profiles are rejected. LifeLink does not supply WireGuard server keys or credentials and does not list generic VPN Gate relays as WireGuard servers. For SSTP/L2TP, LifeLink resolves the selected server against the official directory, preserves the advertised SSTP TLS hostname and custom port, and verifies the published relay IP before connecting. The desktop engine validates routes and monitors them while connected. SoftEther and IKEv2 remain catalogue-only until independent connectors are implemented and tested.

This is an early implementation, not a substitute for an audited commercial VPN service. Before a native Windows tunnel starts, LifeLink requests administrator approval to install persistent Windows Defender Firewall rules on wired and Wi-Fi interfaces. Those rules block off-tunnel public IPv4 traffic except the selected relay, block off-tunnel IPv6, and block common DNS/name-resolution ports. The policy remains installed if LifeLink exits unexpectedly and is removed only after tunnel teardown is confirmed. Protection is deliberately described as limited: other network adapters and full DNS leak protection are not verified. Live DNS/IPv6 leak testing, route-loss testing on real Windows hardware, independent security review and relay trust assessment remain outstanding. Do not use unknown volunteer relays for sensitive traffic.

## Local apps

Local Windows and Waydroid app launchers can be configured in `%LOCALAPPDATA%\LifeLink\local-apps.json`. The starter file includes the existing Waydroid package examples. The file supports:

- `kind: "windows"` with an absolute `.exe` path. Environment variables such as `%WINDIR%` are expanded. Optional `args` are passed as separate process arguments.
- `kind: "waydroid"` with an Android package ID and WSL distribution name.

Native Windows and Android apps launch as their own windows. They are not composited inside the WebView2 surface.

## Boundaries and remaining work

- The integrated WebView2 browser, Apps handoff and Browser Data Library are the first implementation stage.
- Per-website Direct → Proxy → VPN fallback, pre-flight compatibility assessment and automated connection recommendations are not implemented in this stage. The native LifeLink VPN subsystem is implemented in the desktop host, using Windows RAS for SSTP/L2TP and the official WireGuard for Windows tunnel service for imported profiles.
- External browsers' live open tabs, saved passwords databases, cookie stores, autofill secrets and payment stores are not bulk-decrypted. Use supported explicit exports where available.
- The hosted PWA cannot host the native WebView2 surface. It hands browser/app actions to LifeLink Desktop or offers the desktop download workflow.
- WebView2 permissions such as camera, microphone and location are requested per website.

### Startup and background-runtime diagnostics

The desktop host writes startup checkpoints and full exception details to `%LOCALAPPDATA%\LifeLink\Logs\startup.log`. The background-agent launcher writes process-launch checks and errors to `%LOCALAPPDATA%\LifeLink\BackgroundAgent\host.log`; the agent itself writes its runtime status to `%LOCALAPPDATA%\LifeLink\BackgroundAgent\agent.log`. The background agent is started before the WPF main window and WebView2 initialization, so it can still launch if browser initialization fails. In the installed package its executable and runtime files are under `current\BackgroundAgent\`.

The normal LifeLink website remains usable in Edge, mobile browsers and as an installed PWA. The full native browsing surface requires LifeLink Desktop.

## Windows installation and updates

The recommended Windows download is an architecture-specific offline Setup EXE. It embeds the LifeLink MSI, which carries the architecture-matched official WireGuard MSI for on-demand installation when a WireGuard profile is imported. The official WireGuard package is installed normally, but its tray UI is suppressed; LifeLink displays and controls the tunnel from its own Network workspace.

| Architecture | Recommended setup | Standalone MSI | Portable ZIP |
| --- | --- | --- | --- |
| x64 | `LifeLink-Setup-win-x64.exe` | `LifeLink-Installer-win-x64.msi` | `LifeLink-Portable-win-x64.zip` |
| x86 | `LifeLink-Setup-win-x86.exe` | `LifeLink-Installer-win-x86.msi` | `LifeLink-Portable-win-x86.zip` |
| ARM64 | `LifeLink-Setup-win-arm64.exe` | `LifeLink-Installer-win-arm64.msi` | `LifeLink-Portable-win-arm64.zip` |

The default installation location is `C:\Program Files\RHAQUE300\LifeLink`. The portable ZIP contains the self-contained app and BackgroundAgent files. It does not register a Start menu entry or self-update; imported WireGuard profiles require an existing official WireGuard for Windows installation.

MSI-installed LifeLink checks the public GitHub release feed every time the desktop app opens. Settings also provides **Check for updates**. Each full Windows Velopack update includes the architecture-matched LifeLink application payload and is applied after LifeLink closes, with administrator approval when Windows requires it. User data remains under `%LOCALAPPDATA%\LifeLink`, separate from the application folder.
