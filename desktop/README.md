# LifeLink

LifeLink for Windows is the optional local companion for the LifeLink PWA. It adds a real, local browser runtime and a small native app-launch bridge without replacing the hosted PWA or adding a paid browser/proxy service.

## Why this exists

A website loaded in an iframe is still subject to the provider's framing policy. A PWA also cannot run arbitrary Windows or Android binaries. LifeLink Desktop uses Microsoft Edge WebView2 as a top-level browser surface for websites, while a local adapter starts configured Windows or Waydroid applications as separate OS windows.

- Websites run their original HTML, CSS, JavaScript, navigation and form controls in WebView2.
- The LifeLink PWA remains underneath while the original website opens in a floating window above it, matching the original inline-window interaction. Drag its title bar to move it, use the lower-right grip to resize, maximize it when needed, or close it to return to the workspace. The translucent controls bar auto-hides and reappears when the pointer reaches the top edge.
- This is an integrated floating viewer: the app's original JavaScript, forms, navigation and sign-in run in their own top-level browser context while LifeLink stays on screen. It is not an iframe, DOM injection, or a security-policy bypass.
- WebView2 uses a persistent local profile at `%LOCALAPPDATA%\LifeLink\WebView2`. Site sessions are separate from your normal Edge profile; sign in to each site once in LifeLink.
- Local Windows and Waydroid app launchers are allow-listed in `%LOCALAPPDATA%\LifeLink\local-apps.json`.
- The external website view does not receive LifeLink's native message bridge. The host only accepts native launch messages from the LifeLink Pages origin.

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
5. Try a site that refuses iframe embedding (for example, a normal Google account page or another app you use). Its own sign-in and controls should run in the floating app window where the provider permits WebView2. If the provider blocks embedded sign-in, use **Open in browser**.
5. The **On this device** section shows local launchers provided by the desktop companion.

## Configure local apps

On first run, the companion creates:

`%LOCALAPPDATA%\LifeLink\local-apps.json`

The starter file includes Microsoft Edge for Android and Google Play Store package IDs for the existing `Ubuntu-24.04` Waydroid setup. Verify those packages are present on this device, then use [local-apps.example.json](local-apps.example.json) as a template for additional Windows or Android apps. The file supports:

- `kind: "windows"` with an absolute `.exe` path. Environment variables such as `%WINDIR%` are expanded. Optional `args` are passed as separate process arguments.
- `kind: "waydroid"` with an Android package ID and WSL distribution name. For example, use `Ubuntu-24.04` for a Waydroid installation in that distro.

The Waydroid system tile opens the Android environment using `waydroid show-full-ui`. Package launchers call `waydroid app launch <packageId>`. Android apps appear in their own WSLg windows; they are launched by LifeLink but are not composited inside the WebView2 surface. Waydroid must be installed and usable in the selected WSL distribution.

Restart LifeLink Desktop after editing the local app list.

## Remove LifeLink for Windows

The current release is a portable ZIP, not a system installer. In **Settings → Uninstall LifeLink**, choose **Open program folder**, close LifeLink, then delete the extracted program folder. The separate `%LOCALAPPDATA%\\LifeLink` folder contains the WebView2 profile and local launcher configuration; delete it only when you also want to remove those local settings and site sessions. A one-file downloader/installer is planned separately and is not part of this ZIP release.

## Boundaries

- This is a Windows desktop runtime, not a web-only iframe workaround. It does not bypass site authentication, provider policy, DRM, anti-bot checks, or OAuth rules. Some identity providers require the system browser; use **Open in browser** where a provider blocks embedded authentication.
- Apps that require camera, microphone, location or other WebView2 permissions ask before access.
- Native Windows/Android apps launch as separate windows. Embedding arbitrary native app windows inside a browser surface requires app-specific window hosting or a remote-display protocol and is not part of this first version.
- The normal LifeLink website remains usable in Edge, mobile browsers and as an installed PWA. Those browser-only environments cannot host this unrestricted second browser surface, so external apps open in a regular browser tab there. The integrated floating viewer requires LifeLink for Windows.

No passwords are collected by the local launcher. Browser cookies and site storage stay in WebView2's user data folder on this PC.
