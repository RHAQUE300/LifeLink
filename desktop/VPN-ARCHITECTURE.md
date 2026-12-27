# LifeLink Adaptive VPN — connector architecture

LifeLink owns the product experience, relay discovery, protocol eligibility checks, connection orchestration, status display and diagnostics. SSTP and L2TP/IPsec use the Windows networking stack. WireGuard is installed normally through WireGuard LLC's signed official Windows installer; LifeLink then calls the official WireGuard command-line interface to create and remove a standard WireGuard tunnel service. LifeLink does not bundle WireGuard binaries, load WireGuard DLLs, implement the tunnel engine, or replace the official service.

## Current implementation

- Canonical endpoint and connection-profile models, with credentials separated from public endpoint metadata.
- Explicit protocol catalogue: WireGuard, SoftEther, IKEv2/IPsec, SSTP, and L2TP/IPsec. Only registered connector implementations can be selected.
- Provider-to-canonical-profile normalisation with endpoint, port, credential and authentication-type validation.
- Multi-directory discovery abstraction that isolates source failures and filters out protocols without a compatible connector.
- Official VPN Gate HTML discovery for SSTP and L2TP/IPsec. A row is included only when its own official entry explicitly advertises that protocol; SSTP TLS hostnames/custom ports and published relay IPs are preserved.
- Imported WireGuard connector on Windows using the normally installed official WireGuard for Windows application and its documented `/installtunnelservice` and `/uninstalltunnelservice` commands. LifeLink downloads the official installer from WireGuard's download host, checks its Authenticode publisher signature, and launches it with administrator approval when WireGuard is missing. WireGuard's own installer selects the architecture-matched package and performs its upstream installation. The LifeLink VPN panel displays status and provides the profile import and tunnel controls; the official WireGuard Windows application remains normally installed and independently available.
- LifeLink verifies the installed `wireguard.exe` publisher signature before invoking it. The official WireGuard installer and Windows service remain responsible for their own binaries, driver, service security and updates.
- WireGuard import accepts a validated single-peer full-tunnel profile and pins the outer endpoint to a validated public IPv4 answer. LifeLink stages the profile under the current user's local application data, then an elevated transaction copies it into a protected `%ProgramData%\\RHAQUE300\\LifeLink\\Vpn\\WireGuard` directory and asks the official `wireguard.exe` to install the `WireGuardTunnel$LifeLink` service from that profile. The tunnel service is owned and implemented by WireGuard for Windows, not by LifeLink.
- WireGuard service startup is coordinated with firewall activation in one elevated transaction. LifeLink queries the official `wg.exe` status command for peer handshake timestamps. Disconnect calls the official `/uninstalltunnelservice LifeLink` command, verifies the service, adapter and default routes are down, and only then removes the firewall lock and deletes the protected profile. The temporary LocalAppData staging copy is removed after setup.
- Native Windows RAS connectors for SSTP and L2TP/IPsec. L2TP uses the published IP; SSTP retains the advertised TLS hostname and custom TCP port.
- DNS-to-directory IP binding before connection to reduce stale-record and DNS-rebinding risk. Private, reserved and non-global endpoint addresses are rejected.
- Full IPv4 default-route verification before the UI reports connected, periodic route monitoring, bounded Windows process execution, failed-session cleanup and temporary phonebook-entry removal.
- The route monitor uses separate two-strike counters for tunnel-route loss and firewall-policy health, so intermittent failures in distinct checks cannot combine into a false alarm.
- A persistent Windows Defender Firewall kill-switch policy installed before RAS starts. It blocks public IPv4 destinations other than the selected relay, off-tunnel IPv6 and conventional DNS/name-resolution ports on wired and wireless interfaces. At the selected relay it blocks TCP/UDP ports outside the selected SSTP, L2TP/IPsec or WireGuard transport and blocks common raw-IP/control protocols; L2TP/IPsec retains ESP. The effective relay address, port and interface filters are verified, not just rule names. Administrator approval is required.
- SSTP and L2TP attempts against the same pinned relay share one RAS recovery identity; the firewall lock remains in place through protocol fallback. If every advertised protocol fails, the lock is retained and explicit Disconnect is required before selecting another relay, preventing an automatic server retry from opening an off-tunnel traffic window.
- The five-second route monitor separately verifies the effective firewall block rules and the tunnel's IPv4 route. Two consecutive failures of either check mark protection unsafe while retaining the firewall lock.
- Kill-switch state records the RAS profile name. If LifeLink exits unexpectedly, the lock stays installed; on the next launch, explicit Disconnect first tears down the saved RAS profile and only then removes the firewall rules. A failed teardown leaves the lock in place.
- The implementation does not change the machine-wide default firewall policy. It refuses to connect when Windows Defender Firewall is disabled for any network profile.

