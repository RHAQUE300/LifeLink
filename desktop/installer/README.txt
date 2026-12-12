LifeLink Windows ARM64 installer

1. Extract this ZIP using File Explorer's "Extract All" option.
   Keep the default folder name: LifeLink-Installer-win-arm64.
2. Open the extracted folder and double-click Install-LifeLink.cmd.
3. Approve the Windows administrator prompt.
4. LifeLink installs to:
   C:\Program Files\RHAQUE300\LifeLink

After Windows confirms a successful installation, the installer removes this
downloaded ZIP and the default extracted installer folder automatically.
If installation is cancelled or fails, the ZIP and extracted files are kept.

The installer detects recognised older portable or per-user LifeLink installations
and retires those application copies after the new installation is verified.
Existing per-machine MSI installations are upgraded in place.

Your LifeLink account, browser sessions and local data remain under:
%LOCALAPPDATA%\LifeLink. This folder is never removed during migration.

A LifeLink shortcut is registered in the Windows Start menu with the LifeLink app icon. No Desktop shortcut is created.
Microsoft Edge WebView2 Evergreen Runtime is required.
