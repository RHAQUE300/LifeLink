# Third-party notices — LifeLink Windows

LifeLink does not bundle or launch a third-party VPN desktop application.

The SSTP and L2TP/IPsec connectors use the Remote Access Service and networking components included with Windows. Windows remains responsible for its operating-system networking components and applicable Microsoft terms.

## WireGuard

LifeLink embeds the official WireGuard Windows tunnel-service library (MIT-licensed) and the unmodified prebuilt `wireguard.dll` runtime under WireGuard LLC's separate Prebuilt Binaries License. The prebuilt runtime is used only through its published `wireguard.h` API and is distributed alongside LifeLink, the software that uses it. The exact upstream license texts are included under `Licenses/`.

LifeLink does not include or launch the separate WireGuard desktop application. Users import their own provider-supplied `.conf` profile; its private key is stored locally with restricted access and deleted only after the tunnel service is confirmed stopped.
