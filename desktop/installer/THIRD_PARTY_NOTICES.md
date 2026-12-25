# Third-party notices — LifeLink Windows Setup

LifeLink Windows Setup includes the **unmodified official OpenVPN Community Windows MSI** as a separate chained installer package. LifeLink does not repackage OpenVPN binaries or drivers.

- Upstream project: https://openvpn.net/community/
- Upstream Windows installer downloads and detached signatures: https://community.openvpn.net/Downloads
- Included version: OpenVPN Community 2.7.10, installer build I001
- OpenVPN source archive: https://swupdate.openvpn.org/community/releases/openvpn-2.7.10.tar.gz
- OpenVPN source license file: https://github.com/OpenVPN/openvpn/blob/v2.7.10/COPYING
- OpenVPN Windows installer verification instructions and signing-key fingerprint: https://openvpn.net/community-docs/sig/
- Signing-key fingerprint pinned by LifeLink's build: F554 A368 7412 CFFE BDEF E0A3 12F5 F7B4 2F2B 01E7

The OpenVPN MSI is downloaded directly from the official OpenVPN release host during the LifeLink build and its detached GnuPG signature is verified against the pinned OpenVPN security key before it can be embedded in the setup bundle. The OpenVPN package is installed as its own Windows Installer product and is not removed when LifeLink is uninstalled.

OpenVPN is an independent upstream project. Its trademarks, license, source code, installer, and driver remain the responsibility of their respective upstream maintainers. See the upstream links above for the applicable license terms and corresponding source materials.


## WireGuard for Windows

LifeLink includes the **unmodified official WireGuard for Windows MSI** inside its signed LifeLink app package as a separate vendor payload. LifeLink installs it on demand when a user first connects with a WireGuard profile; it is not a separate Burn UI or chained package. LifeLink does not repackage WireGuard binaries or its signed Windows tunnel driver.

- Upstream project: https://www.wireguard.com/
- Official Windows downloads and architecture-specific MSIs: https://download.wireguard.com/windows-client/
- Included version: WireGuard for Windows 1.1.1 (x64, x86 or ARM64 MSI)
- Upstream Windows source and license: https://git.zx2c4.com/wireguard-windows/about/COPYING
- Enterprise tunnel-service documentation: https://github.com/WireGuard/wireguard-windows/blob/master/docs/enterprise.md

The architecture-matched MSI is downloaded from the official WireGuard Windows host during CI and its Authenticode signature is verified before it is embedded inside the LifeLink app MSI and full update package. LifeLink invokes it with DO_NOT_LAUNCH=1 so installation does not open WireGuard's separate manager UI. LifeLink uses the official tunnel-service interface for each imported provider profile and renders its own controls/status in the LifeLink workspace. WireGuard remains an independent upstream project; its trademarks, source code, installer, driver and license remain the responsibility of its maintainers.
