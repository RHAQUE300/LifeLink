# Third-party notices — LifeLink Windows

LifeLink does not launch a third-party VPN graphical client. It owns the VPN import UI, provider configuration validation, connection policy, service lifecycle, route checks and firewall control.

## WireGuard for Windows tunnel runtime

The full Windows Setup/MSI and update packages include the architecture-matched official WireGuard for Windows MSI payload. LifeLink installs it on demand, verifies its Authenticode signature, and uses the Windows tunnel service interface. It passes the MSI property `DO_NOT_LAUNCH=1` so the WireGuard tray application is not launched.

Project: [WireGuard for Windows](https://git.zx2c4.com/wireguard-windows/)
Official download directory: https://download.wireguard.com/windows-client/
Runtime version currently pinned in the build: **1.1.1**.

The WireGuard for Windows repository is MIT-licensed. Its upstream copyright and license notice:

```text
Copyright (C) 2018-2026 WireGuard LLC. All Rights Reserved.

Permission is hereby granted, free of charge, to any person obtaining a
copy of this software and associated documentation files (the "Software"),
to deal in the Software without restriction, including without limitation
the rights to use, copy, modify, merge, publish, distribute, sublicense,
and/or sell copies of the Software, and to permit persons to whom the
Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
DEALINGS IN THE SOFTWARE.
```

WireGuard's upstream documentation describes the Windows MSI, the supported tunnel-service workflow and the `DO_NOT_LAUNCH` installer property. LifeLink does not modify the WireGuard dataplane binary or distribute a separate GUI integration.

## Windows networking components

The SSTP and L2TP/IPsec connectors use the Remote Access Service and Windows networking capabilities included with Windows. Windows remains responsible for its operating-system networking components and applicable Microsoft terms.

LifeLink's other application dependencies and notices are maintained separately from this VPN runtime notice.
