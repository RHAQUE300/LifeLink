# LifeLink Desktop Windows installers

## Choose the matching Windows package

The standard download is a single offline setup EXE for each supported Windows architecture.

| Windows architecture | Setup | Portable fallback |
| --- | --- | --- |
| x64 | `LifeLink-Setup-win-x64.exe` | `LifeLink-Portable-win-x64.zip` |
| x86 | `LifeLink-Setup-win-x86.exe` | `LifeLink-Portable-win-x86.zip` |
| ARM64 | `LifeLink-Setup-win-arm64.exe` | `LifeLink-Portable-win-arm64.zip` |

On Windows on ARM, prefer the native ARM64 setup.
For VPN use, install the package matching the Windows OS architecture exactly (x86, x64 or ARM64). An emulated x86/x64 LifeLink process cannot install a mismatched WireGuard kernel driver.

## Recommended installation

1. Download and run the matching `LifeLink-Setup-<architecture>.exe`.
2. Approve the Windows administrator prompt for the machine-wide LifeLink installation.
3. Launch LifeLink from the Windows Start menu.

The setup EXE is an offline WiX bundle containing the LifeLink MSI. The LifeLink MSI carries the architecture-matched, Authenticode-verified official WireGuard for Windows MSI as an on-demand dependency. LifeLink installs or repairs the official WireGuard application only when a user first imports a WireGuard profile, using quiet Windows Installer mode (`/qn`) and `DO_NOT_LAUNCH=1` so neither the MSI UI nor the separate vendor tray window opens; Windows may still request administrator approval. WireGuard retains ownership of its signed binaries, driver, service manager and tunnel services; LifeLink invokes its documented command-line interface and displays connection status and controls in the LifeLink VPN workspace. Legacy SSTP and L2TP/IPsec RAS connectors remain internal compatibility code but are not exposed by the current WireGuard-only UI or used as fallback.

The default destination is `C:\Program Files\RHAQUE300\LifeLink`. The Windows setup bundle is not currently signed with a LifeLink code-signing certificate, so SmartScreen or an unknown-publisher prompt may appear.

## Advanced MSI and portable options

| Architecture | Standalone MSI |
| --- | --- |
| x64 | `LifeLink-Installer-win-x64.msi` |
| x86 | `LifeLink-Installer-win-x86.msi` |
| ARM64 | `LifeLink-Installer-win-arm64.msi` |

The portable ZIP contains the self-contained app, BackgroundAgent files and the architecture-matched, Authenticode-verified official WireGuard MSI under `WireGuard\`. It does not register a Start menu entry or self-update. Because a portable folder is user-writable, LifeLink will not automatically elevate an installer from it. To use WireGuard from a portable copy, install the bundled vendor MSI manually first, passing `DO_NOT_LAUNCH=1` (for example, x64: `msiexec.exe /i "WireGuard\wireguard-amd64-1.1.1.msi" DO_NOT_LAUNCH=1`; use the matching `x86` or `arm64` filename for that Windows architecture).

1. Download the matching portable ZIP.
2. Extract it to a folder you can write to.
3. Run `LifeLink.exe`.

To update a portable copy, download the newer ZIP for the same architecture and extract it over a closed copy of the existing folder.

## Disconnect before uninstalling

LifeLink's Velopack **before-uninstall** and **before-update** hooks invoke the same verified VPN disconnect path used by the Network page. If machine-wide cleanup is required, Windows may request administrator approval so LifeLink can ask the official WireGuard application to stop and remove its `WireGuardTunnel$LifeLink` service before the firewall policy is removed.

Still disconnect manually before uninstalling whenever possible: open LifeLink, select **Disconnect** on the Network page, wait until the status is disconnected, and close the application normally. Velopack's per-machine lifecycle hook is not itself an elevated Windows Installer custom action. If administrator approval is cancelled, the hook times out, or the app is forcibly terminated, cleanup cannot be guaranteed and the fail-closed firewall policy may remain. Reinstall the same desktop package and use **Disconnect** to recover. This limitation remains a release gate until the MSI lifecycle is validated on real Windows installations.

## Updates and user data

MSI-installed LifeLink copies use their architecture-specific Velopack update channel (`win-x64`, `win-x86` or `win-arm64`). LifeLink checks GitHub when the desktop app starts; Settings also includes **Check for updates**. Updates download while LifeLink is running and are applied after it closes. When replacing files under Program Files, Velopack can request administrator approval.

Your LifeLink account, browser profile, settings and local data remain under `%LOCALAPPDATA%\LifeLink`, separate from the application folder. Installing or updating LifeLink does not move or delete this data.

## Importing a WireGuard profile

In the LifeLink VPN page, select **Import WireGuard .conf** and choose the configuration file supplied by your VPN provider. LifeLink validates the profile and pins its public IPv4 endpoint. It then invokes the official `wireguard.exe /installtunnelservice` command through an elevated setup step. The official WireGuard application installs and owns the per-tunnel Windows service and its configuration handling; LifeLink does not host a replacement service or load WireGuard DLLs itself. The temporary LifeLink staging copy is removed after setup.

The initial importer supports one peer with full-tunnel IPv4 routing and optional full-tunnel IPv6 routing. Split-tunnel profiles, multiple peers, executable hooks, IPv6 outer endpoints and unsupported options are rejected. LifeLink does not provide WireGuard server keys or credentials; you must obtain a valid profile from a provider. WireGuard is not currently available as an automatically discovered VPN Gate free relay.

Use **Disconnect** to invoke the official `wireguard.exe /uninstalltunnelservice LifeLink` command. LifeLink retains its firewall lock unless Windows confirms the official tunnel service is gone, the adapter is down and its default routes are removed. Disconnecting the tunnel does not uninstall the WireGuard application. Uninstalling LifeLink also leaves the independently installed official WireGuard package in place.

## VPN firewall protection

The first VPN connection also installs LifeLink's Windows Defender Firewall kill-switch rules. Windows may show a separate administrator approval prompt; approve it to let LifeLink configure the firewall policy. If approval is cancelled, or Windows Defender Firewall is disabled for any network profile, LifeLink will not report the VPN as connected.

The current policy blocks public IPv4 traffic other than the selected relay, off-tunnel IPv6, and common DNS/name-resolution ports on wired and wireless interface types. At the selected relay it also blocks TCP/UDP ports outside the chosen VPN transport and blocks common raw-IP/control protocols. DNS rules exempt only that outer relay address, allowing a provider that uses UDP 53 or TCP 853 without opening DNS to other destinations. It is limited protection, not a guarantee for every adapter or every DNS mechanism. The VPN page describes the active protection boundary.

The firewall rules are deliberately retained if LifeLink exits unexpectedly. On the next launch, use **Disconnect** to disconnect any saved LifeLink RAS session or ask the official WireGuard application to stop and remove the LifeLink tunnel service, then remove the retained rules. LifeLink removes the rules only after Windows confirms the tunnel service/session, adapter and default routes are down. If Windows cannot verify teardown, the firewall lock stays in place rather than silently restoring direct internet access.
