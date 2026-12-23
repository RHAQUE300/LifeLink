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
