# LifeLink Desktop Windows installers

## Choose the matching Windows package

The standard download is a single offline setup EXE for each supported Windows architecture.

| Windows architecture | Setup | Portable fallback |
| --- | --- | --- |
| x64 | `LifeLink-Setup-win-x64.exe` | `LifeLink-Portable-win-x64.zip` |
| x86 | `LifeLink-Setup-win-x86.exe` | `LifeLink-Portable-win-x86.zip` |
| ARM64 | `LifeLink-Setup-win-arm64.exe` | `LifeLink-Portable-win-arm64.zip` |

On Windows on ARM, prefer the native ARM64 setup.

## Recommended installation

1. Download and run the matching `LifeLink-Setup-<architecture>.exe`.
2. Approve the Windows administrator prompt for the machine-wide LifeLink installation.
3. Launch LifeLink from the Windows Start menu.

The setup EXE is an offline WiX bundle containing the LifeLink MSI. It does not download, install or configure any third-party VPN application or runtime. LifeLink's initial VPN connector uses the networking stack already included with Windows.

The default destination is `C:\Program Files\RHAQUE300\LifeLink`. The Windows setup bundle is not currently signed with a LifeLink code-signing certificate, so SmartScreen or an unknown-publisher prompt may appear.

## Advanced MSI and portable options

| Architecture | Standalone MSI |
| --- | --- |
| x64 | `LifeLink-Installer-win-x64.msi` |
| x86 | `LifeLink-Installer-win-x86.msi` |
| ARM64 | `LifeLink-Installer-win-arm64.msi` |

The portable ZIP contains the self-contained app and BackgroundAgent files. It does not register a Start menu entry or self-update.

1. Download the matching portable ZIP.
2. Extract it to a folder you can write to.
3. Run `LifeLink.exe`.

To update a portable copy, download the newer ZIP for the same architecture and extract it over a closed copy of the existing folder.

## Updates and user data

MSI-installed LifeLink copies use their architecture-specific Velopack update channel (`win-x64`, `win-x86` or `win-arm64`). LifeLink checks GitHub when the desktop app starts; Settings also includes **Check for updates**. Updates download while LifeLink is running and are applied after it closes. When replacing files under Program Files, Velopack can request administrator approval.

Your LifeLink account, browser profile, settings and local data remain under `%LOCALAPPDATA%\LifeLink`, separate from the application folder. Installing or updating LifeLink does not move or delete this data.
