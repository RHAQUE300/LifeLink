# LifeLink Desktop Windows ARM64 installer

## One-time installation

The supported native Windows ARM64 download is LifeLink-Installer-win-arm64.zip from the public LifeLink GitHub Releases page.

1. Download LifeLink-Installer-win-arm64.zip.
2. In File Explorer, choose **Extract All** and keep the default extracted folder name, LifeLink-Installer-win-arm64.
3. Open that folder and double-click Install-LifeLink.cmd.
4. Approve the Windows administrator prompt. The installer uses a per-machine Velopack MSI and installs LifeLink to C:\Program Files\RHAQUE300\LifeLink.
5. After Windows Installer succeeds and the installed application files are verified, the launcher removes the downloaded ZIP and its default extracted installer folder. If installation is cancelled or fails, the downloaded ZIP and extracted files are deliberately kept.

The installer registers a **LifeLink** shortcut in the Windows Start menu using the embedded LifeLink icon. No Desktop shortcut is created. LifeLink is launched at the end of a successful installation. Its icon is also used by the native window, taskbar and Alt+Tab switcher. Microsoft Edge WebView2 Evergreen Runtime is required; .NET is self-contained in the package.

## GitHub update behaviour

LifeLink uses Velopack's GithubSource to read the public Windows ARM64 release feed from this repository. The same update feed and release packages are used by both the initial per-machine MSI installation and any existing managed portable copy.

- LifeLink checks GitHub on every successful desktop launch. It does not run a six-hour timer or an independent background service.
- The Settings page includes **Check for updates** to trigger an additional manual check.
- Updates download silently while LifeLink is open.
- On normal application close, Velopack applies the verified update. The next launch starts the new version.
- When an update needs to replace files under Program Files, Velopack's Windows updater requests administrator approval. The app folder is not made writable to ordinary users.

The updater stores staged packages in the current user's AppData when the application root is not writable. Velopack's updater can then elevate only the apply operation to replace the protected application files. The downloaded package is not installed by copying files into Program Files from the LifeLink process itself.

## User data and existing installations

LifeLink's browser profile, settings, and local application data remain under %LOCALAPPDATA%\LifeLink, separate from the application package. Installing or updating LifeLink does not move, replace, or delete this directory.

The installer recognises earlier LifeLink portable/Velopack folders and previous per-user MSI installs. It verifies the new Program Files installation first, then removes only recognised old application folders and obsolete shortcuts. Existing per-machine MSI installs are upgraded in place by Windows Installer. If a previous LifeLink process is still running, close it before installing; the installer will stop rather than risk leaving a duplicate or deleting files in use. The separate %LOCALAPPDATA%\LifeLink user-data and WebView2 profile directory is explicitly excluded from cleanup.

After the one-time MSI installation, future versions are checked and downloaded by LifeLink itself; there is no need to manually download another installer ZIP.

## Release and security

The Windows ARM64 release pipeline publishes the MSI inside LifeLink-Installer-win-arm64.zip, together with the launch script, and publishes the Velopack full update package and releases.win-arm64.json feed used for automatic updates.

The repository does not currently configure a Windows code-signing certificate. Windows may therefore display an unknown-publisher or SmartScreen warning. Velopack validates update package checksums against its release feed, but checksums do not replace publisher code signing.

Only the native Windows ARM64 update channel is currently enabled. The x64, x86, and macOS CI builds do not use this Windows ARM64 updater channel.
