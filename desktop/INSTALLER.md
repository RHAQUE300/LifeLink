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

The setup EXE is an offline WiX bundle containing the LifeLink MSI. The MSI includes cryptographically verified official OpenVPN Community and WireGuard for Windows runtime installers for the matching architecture. LifeLink installs or repairs the relevant runtime on demand only when you import a profile for that protocol; normal app installation does not install either runtime. The VPN Gate SSTP/L2TP connector uses the networking stack already included with Windows. LifeLink controls the provider engines from its own workspace and does not launch a separate VPN GUI or tray application.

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

## VPN firewall protection

The first VPN connection also installs LifeLink's Windows Defender Firewall kill-switch rules. Windows may show a separate administrator approval prompt; approve it to let LifeLink configure the firewall policy. If approval is cancelled, or Windows Defender Firewall is disabled for any network profile, LifeLink will not report the VPN as connected.

The current policy blocks public IPv4 traffic other than the selected relay, off-tunnel IPv6, and common DNS/name-resolution ports on wired and wireless interface types. It is limited protection, not a guarantee for every adapter or every DNS mechanism. The VPN page describes the active protection boundary.

The firewall rules are deliberately retained if LifeLink exits unexpectedly. On the next launch, use **Disconnect** to disconnect any saved LifeLink RAS session and remove the retained rules. LifeLink removes the rules only after Windows confirms the tunnel is disconnected. If Windows cannot verify teardown, the firewall lock stays in place rather than silently restoring direct internet access.
