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

## Integrated OpenVPN interface

The Windows VPN page includes a LifeLink-native live interface backed by the **same OpenVPN process** that creates the device-wide tunnel. LifeLink authenticates to the process's localhost management socket and subscribes to OpenVPN state, log and transfer-counter notifications. One authenticated management connection is shared by the event reader and lifecycle commands; LifeLink does not start a second OpenVPN process or open a competing management client. The management socket is bound to `127.0.0.1` and uses a per-session random password.

The live panel shows the engine's actual connection-state notifications, sanitized log messages, received/sent byte totals and a copyable event history. Recent events are replayed to the WebView2 page after a refresh, so reloading the interface does not require creating another VPN process. Connection diagnostics continue to be retained in `%LOCALAPPDATA%\LifeLink\Vpn\Diagnostics\last-attempt.txt`.

The upstream Windows **OpenVPN GUI** is a notification-area/tray application, not a reusable WPF/WebView2 control. LifeLink therefore does not claim to embed the upstream tray window. Instead, the in-LifeLink panel consumes the official engine's authenticated management protocol and displays its live output inside the LifeLink workspace. See the [OpenVPN GUI project](https://github.com/OpenVPN/openvpn-gui) and the [OpenVPN Management Interface documentation](https://openvpn.net/community-docs/management-interface/).

## Build and distribution

Requirements: Windows 10 or later, .NET 10 SDK for source builds, and Microsoft Edge WebView2 Evergreen Runtime.

The GitHub Actions packaging workflows build native Windows x64, x86 and ARM64 variants. The recommended Windows download is a **single offline setup EXE** for each architecture. The Burn bundle contains one LifeLink MSI; that MSI carries the matching official OpenVPN Community and WireGuard for Windows MSIs as application payload files:

- `LifeLink-Setup-win-x64.exe`
- `LifeLink-Setup-win-x86.exe`
- `LifeLink-Setup-win-arm64.exe`

The WiX Burn setup installs the LifeLink MSI. That app MSI carries the official OpenVPN Community and WireGuard for Windows installers as payload files. OpenVPN is fetched from its upstream release host and its detached GnuPG signature is checked against OpenVPN's pinned security-key fingerprint. WireGuard is fetched from its official Windows download host and its Authenticode signature is verified in CI. CI extracts every generated setup EXE, then extracts the LifeLink MSI as an administrative image and fails unless both VPN runtime MSIs are physically present inside it. The setup EXE is therefore usable offline and does not depend on WinGet or separate VPN client downloads.

OpenVPN Community is installed as its own Windows Installer product and remains installed if LifeLink is removed, because it is a shared system VPN dependency. The LifeLink MSI creates the Start menu shortcut and installs to `C:\Program Files\RHAQUE300\LifeLink` by default. OpenVPN is pinned to version 2.7.10-I001 for reproducible builds; changes require an explicit upstream-version and signing-key review. See [third-party notices](installer/THIRD_PARTY_NOTICES.md).

Advanced standalone formats are retained:

- `LifeLink-Installer-win-x64.msi`, `LifeLink-Installer-win-x86.msi`, and `LifeLink-Installer-win-arm64.msi` are standalone MSI fallbacks rather than Burn bundles. The verified OpenVPN and WireGuard MSIs are carried in their app payload; LifeLink attempts to repair or install each runtime with UAC when required, without making either a workspace startup prerequisite.
- `LifeLink-Portable-win-x64.zip`, `LifeLink-Portable-win-x86.zip`, and `LifeLink-Portable-win-arm64.zip` contain the self-contained published app directory and BackgroundAgent subfolder. They do not install OpenVPN or register a Start menu entry, and they do not self-update.

Use the portable ZIP only when both native VPN runtimes are already installed or native VPN is not needed.

MSI installations use the architecture-specific Velopack channel. LifeLink checks the public GitHub release feed every time the desktop app opens, and **Check for updates** in Settings starts an additional manual check. Each full Windows Velopack update includes the architecture-matched OpenVPN Community and WireGuard MSIs. After Velopack applies the app update, each engine is checked and installed or repaired only on the first connection attempt for that protocol; Windows UAC appears only when that engine needs installation or repair. Neither VPN engine blocks workspace startup or prompts for elevation at launch. An unavailable OpenVPN runtime affects only OpenVPN/VPN Gate connections, while an unavailable WireGuard runtime affects only WireGuard profiles. Each dependency outcome is logged. Updates are applied after LifeLink closes, with elevation when required for Program Files. Windows packages require Microsoft Edge WebView2 Evergreen Runtime and do not currently include a LifeLink publisher code-signing certificate.

See [INSTALLER.md](INSTALLER.md) for architecture selection, installation and recovery instructions.

## LifeLink VPN

