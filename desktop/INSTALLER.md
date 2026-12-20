# LifeLink Desktop Windows installers

## Choose the matching Windows package

The latest LifeLink GitHub Release provides a direct per-machine MSI installer and a separate portable ZIP fallback for each supported Windows architecture:

| Windows architecture | Installer (recommended) | Portable fallback |
| --- | --- | --- |
| x64 (most Intel/AMD PCs) | `LifeLink-Installer-win-x64.msi` | `LifeLink-Portable-win-x64.zip` |
| x86 (32-bit Windows) | `LifeLink-Installer-win-x86.msi` | `LifeLink-Portable-win-x86.zip` |
| ARM64 (Snapdragon/Windows on ARM) | `LifeLink-Installer-win-arm64.msi` | `LifeLink-Portable-win-arm64.zip` |

Use the MSI matching the Windows architecture. On Windows on ARM, prefer the native ARM64 installer.

## Recommended installation

1. Download the matching `LifeLink-Installer-<architecture>.msi` file.
2. Double-click the MSI and approve the Windows administrator prompt.
3. Windows Installer installs LifeLink for the machine and registers a **LifeLink** shortcut in the Windows Start menu.
4. Launch LifeLink from Start. Microsoft Edge WebView2 Evergreen Runtime is required; .NET is self-contained in the installer.

The installer is a direct MSI; it is no longer hidden inside an installer ZIP or launched through a separate script. The default per-machine destination is `C:\Program Files\RHAQUE300\LifeLink`. The Windows build is not currently signed with a code-signing certificate, so SmartScreen or an unknown-publisher prompt may appear.

## Portable recovery option

The portable ZIP is deliberately kept as a separate fallback in case an MSI cannot be installed on a particular PC.

1. Download the matching `LifeLink-Portable-<architecture>.zip`.
2. Extract the ZIP to a folder you can write to.
3. Run `LifeLink.exe` from that extracted folder.

The portable ZIP contains the self-contained Windows app and its dedicated background agent; it is not an MSI wrapped in a ZIP. It does not register a Start menu entry and does not self-update. To update a portable copy, download the newer portable ZIP for the same architecture and extract it over a closed copy of the existing folder.

## Updates and user data

MSI-installed copies use their architecture-specific Velopack update channel (`win-x64`, `win-x86` or `win-arm64`). LifeLink checks GitHub when the desktop app starts; the Settings page also includes **Check for updates**. Updates download silently and are applied after LifeLink closes. When replacing files under Program Files, Velopack can request administrator approval.

Your LifeLink account, browser profile, settings and local data remain under `%LOCALAPPDATA%\LifeLink`, separate from the application folder. Installing or updating LifeLink does not move or delete this data.

The installer continues to use the same LifeLink application identity across supported architectures. Use only one architecture's installed copy on a given Windows installation.
