# LifeLink Desktop Windows installers

## Choose the matching Windows package

The standard download is a **single offline setup EXE** for each supported Windows architecture. It bundles both the LifeLink MSI and the matching official OpenVPN Community MSI:

| Windows architecture | Recommended setup | Portable fallback |
| --- | --- | --- |
| x64 (most Intel/AMD PCs) | `LifeLink-Setup-win-x64.exe` | `LifeLink-Portable-win-x64.zip` |
| x86 (32-bit Windows) | `LifeLink-Setup-win-x86.exe` | `LifeLink-Portable-win-x86.zip` |
| ARM64 (Snapdragon/Windows on ARM) | `LifeLink-Setup-win-arm64.exe` | `LifeLink-Portable-win-arm64.zip` |

Use the setup EXE matching the Windows architecture. On Windows on ARM, prefer the native ARM64 setup.

## Recommended installation

1. Download and run the matching `LifeLink-Setup-<architecture>.exe`.
2. Approve the Windows administrator prompt. This is required to install the system VPN driver and LifeLink machine-wide.
3. LifeLink Setup checks for the official OpenVPN Community package, installs it first when missing, and then installs LifeLink. If the matching OpenVPN version is already installed, Windows Installer detects it and does not reinstall it.
4. Launch LifeLink from the Windows Start menu. Microsoft Edge WebView2 Evergreen Runtime is required; .NET is self-contained in the LifeLink package.

The setup EXE is a WiX Burn bundle with both MSI payloads embedded. It is an offline installer: it does not need WinGet, Chocolatey, a separate OpenVPN download, or an internet connection during installation. The OpenVPN Community MSI is downloaded from the official OpenVPN release host during CI and its detached GnuPG signature is verified against OpenVPN's pinned security signing key before being embedded. OpenVPN is installed as its own Windows Installer product and remains installed if LifeLink is later uninstalled.

The OpenVPN component is pinned to OpenVPN Community 2.7.10, installer build I001. The build uses the upstream architecture-specific ARM64, x64 or x86 MSI. Updating this dependency requires an explicit version and signing-key review. See [third-party notices](installer/THIRD_PARTY_NOTICES.md).

The default LifeLink destination is `C:\Program Files\RHAQUE300\LifeLink`. The Windows setup bundle is not currently signed with a LifeLink code-signing certificate, so SmartScreen or an unknown-publisher prompt may appear.

### Existing LifeLink installations

If LifeLink was installed previously using the app-only MSI, its next in-app update includes the architecture-matched, signature-verified OpenVPN MSI inside the Velopack full update package. After Velopack applies the app update, the updated app checks the installed OpenVPN version and, when needed, requests Windows administrator approval to install or upgrade OpenVPN before the LifeLink interface starts. If approval is cancelled or installation fails, LifeLink reports the failure and retries on the next launch rather than silently marking the dependency step complete. Existing OpenVPN configuration and LifeLink data under `%LOCALAPPDATA%\LifeLink` are not deleted. Portable ZIP copies do not self-update; use the bundled Setup EXE to migrate them.

## Advanced MSI and portable options

The architecture-specific standalone LifeLink MSI is retained as a CI/build fallback, but is no longer published as the normal public download. It is not a Burn chain installer; the verified OpenVPN MSI is carried in the app payload and LifeLink's startup dependency gate installs it with UAC when required:

| Architecture | App-only MSI |
| --- | --- |
| x64 | `LifeLink-Installer-win-x64.msi` |
| x86 | `LifeLink-Installer-win-x86.msi` |
| ARM64 | `LifeLink-Installer-win-arm64.msi` |

The standalone MSI is not the recommended fresh-install path; use the bundled Setup EXE for the clearest single-step installation experience.

The portable ZIP is also app-only and does not install OpenVPN or its system driver. It is a recovery option for users who already have the VPN prerequisite installed or do not need native VPN. It does not register a Start menu entry and does not self-update:

1. Download the matching `LifeLink-Portable-<architecture>.zip`.
2. Extract it to a folder you can write to.
3. Run `LifeLink.exe` from that folder.

To update a portable copy, download the newer portable ZIP for the same architecture and extract it over a closed copy of the existing folder.

## Updates and user data

MSI-installed LifeLink copies use their architecture-specific Velopack update channel (`win-x64`, `win-x86` or `win-arm64`). LifeLink checks GitHub when the desktop app starts; the Settings page also includes **Check for updates**. The full update package contains both the LifeLink app update and the matching official OpenVPN Community MSI. Updates download while LifeLink is running and are applied after it closes. On the next launch, LifeLink verifies OpenVPN's installed version and runs the bundled MSI only when an upgrade is required, using the normal Windows UAC administrator prompt. LifeLink will not start past the dependency gate until OpenVPN is verified; a cancelled or failed installation is logged and retried at the next launch. The MSI package is signature-verified during CI before it is included in the Velopack package. When replacing files under Program Files, Velopack can also request administrator approval.

Your LifeLink account, browser profile, settings and local data remain under `%LOCALAPPDATA%\LifeLink`, separate from the application folder. Installing or updating LifeLink does not move or delete this data.

The installer continues to use the same LifeLink application identity across supported architectures. Use only one architecture's installed copy on a given Windows installation.
