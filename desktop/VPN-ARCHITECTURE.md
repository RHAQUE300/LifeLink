# LifeLink Adaptive VPN — connector architecture

LifeLink owns the product experience, connection orchestration, endpoint discovery, compatibility decisions, diagnostics, and security policy. Protocol support is provided by separately registered connector modules.

## Current foundation

- Canonical endpoint and connection-profile models, with credentials separated from public endpoint metadata.
- Explicit protocol catalogue: WireGuard, SoftEther, IKEv2/IPsec, SSTP, and L2TP/IPsec.
- Connector registry: only protocols with a registered implementation can be selected as connectable.
- Provider-to-canonical-profile normalisation with endpoint, port, and authentication-type validation.
- Multi-directory discovery abstraction that isolates source failures and filters out protocols without an installed connector.
- Official VPN Gate HTML discovery for SSTP and L2TP/IPsec. A row is included only when the corresponding protocol is explicitly advertised; the parser preserves the SSTP TLS hostname/custom TCP port, the L2TP DDNS hostname, and the published relay IP.
- Windows native RAS connectors for SSTP and L2TP/IPsec. LifeLink configures and controls the inbox Windows networking stack; it does not install, launch, or wrap a separate VPN application.
- DNS-to-directory IP binding before connection to reduce stale-record and DNS-rebinding risk.
- Full IPv4 default-route verification before reporting a tunnel connected, periodic route monitoring, failed-session cleanup, temporary phonebook-entry removal, and bounded process execution.
- Persistent Windows Defender Firewall policy on wired/Wi-Fi interfaces: public IPv4 outside the selected relay is blocked, off-tunnel IPv6 and common DNS/name-resolution ports are blocked, and a recovery marker survives app exit. The policy is removed only after tunnel teardown is confirmed. Other adapters and complete DNS leak protection are not yet verified.

## Critical compatibility rule

Configuration translation is not protocol translation. A profile for one wire protocol cannot be made compatible with a different server protocol by renaming fields or rewriting a file. Each connector must implement the actual handshake, cryptography, packet transport, authentication, lifecycle, and leak-safe teardown for its protocol.

## Implementation sequence

1. Complete tunnel safety: IPv6 leak prevention, an OS-enforced kill switch, DNS leak testing, route-loss enforcement, and rollback after every failure path.
2. Add an independent native Windows WireGuard connector, including key handling, adapter lifecycle, and route/DNS policy.
3. Implement SoftEther compatibility only after selecting and auditing a protocol/library implementation that does not require a separate VPN application.
4. Add native Windows IKEv2 support where server-side certificate and authentication requirements can be met.
5. Add more directory providers with protocol metadata, operator/permission checks, freshness, health probes, and free/paid classification.
6. Add packet-level integration tests, failure injection, route-leak tests, Windows CI, and live relay tests before enabling additional connectors by default.

## Server reality

Public server directories do not imply universal compatibility. A free relay is usable only when its operator permits access and it exposes a protocol for which LifeLink has a complete connector and the required credentials or keys. VPN Gate volunteer relays are operated by third parties, not by LifeLink; their availability and trustworthiness vary.

## Status

The current Windows implementation has working connector code paths for SSTP and L2TP/IPsec, gated by the official directory's per-relay protocol advertisements. It is not yet a production-grade privacy product: IPv4 route verification is implemented, but an OS-enforced kill switch, IPv6 leak prevention, DNS-leak tests, and live Windows route-leak testing remain outstanding. Do not use it for sensitive traffic until those protections and security tests are complete.