## Protection boundary and remaining validation

The kill switch is intentionally described in the product UI as *limited protection*. Current rules cover Windows interface types **Wired** and **Wireless**; other interface types are not yet covered or verified. Private/local IPv4 ranges remain available for local-network and DHCP behavior. At the selected relay, TCP/UDP is narrowed to the connector's required port(s), with ESP retained only for L2TP/IPsec; DNS rules exclude only that selected relay so an outer tunnel using a DNS-associated port can still connect, while DNS to other IPv4/IPv6 destinations remains blocked. Several common raw-IP/control protocols are explicitly blocked. This is not a claim that every possible IP protocol is blocked at the relay. Local-network resolver paths, DoH mechanisms and full IPv6 behaviour have not been independently packet-tested.

Windows CI tests the address-range generation, generated firewall policy, effective-policy verification logic, cleanup logic, RAS state handling and the desktop build/package paths. CI does not yet perform a live administrator-elevated firewall installation on a real user device, a live public-relay session, packet-capture leak tests or failover testing under real network changes. Do not use this early implementation for sensitive traffic until those tests are complete.

## Update and uninstall lifecycle

The desktop window's normal closing path checks the VPN state and runs `DisconnectAsync` before allowing LifeLink to close. If Windows cannot confirm that the RAS session or official WireGuard tunnel service, adapter and default routes are down, the close is cancelled and the firewall lock is retained. The in-app Velopack update is applied only after this close path succeeds.

LifeLink also registers Velopack before-uninstall and before-update hooks. These invoke the same verified disconnect path, including the existing elevated helper for machine-wide WireGuard service and firewall cleanup. The hooks run under Velopack's lifecycle constraints and are not deferred SYSTEM custom actions in the MSI. If elevation is cancelled, the hook times out, or the process is forcibly terminated, cleanup is not guaranteed. Users should disconnect manually before uninstalling. The fail-closed firewall policy may remain if cleanup cannot be verified; reinstall the same package and use **Disconnect** to recover.

This hook improves normal MSI/update lifecycle cleanup but does not yet establish production-grade external uninstall recovery. Validate it on real per-machine Windows installations before release.
## Critical compatibility rule

Configuration translation is not protocol translation. A profile for one wire protocol cannot be made compatible with a different server protocol by renaming fields or rewriting a file. Each connector must implement the actual handshake, cryptography, packet transport, authentication, lifecycle, route handling and leak-safe teardown for its protocol.

## Next engineering stages

1. Add packet-capture integration tests for IPv4, IPv6, DNS, route loss, interface changes, RAS cleanup and firewall-profile changes.
2. Complete live WireGuard route, DNS and IPv6 leak tests, crash/restart tests and failure-injection coverage.
3. Expand kill-switch coverage to additional adapter types without blocking the LifeLink tunnel itself.
4. Complete the relay IP-protocol policy and validate all exclusions with packet capture.
5. Implement SoftEther compatibility only after selecting and auditing a protocol implementation that does not require a separate VPN application.
6. Add native Windows IKEv2 support where server-side certificate and authentication requirements can be met.
7. Add more directory providers with protocol metadata, operator/permission checks, freshness, health probes and free/paid classification.

## Server reality

Public server directories do not imply universal compatibility. A free relay is usable only when its operator permits access and it exposes a protocol for which LifeLink has a complete connector and the required credentials or keys. VPN Gate volunteer relays are operated by third parties, not by LifeLink; their availability, privacy practices and trustworthiness vary.

## Status

LifeLink has Windows connector code paths for SSTP and L2TP/IPsec, and an integration with the official WireGuard for Windows installation for imported WireGuard profiles. WireGuard import requires a provider-issued configuration and credentials; it is not automatically discovered in the free public relay directory. SoftEther and IKEv2/IPsec remain catalogue entries only. The firewall kill switch is implemented for wired/wireless interfaces, but complete adapter coverage, live tunnel validation and full DNS/IPv6 leak testing remain outstanding. Do not use this early implementation for sensitive traffic.
