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

## VPN firewall protection

The first VPN connection also installs LifeLink's Windows Defender Firewall kill-switch rules. Windows may show a separate administrator approval prompt; approve it to let LifeLink configure the firewall policy. If approval is cancelled, or Windows Defender Firewall is disabled for any network profile, LifeLink will not report the VPN as connected.

The current policy blocks public IPv4 traffic other than the selected relay, off-tunnel IPv6, and common DNS/name-resolution ports on wired and wireless interface types. It is limited protection, not a guarantee for every adapter or every DNS mechanism. The VPN page describes the active protection boundary.

The firewall rules are deliberately retained if LifeLink exits unexpectedly. On the next launch, use **Disconnect** to disconnect any saved LifeLink RAS session and remove the retained rules. LifeLink removes the rules only after Windows confirms the tunnel is disconnected. If Windows cannot verify teardown, the firewall lock stays in place rather than silently restoring direct internet access.

## WireGuard provider profiles

The full Setup EXE and standalone MSI include the architecture-matched, Authenticode-verified WireGuard for Windows tunnel runtime. LifeLink installs it on demand when you first connect an imported provider profile; Windows may request administrator approval. The provider runtime is pinned to version 1.1.1 in the current Windows package workflows. LifeLink uses the Windows tunnel service and does not launch the WireGuard tray manager.

The portable ZIP is an app-only fallback and does not bundle the WireGuard runtime. To use WireGuard from a portable copy, install the official WireGuard for Windows runtime separately first. The built-in SSTP/L2TP free-relay connections continue to use the networking stack already included with Windows.

In the VPN workspace, select a provider-supplied WireGuard `.conf` file. The first implementation accepts a single-peer full-tunnel profile of up to 32 KiB, requires a public IPv4 endpoint, rejects unsupported options such as executable hooks, and pins the endpoint IP after DNS validation. Profiles that do not meet these constraints are rejected rather than silently rewritten. The private-key profile is stored under `%LOCALAPPDATA%\\LifeLink\\Vpn\\WireGuard` with access limited to the signed-in user, Local System and Administrators.

The first WireGuard connection also activates LifeLink's persistent Windows firewall policy. LifeLink waits for a fresh authenticated peer handshake, verifies the effective IPv4 default route and checks that firewall protection remains active before showing the connection as established. Disconnect removes the tunnel service first and only then removes the firewall policy.
