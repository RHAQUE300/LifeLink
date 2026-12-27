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

## Native LifeLink VPN

LifeLink's VPN is an independent product subsystem. The desktop host owns relay discovery, endpoint validation, profile import, connection orchestration, diagnostics and lifecycle recovery. The system is Windows-only today and supports four connection paths:

- **VPN Gate public relays:** Windows built-in RAS connectors for SSTP and L2TP/IPsec. LifeLink connects only when the official relay listing explicitly advertises the protocol, checks that the hostname resolves to the published relay IP, preserves SSTP's TLS hostname/custom port, and verifies that the IPv4 default route belongs to the VPN interface.
- **Your OpenVPN provider:** import a self-contained `.ovpn` client profile. LifeLink controls its authenticated OpenVPN management channel, validates the profile, pins its one remote endpoint to a single public IPv4 address, and monitors the tunnel. Profiles that depend on external files, scripts, plugins, unsafe directives or multiple remote endpoints are rejected.
- **Your WireGuard provider:** import a `.conf` profile. LifeLink validates a single-peer, full-tunnel configuration, pins its public IPv4 endpoint and controls the official WireGuard tunnel service without launching the WireGuard tray UI. Split-tunnel profiles, multiple peers, hooks and unsupported options are rejected.
- **Automatic native relay mode:** LifeLink selects only SSTP or L2TP/IPsec protocols actually advertised by the chosen VPN Gate relay. It does not pretend to translate one VPN wire protocol into another.

The OpenVPN Community and WireGuard Windows runtime installers are downloaded from their official vendor sources during package creation and cryptographically verified before they are bundled. They are installed or repaired on demand only when a user chooses a profile for that engine. LifeLink does not launch separate VPN GUI/tray apps. The default offline Setup EXE and standalone MSI include the verified runtime payloads, and full in-app updates carry them too. The portable ZIP remains app-only; it does not include or install network-driver runtimes.

Before any supported Windows tunnel starts, LifeLink requests administrator approval to install persistent Windows Defender Firewall rules on wired and Wi-Fi interfaces. Those rules block off-tunnel public IPv4 traffic except the selected outer relay, block off-tunnel IPv6, and block common DNS/name-resolution ports. A persistent marker records which engine owns the tunnel. If LifeLink exits unexpectedly, the firewall lock stays installed; explicit Disconnect must confirm that the recorded RAS/OpenVPN/WireGuard tunnel has stopped before removing the rules.

This is an early implementation, not an audited commercial VPN service. Firewall coverage is deliberately described as limited: other network adapters and complete DNS leak protection are not verified. Live DNS/IPv6 packet-capture testing, real Windows route-loss and crash-recovery testing, and independent security review remain outstanding. VPN Gate relays are volunteer-operated by third parties, not LifeLink; do not use unknown relays or unreviewed provider profiles for sensitive traffic. SoftEther and IKEv2/IPsec are not yet connectable, and LifeLink does not silently translate unsupported protocols.

## Local apps

Local Windows and Waydroid app launchers can be configured in `%LOCALAPPDATA%\LifeLink\local-apps.json`. The starter file includes the existing Waydroid package examples. The file supports:

- `kind: "windows"` with an absolute `.exe` path. Environment variables such as `%WINDIR%` are expanded. Optional `args` are passed as separate process arguments.
- `kind: "waydroid"` with an Android package ID and WSL distribution name.

Native Windows and Android apps launch as their own windows. They are not composited inside the WebView2 surface.

## Boundaries and remaining work

- The integrated WebView2 browser, Apps handoff and Browser Data Library are the first implementation stage.
- Per-website Direct → Proxy → VPN fallback, pre-flight compatibility assessment and automated connection recommendations are not implemented in this stage. The native LifeLink VPN subsystem is implemented in the desktop host and uses Windows' built-in networking stack.
- External browsers' live open tabs, saved passwords databases, cookie stores, autofill secrets and payment stores are not bulk-decrypted. Use supported explicit exports where available.
- The hosted PWA cannot host the native WebView2 surface. It hands browser/app actions to LifeLink Desktop or offers the desktop download workflow.
- WebView2 permissions such as camera, microphone and location are requested per website.

### Startup and background-runtime diagnostics

The desktop host writes startup checkpoints and full exception details to `%LOCALAPPDATA%\LifeLink\Logs\startup.log`. The background-agent launcher writes process-launch checks and errors to `%LOCALAPPDATA%\LifeLink\BackgroundAgent\host.log`; the agent itself writes its runtime status to `%LOCALAPPDATA%\LifeLink\BackgroundAgent\agent.log`. The background agent is started before the WPF main window and WebView2 initialization, so it can still launch if browser initialization fails. In the installed package its executable and runtime files are under `current\BackgroundAgent\`.

The normal LifeLink website remains usable in Edge, mobile browsers and as an installed PWA. The full native browsing surface requires LifeLink Desktop.

## Windows installation and updates

The recommended Windows download is an architecture-specific offline Setup EXE. It embeds the LifeLink MSI, which carries cryptographically verified OpenVPN and WireGuard runtime payloads for on-demand installation. No separate VPN GUI is launched.

| Architecture | Recommended setup | Standalone MSI | Portable ZIP |
| --- | --- | --- | --- |
| x64 | `LifeLink-Setup-win-x64.exe` | `LifeLink-Installer-win-x64.msi` | `LifeLink-Portable-win-x64.zip` |
| x86 | `LifeLink-Setup-win-x86.exe` | `LifeLink-Installer-win-x86.msi` | `LifeLink-Portable-win-x86.zip` |
| ARM64 | `LifeLink-Setup-win-arm64.exe` | `LifeLink-Installer-win-arm64.msi` | `LifeLink-Portable-win-arm64.zip` |

The default installation location is `C:\Program Files\RHAQUE300\LifeLink`. The portable ZIP contains the self-contained app and BackgroundAgent files only; it does not include network-driver runtimes, register a Start menu entry or self-update. Install LifeLink with the Setup EXE/MSI to use bundled OpenVPN and WireGuard profile imports.

MSI-installed LifeLink checks the public GitHub release feed every time the desktop app opens. Settings also provides **Check for updates**. Each full Windows Velopack update includes the architecture-matched LifeLink application payload and is applied after LifeLink closes, with administrator approval when Windows requires it. User data remains under `%LOCALAPPDATA%\LifeLink`, separate from the application folder.
