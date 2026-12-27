# Third-party notices — LifeLink Windows

LifeLink does not redistribute WireGuard binaries, drivers, tunnel libraries or a third-party VPN application in its installer packages.

## Official WireGuard for Windows

When the user imports a WireGuard profile and the official application is not installed, LifeLink downloads the architecture-matched MSI from WireGuard's official Windows download index, verifies its Authenticode publisher signature, and installs it through Windows Installer with the documented `DO_NOT_LAUNCH=1` property. The official WireGuard application and its components remain installed and maintained by WireGuard LLC; LifeLink does not repackage or modify them.

The WireGuard product's own licence and notices are supplied by its official installer. No WireGuard or WireGuardNT source, DLL, driver or binary is included in the LifeLink Windows package.

## Windows networking components

The SSTP and L2TP/IPsec connectors use the Remote Access Service and networking components included with Windows. Windows remains responsible for its operating-system networking components and applicable Microsoft terms.
