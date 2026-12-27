# Third-party notices — LifeLink Windows

LifeLink includes optional, vendor-provided VPN runtime installers in its Windows MSI and full update packages. They are installed only when a user explicitly connects an imported profile for the corresponding protocol. LifeLink does not launch either vendor's separate GUI or tray application.

## OpenVPN Community for Windows

- Component: OpenVPN Community 2.7.10 Windows MSI.
- License: GNU General Public License version 2 (GPL-2.0), subject to the upstream notices and exceptions in the distributed source.
- Upstream source and license: https://github.com/OpenVPN/openvpn
- Windows build and installer source: https://github.com/OpenVPN/openvpn-build
- Community downloads: https://openvpn.net/community-downloads/
- Legal and redistribution terms: https://openvpn.net/legal/

The binary is obtained from the official OpenVPN Community distribution and its detached signature is verified against the pinned OpenVPN release-signing fingerprint during package creation. LifeLink is not affiliated with or endorsed by OpenVPN Inc. “OpenVPN” is used only to identify the interoperable protocol/runtime.

## WireGuard for Windows

- Component: official WireGuard for Windows 1.1.1 MSI (architecture-specific).
- WireGuard for Windows project license: MIT.
- WireGuardNT/kernel component license: GPL-2.0.
- Official Windows source: https://git.zx2c4.com/wireguard-windows
- Project and installation information: https://www.wireguard.com/install/
- License information: https://www.wireguard.com/

The official MSI is obtained from the WireGuard download host and its Authenticode signature is verified during package creation. “WireGuard” is a third-party trademark; LifeLink is not affiliated with or endorsed by the WireGuard project.

## Distribution and source availability

The vendor binaries are redistributed unchanged as optional installer payloads. Their upstream license terms, notices and corresponding source availability remain controlled by their respective upstream projects. See the source and license links above for the complete applicable license texts and source trees. LifeLink's own source code and license are separate from these third-party components.
