# LifeLink Desktop Windows installers

## Choose the matching Windows package

The standard download is a **single offline setup EXE** for each supported Windows architecture. It bundles one LifeLink MSI. That MSI also carries the matching official OpenVPN Community and WireGuard for Windows MSIs as application payload files:

| Windows architecture | Recommended setup | Portable fallback |
| --- | --- | --- |
| x64 (most Intel/AMD PCs) | `LifeLink-Setup-win-x64.exe` | `LifeLink-Portable-win-x64.zip` |
| x86 (32-bit Windows) | `LifeLink-Setup-win-x86.exe` | `LifeLink-Portable-win-x86.zip` |
| ARM64 (Snapdragon/Windows on ARM) | `LifeLink-Setup-win-arm64.exe` | `LifeLink-Portable-win-arm64.zip` |

Use the setup EXE matching the Windows architecture. On Windows on ARM, prefer the native ARM64 setup.

## Recommended installation

1. Download and run the matching `LifeLink-Setup-<architecture>.exe`.
2. Approve the Windows administrator prompt. This is required to install the system VPN driver and LifeLink machine-wide.
3. LifeLink Setup installs the LifeLink app package. The first time a user connects through either protocol, LifeLink checks for that engine and requests administrator approval to install or repair it only when needed. Each vendor MSI is invoked directly by LifeLink with its own GUI suppressed; neither vendor UI is opened. Unused engines are not installed and no VPN-related UAC prompt appears merely because LifeLink starts.
4. Launch LifeLink from the Windows Start menu. Microsoft Edge WebView2 Evergreen Runtime is required; .NET is self-contained in the LifeLink package.

The setup EXE is a WiX Burn bundle containing the LifeLink MSI. The LifeLink MSI embeds both architecture-matched VPN runtime MSIs, and CI extracts the app MSI as an administrative image to verify both files are physically present. This is an offline installer: it does not need WinGet, Chocolatey, separate VPN client downloads, or an internet connection during installation. The OpenVPN Community MSI is downloaded from the official OpenVPN release host and its detached GnuPG signature is verified against OpenVPN's pinned security key. The WireGuard MSI is downloaded from WireGuard's official Windows download host and its Authenticode signature is verified in CI. Both runtimes are installed as separate Windows Installer products and remain installed if LifeLink is later uninstalled.

The VPN components are pinned to OpenVPN Community 2.7.10-I001 and WireGuard for Windows 1.1.1. The build uses upstream architecture-specific ARM64, x64 or x86 MSIs. Updating either dependency requires an explicit version and signature review. See [third-party notices](installer/THIRD_PARTY_NOTICES.md).

The default LifeLink destination is `C:\Program Files\RHAQUE300\LifeLink`. The Windows setup bundle is not currently signed with a LifeLink code-signing certificate, so SmartScreen or an unknown-publisher prompt may appear.

### Existing LifeLink installations

If LifeLink was installed previously using the app-only MSI, its next in-app update includes the architecture-matched, signature-verified OpenVPN and WireGuard MSIs inside the Velopack full update package. After Velopack applies the app update, the updated app checks both runtimes and requests administrator approval only when a repair is required. Either installation can fail independently without preventing LifeLink from opening; the affected provider option displays an actionable runtime message. Existing OpenVPN configuration and LifeLink data under `%LOCALAPPDATA%\LifeLink` are not deleted. Portable ZIP copies do not self-update; use the bundled Setup EXE to migrate them.

## Advanced MSI and portable options

The architecture-specific standalone LifeLink MSI is retained as a CI/build fallback, but is no longer published as the normal public download. It is not a Burn chain installer; it carries the verified OpenVPN and WireGuard MSIs in its app payload and LifeLink attempts to repair/install either runtime with UAC when required:

| Architecture | App-only MSI |
| --- | --- |
| x64 | `LifeLink-Installer-win-x64.msi` |
| x86 | `LifeLink-Installer-win-x86.msi` |
| ARM64 | `LifeLink-Installer-win-arm64.msi` |

The standalone MSI is not the recommended fresh-install path; use the bundled Setup EXE for the clearest single-step installation experience.

The portable ZIP is also app-only and does not carry or install OpenVPN, WireGuard or their system drivers. It is a recovery option for users who already have whichever VPN runtime they intend to use or do not need native VPN. It does not register a Start menu entry and does not self-update:

1. Download the matching `LifeLink-Portable-<architecture>.zip`.
2. Extract it to a folder you can write to.
3. Run `LifeLink.exe` from that folder.

To update a portable copy, download the newer portable ZIP for the same architecture and extract it over a closed copy of the existing folder.

## Updates and user data

MSI-installed LifeLink copies use their architecture-specific Velopack update channel (`win-x64`, `win-x86` or `win-arm64`). LifeLink checks GitHub when the desktop app starts; the Settings page also includes **Check for updates**. The full update package contains the LifeLink app update plus the matching OpenVPN Community and WireGuard MSIs. Updates download while LifeLink is running and are applied after it closes. On the first connection attempt for each provider protocol, LifeLink checks the installed engine version and attempts to install or repair that runtime with Windows UAC when required. Neither VPN engine is a workspace startup prerequisite: if OpenVPN is unavailable, LifeLink still opens and WireGuard profiles remain usable; if WireGuard is unavailable, the existing OpenVPN/VPN Gate path remains usable. A cancelled or failed dependency installation is logged and only that provider option reports that its engine is unavailable; the other VPN engine and rest of LifeLink remain usable. Both MSI packages are signature-verified during CI before they are included in the Velopack package. When replacing files under Program Files, Velopack can also request administrator approval.

Your LifeLink account, browser profile, settings and local data remain under `%LOCALAPPDATA%\LifeLink`, separate from the application folder. Installing or updating LifeLink does not move or delete this data.

The installer continues to use the same LifeLink application identity across supported architectures. Use only one architecture's installed copy on a given Windows installation.


## Unified VPN provider support

The Windows LifeLink VPN workspace supports two native provider profile formats through one importer:

- **OpenVPN:** .ovpn/.conf profiles run through the official OpenVPN Community command-line engine; VPN Gate's built-in free relay directory also uses this engine.
- **WireGuard:** .conf profiles run through the official WireGuard tunnel service. LifeLink invokes /installtunnelservice and /uninstalltunnelservice directly and never launches the separate WireGuard tray manager. The official tunnel service exposes peer handshake and transfer information to LifeLink for its own live status panel.

WireGuard is pinned to 1.1.1 and bundled for x64, x86 and ARM64. Its signed MSI is embedded in the offline setup and full update payload. A portable ZIP does not install the driver. Imported WireGuard profiles are validated, and unsafe custom command hooks are rejected. Temporary private-key configuration files are stored under `%LOCALAPPDATA%` and ACL-restricted to the signed-in user, Local System and Administrators and are removed only after LifeLink confirms that the tunnel service has stopped.

The free VPN Gate directory is OpenVPN-only. LifeLink does not convert an OpenVPN profile into WireGuard or claim that WireGuard providers can use VPN Gate relays; a WireGuard configuration must be supplied by the chosen provider. New LifeLink Windows installs select only the OpenVPN command-line engine, OpenSSL and tunnel drivers from the upstream MSI; the separate OpenVPN tray GUI and its logon-start feature are not selected. LifeLink remains the single VPN interface.
