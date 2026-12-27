# LifeLink Adaptive VPN — connector architecture

LifeLink owns the product experience, relay discovery, protocol eligibility checks, connection lifecycle, diagnostics and compatibility decisions. Protocol support is provided by separately registered connector modules. The Windows implementation uses the networking stack already included with Windows; it does not install or launch a separate VPN application.

## Current implementation

- Canonical endpoint and connection-profile models, with credentials separated from public endpoint metadata.
- Explicit protocol catalogue: WireGuard, SoftEther, IKEv2/IPsec, SSTP, and L2TP/IPsec. Only registered connector implementations can be selected.
- Provider-to-canonical-profile normalisation with endpoint, port, credential and authentication-type validation.
- Multi-directory discovery abstraction that isolates source failures and filters out protocols without a compatible connector.
- Official VPN Gate HTML discovery for SSTP and L2TP/IPsec. A row is included only when its own official entry explicitly advertises that protocol; SSTP TLS hostnames/custom ports and published relay IPs are preserved.
- Native Windows RAS connectors for VPN Gate SSTP and L2TP/IPsec. L2TP uses the published IP; SSTP retains the advertised TLS hostname and custom TCP port.
- Imported OpenVPN `.ovpn` profiles through LifeLink's authenticated OpenVPN management engine. Only self-contained client profiles with one remote endpoint are accepted; endpoint DNS is resolved once, the remote is pinned to its public IPv4 address, and scripts, external credential files, plugins, and unsafe management directives are rejected.
- Imported WireGuard `.conf` profiles through LifeLink's service-level WireGuard tunnel engine. The parser accepts one peer, one IPv4 full-tunnel route, optional IPv6 full-tunnel route, and a limited allowlist of configuration keys; hooks, multiple peers, split routes and outer IPv6 endpoints are rejected.
- OpenVPN and WireGuard runtime installers are acquired from their official vendor sources, cryptographically verified, bundled into Windows MSI/full-update payloads, and installed or repaired on demand only when the matching provider protocol is used. No separate tray/GUI application is launched.
- DNS-to-directory IP binding before connection to reduce stale-record and DNS-rebinding risk. Private, reserved and non-global endpoint addresses are rejected.
- Full IPv4 default-route verification before the UI reports connected, periodic route monitoring, bounded Windows process execution, failed-session cleanup and temporary phonebook-entry removal.
- The route monitor uses separate two-strike counters for tunnel-route loss and firewall-policy health, so intermittent failures in distinct checks cannot combine into a false alarm.
- A persistent Windows Defender Firewall kill-switch policy installed before RAS starts. It blocks public IPv4 destinations other than the selected relay, blocks IPv6 and conventional DNS/name-resolution ports on wired and wireless interface types, checks that the block rules appear in the effective firewall policy, and requires administrator approval.
- SSTP and L2TP attempts against the same pinned relay share one RAS recovery identity; the firewall lock remains in place through protocol fallback. If every advertised protocol fails, the lock is retained and explicit Disconnect is required before selecting another relay, preventing an automatic server retry from opening an off-tunnel traffic window.
- The five-second route monitor separately verifies the effective firewall block rules and the tunnel's IPv4 route. Two consecutive failures of either check mark protection unsafe while retaining the firewall lock.
- Kill-switch state records the relay IP, engine identity and connection/session identity. If LifeLink exits unexpectedly, the lock stays installed; on the next launch, explicit Disconnect recovers the recorded RAS, OpenVPN or WireGuard tunnel and only then removes the firewall rules. A failed or uncertain teardown leaves the lock in place.
- Imported profile credentials and private keys are not saved to the LifeLink account or browser local storage. OpenVPN management credentials and configuration files use a user-restricted Windows ACL; WireGuard private-key configuration is stored with a user-restricted ACL and removed after confirmed teardown.
- The implementation does not change the machine-wide default firewall policy. It refuses to connect when Windows Defender Firewall is disabled for any network profile.

## Protection boundary and remaining validation

The kill switch is intentionally described in the product UI as *limited protection*. Current rules cover Windows interface types **Wired** and **Wireless**. Other interface types are not yet covered or verified. Private/local IPv4 ranges remain available for local-network and DHCP behavior; common DNS, DNS-over-TLS, mDNS, LLMNR and NetBIOS name-resolution ports are blocked on wired/wireless interfaces. This is not a claim of complete DNS privacy: local-network resolver paths and all DNS-over-HTTPS behavior have not been fully tested.

Windows CI tests the address-range generation, generated firewall policy, effective-policy verification logic, cleanup logic, RAS state handling and the desktop build/package paths. CI does not yet perform a live administrator-elevated firewall installation on a real user device, a live public-relay session, packet-capture leak tests or failover testing under real network changes. Do not use this early implementation for sensitive traffic until those tests are complete.

## Critical compatibility rule

Configuration translation is not protocol translation. A profile for one wire protocol cannot be made compatible with a different server protocol by renaming fields or rewriting a file. Each connector must implement the actual handshake, cryptography, packet transport, authentication, lifecycle, route handling and leak-safe teardown for its protocol.

## Next engineering stages

1. Run live Windows testing against real provider profiles and VPN Gate relays, including installer elevation, route changes, disconnect, crash/restart recovery and packet capture for IPv4, IPv6 and DNS.
2. Expand kill-switch coverage to additional adapter types without blocking the LifeLink tunnel itself; verify DoH and all supported DNS resolver paths.
3. Add a native SoftEther connector only after selecting and auditing an implementation that can safely coexist with LifeLink's firewall and recovery lifecycle.
4. Add native Windows IKEv2/IPsec support where certificate and authentication requirements can be met.
5. Add additional provider directories with protocol metadata, operator/permission checks, freshness, health probes and free/paid classification.
6. Consider safe IPv6 outer-endpoint support and carefully bounded multi-endpoint OpenVPN/WireGuard profiles after their firewall exceptions and route ownership can be verified.

## Server reality

Public server directories do not imply universal compatibility. A free relay is usable only when its operator permits access and it exposes a protocol for which LifeLink has a complete connector and the required credentials or keys. VPN Gate volunteer relays are operated by third parties, not by LifeLink; their availability, privacy practices and trustworthiness vary.

## Status

LifeLink currently has Windows connection code paths for VPN Gate SSTP and L2TP/IPsec, plus imported OpenVPN and WireGuard profiles. Only VPN Gate SSTP/L2TP are available through automatic public-relay discovery; OpenVPN and WireGuard require a provider-supplied profile. SoftEther and IKEv2/IPsec remain catalogue entries only. The firewall kill switch is scoped to wired/wireless interfaces and has not been independently tested for full DNS, IPv6, or all-adapter leak prevention. Real Windows live-tunnel, recovery, and packet-capture testing remains outstanding. This is an early implementation, not an audited privacy service; do not use it for sensitive traffic.