LifeLink VPN is a first-class desktop feature, separate from the Apps drawer.

- The header power control opens the compact LifeLink VPN floating island. Its power button starts the automatic free-relay connection or disconnects the active Windows tunnel.
- **Show more** opens the dedicated `#/vpn` workspace, where users can manually select a free VPN Gate relay, filter by country, inspect live OpenVPN state and transfer counters, review diagnostics, or import a profile from another OpenVPN provider.
- Automatic mode ranks available VPN Gate relays using the directory's ping, speed and score fields and can fail over to other free relays. Each fresh user-initiated automatic connection starts a new candidate cycle rather than carrying failed-relay exclusions over from an earlier attempt. VPN Gate relays are volunteer-operated public servers; they are not audited commercial VPN services and should not be used for sensitive accounts.
- Manual provider import accepts a self-contained OpenVPN `.ovpn` or WireGuard `.conf` profile up to 512 KiB. LifeLink detects the protocol and selects the matching native engine. OpenVPN inline certificates and keys are supported; profiles that rely on external credential files, executable scripts, plugins or their own management interface are rejected. Optional OpenVPN username/password credentials are used only for the connection and are not saved to the LifeLink account. WireGuard private keys are stored only in a temporary config file under `%LOCALAPPDATA%` with explicit Windows ACLs that is removed after the tunnel service is confirmed stopped. The built-in free VPN Gate directory remains OpenVPN-only; WireGuard profiles must come from a provider the user chooses. New LifeLink installs select only the OpenVPN command-line engine, OpenSSL and tunnel drivers from the upstream MSI; the OpenVPN tray GUI and its logon feature are not installed. LifeLink remains the single VPN interface.
- The Windows desktop engine uses the official, signature-verified OpenVPN Community 2.7.10 runtime. It uses an authenticated management channel bound to `127.0.0.1`, verifies the tunnel's system routes, records connection diagnostics under `%LOCALAPPDATA%\\LifeLink\\Vpn\\Diagnostics`, and stops an unverified process rather than reporting a false connected state.
- On startup, the OpenVPN dependency repair checks that the installed `openvpn.exe --version` command can actually load and run, and checks the OpenVPN install registration even if the executable is missing. If the registered runtime is missing files, outdated or unable to start, the matching MSI in the LifeLink update payload is used in repair mode with Windows administrator approval. A failed or declined repair is logged but does not prevent LifeLink starting; the VPN page identifies the unavailable engine and links to its vendor installer. LifeLink does not remove unrelated VPN clients or their drivers.
- The native device-wide VPN engine currently runs on Windows Desktop. The macOS bridge continues to hand VPN Gate profiles to Tunnelblick; importing arbitrary provider profiles is currently a Windows Desktop capability. A hosted PWA cannot create a device-wide VPN tunnel without its native desktop host.

The VPN client connects to external VPN infrastructure; LifeLink does not operate or own the relay servers.


## Local apps

Local Windows and Waydroid app launchers can be configured in `%LOCALAPPDATA%\LifeLink\local-apps.json`. The starter file includes the existing Waydroid package examples. The file supports:

- `kind: "windows"` with an absolute `.exe` path. Environment variables such as `%WINDIR%` are expanded. Optional `args` are passed as separate process arguments.
- `kind: "waydroid"` with an Android package ID and WSL distribution name.

Native Windows and Android apps launch as their own windows. They are not composited inside the WebView2 surface.

## Boundaries and remaining work

- The integrated WebView2 browser, Apps handoff and Browser Data Library are the first implementation stage.
- Per-website Direct → Proxy → VPN fallback, pre-flight compatibility assessment and automated connection recommendations are not implemented in this stage. The standalone LifeLink VPN client is implemented separately.
- External browsers' live open tabs, saved passwords databases, cookie stores, autofill secrets and payment stores are not bulk-decrypted. Use supported explicit exports where available.
- The hosted PWA cannot host the native WebView2 surface. It hands browser/app actions to LifeLink Desktop or offers the desktop download workflow.
- WebView2 permissions such as camera, microphone and location are requested per website.

### Startup and background-runtime diagnostics

The desktop host writes startup checkpoints and full exception details to `%LOCALAPPDATA%\LifeLink\Logs\startup.log`. The background-agent launcher writes process-launch checks and errors to `%LOCALAPPDATA%\LifeLink\BackgroundAgent\host.log`; the agent itself writes its runtime status to `%LOCALAPPDATA%\LifeLink\BackgroundAgent\agent.log`. The background agent is started before the WPF main window and WebView2 initialization, so it can still launch if browser initialization fails. In the installed package its executable and runtime files are under `current\BackgroundAgent\`.

The normal LifeLink website remains usable in Edge, mobile browsers and as an installed PWA. The full native browsing surface requires LifeLink Desktop.
