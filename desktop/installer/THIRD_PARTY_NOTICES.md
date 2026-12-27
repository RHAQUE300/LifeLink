# Third-party notices — LifeLink Windows

The Windows LifeLink installer includes the official, architecture-matched WireGuard for Windows MSI as an optional dependency. LifeLink installs it only when a user imports a WireGuard profile. The MSI is distributed unchanged after its Authenticode signature is verified during the build. LifeLink uses the official vendor CLI to manage tunnels and does not embed WireGuard binaries or implement a replacement tunnel service.

## WireGuard for Windows

- Component: official WireGuard for Windows 1.1.1 MSI (x86, x64 or ARM64).
- WireGuard for Windows project license: MIT. The applicable project license text is included in `licenses/WireGuard-Windows-MIT.txt`.
- WireGuardNT/kernel component license: GNU General Public License version 2 (GPL-2.0). The license text is included in `licenses/GPL-2.0-WireGuardNT.txt`.
- Official Windows source: https://git.zx2c4.com/wireguard-windows
- WireGuardNT source: https://git.zx2c4.com/wireguard-nt
- Official download and installation information: https://www.wireguard.com/install/
- Official Windows enterprise/CLI documentation: https://github.com/WireGuard/wireguard-windows/blob/master/docs/enterprise.md

The MSI is downloaded from the official WireGuard download host and its Authenticode signature is verified during package creation. LifeLink invokes the documented `wireguard.exe /installtunnelservice` and `/uninstalltunnelservice` commands. The installer uses `DO_NOT_LAUNCH=1` so the WireGuard tray UI is not opened; tunnel controls and status are presented in LifeLink. “WireGuard” is a third-party trademark. LifeLink is not affiliated with or endorsed by the WireGuard project.

## Windows networking components

The SSTP and L2TP/IPsec connectors use the Remote Access Service and networking components included with Windows. Windows remains responsible for its operating-system networking components and applicable Microsoft terms.

## Distribution and source availability

The official WireGuard MSI is redistributed unchanged as an optional installer payload. The upstream source trees and license notices remain controlled by the WireGuard project. LifeLink's own source code and license are separate from these third-party components.
