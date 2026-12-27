# LifeLink Adaptive VPN — connector architecture

LifeLink owns the product experience, provider import, relay discovery, protocol eligibility checks, connection lifecycle, diagnostics and compatibility decisions. Protocol data planes are implemented by protocol-native Windows tunnel services/connectors; LifeLink owns their configuration, service lifecycle and user experience. It does not launch third-party VPN tray applications.

## Current Windows implementation

- Canonical endpoint and connection-profile models, with credentials separated from public endpoint metadata.
- Explicit protocol catalogue: WireGuard, SoftEther, IKEv2/IPsec, SSTP and L2TP/IPsec. Only protocols with an actual connector are connectable.
- Native Windows RAS connectors for **SSTP and L2TP/IPsec**, using the Windows inbox networking stack.
- Official VPN Gate HTML discovery for SSTP and L2TP/IPsec. A row is included only when its own official entry advertises that protocol; SSTP TLS hostnames/custom ports and published relay IPs are preserved.
- Provider-import connector for **WireGuard** using the official, Authenticode-verified WireGuard for Windows tunnel service (pinned to version 1.1.1 in current Windows package workflows). LifeLink never launches the vendor tray manager.
- WireGuard provider profile validation through the canonical parser already in the application. Current policy is deliberately constrained to exactly one peer with full-tunnel IPv4 `AllowedIPs = 0.0.0.0/0` (and optional IPv6 `::/0`), up to 32 KiB, with no executable hooks or unsupported settings. This profile shape also triggers the documented built-in WireGuard for Windows `/0` firewall kill switch.
- Validate all endpoint DNS answers as public, pin the WireGuard outer UDP endpoint to the validated IPv4 address, and reject IPv6-only outer endpoints until equivalent relay exceptions can be safely enforced.
- WireGuard private-key configuration is written to the user's local LifeLink data tree with Windows ACLs restricted to that user, Local System (tunnel service) and Administrators.
- Full IPv4 default-route verification for RAS; WireGuard waits for a fresh peer handshake, verifies the effective IPv4 default route and LifeLink's persistent outer-interface firewall lock before reporting connected. WireGuard for Windows additionally applies its own documented `/0` tunnel kill-switch behavior, including restricting off-tunnel traffic and DNS according to the profile.
- Bounded Windows service/process execution, explicit cleanup on failed attempts, and recovery-aware disconnect. An existing tunnel or profile is not overwritten or torn down by another connection attempt.
- A shared persistent Windows Defender Firewall kill-switch policy is installed before a tunnel starts. It blocks public IPv4 destinations except the selected relay, off-tunnel IPv6, and conventional DNS/name-resolution ports on wired/wireless interface types. It verifies the block rules in the effective firewall policy and remains installed after an unexpected LifeLink exit.
- Provider ownership is recorded in the firewall marker. Startup and explicit Disconnect use that identity to clean up the correct RAS or WireGuard service before removing firewall rules.

## Protocol and provider reality

The free VPN Gate directory supplies volunteer-operated relays and currently provides eligible SSTP/L2TP/IPsec rows. It is not a WireGuard relay directory. WireGuard therefore uses provider-supplied `.conf` profiles in a separate import surface; it does not claim that VPN Gate's free relay candidates support WireGuard.

**SoftEther and IKEv2/IPsec remain catalogue entries, not implemented connectors.** A profile for one wire protocol cannot be made compatible with another by renaming fields or rewriting a config. Each future connector must implement the actual handshake, cryptography, packet transport, authentication, lifecycle, routing, and leak-safe teardown.

## Protection boundary and remaining validation

The current firewall policy covers Windows interface types **Wired** and **Wireless**. Other interface types are not yet covered or verified. Private/local IPv4 ranges remain available for local-network and DHCP behavior; common DNS, DNS-over-TLS, mDNS, LLMNR and NetBIOS name-resolution ports are blocked on wired/wireless interfaces. This is not a claim of complete DNS privacy: local-network resolver paths and DNS-over-HTTPS behavior have not been fully tested.

CI tests profile parsing and rejection cases, generated firewall policies, service/lock ordering, recovery ownership, PowerShell syntax and architecture-specific packaging. CI does **not** run a live administrator-elevated firewall installation on a real device, connect to a live VPN Gate or WireGuard provider, perform packet-capture leak tests, validate performance, or test route loss under real network changes. An operator-supplied WireGuard profile and a Windows device with the signed tunnel runtime are still required for live connectivity validation.

Public volunteer relays and commercial provider endpoints are operated by third parties, not LifeLink. Availability, privacy practices and trustworthiness vary. Do not use this early implementation for sensitive traffic until live IPv4/IPv6/DNS leak testing, adapter coverage, route-loss/failure-injection tests and an independent security review are complete.

## Next engineering stages

1. Expand kill-switch coverage to additional adapter types without blocking LifeLink's own tunnel interface.
2. Add packet-capture integration tests for IPv4, IPv6, DNS, route loss, interface changes, service cleanup and firewall-profile changes.
3. Implement SoftEther compatibility only after selecting and auditing a protocol implementation that does not require launching a separate VPN client.
4. Add native Windows IKEv2/IPsec support where server-side certificate and authentication requirements can be met.
5. Add provider directories with protocol metadata, operator/permission checks, freshness, health probes and free/paid classification.

## Status

LifeLink now has native Windows RAS connectors for SSTP/L2TP/IPsec and a provider-import WireGuard connector. The WireGuard path installs its signed tunnel runtime on demand from the full Windows package, pins the outer endpoint, protects the private-key file, uses LifeLink's shared firewall lock and reports connected only after handshake/route/policy checks. SoftEther and IKEv2/IPsec remain unimplemented. The firewall still has a Wired/Wireless coverage boundary, and live provider/leak testing remains outstanding. Do not use this early implementation for sensitive traffic.
