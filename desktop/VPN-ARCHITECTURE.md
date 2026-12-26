# LifeLink Adaptive VPN — connector architecture

LifeLink owns the product experience, endpoint discovery, protocol selection, connection orchestration, diagnostics and security policy. Each supported wire protocol is implemented by an independently registered connector. No third-party VPN application or complete client is installed, launched or required.

## Implemented foundation

- Canonical endpoint and connection-profile models.
- Protocol catalogue covering WireGuard, SoftEther, IKEv2, SSTP and L2TP/IPsec.
- Factory-based connector registry; only registered connectors are selectable.
- Provider metadata normalisation with endpoint, port and authentication validation.
- Multi-directory discovery abstraction that isolates source failures and filters unsupported protocols.
- Native Windows RAS connectors for SSTP and L2TP/IPsec.
- Full-tunnel configuration and route verification before the UI reports a connection as established.
- Background route monitoring; a lost or unverifiable route changes the connection state to an error.
- Public endpoint validation, DNS resolution checks and separation of credentials from server metadata.

## Compatibility rules

Configuration translation is not wire-protocol translation. A profile cannot be converted to another protocol by renaming fields. Each connector must implement the real protocol negotiation, authentication, cryptography, packet transport, routing and teardown.

The current Windows connector uses the networking stack included with Windows. It does not bundle another VPN client. The public VPN Gate directory provides SSTP and L2TP/IPsec-compatible relays, but its compact CSV does not provide the full protocol-specific port metadata for every relay. The current discovery adapter uses the advertised relay hostname and default ports; protocol fallback handles some unavailable endpoints, but custom SSTP ports still need an explicit directory adapter.

## Security status and remaining work

- **Not yet implemented:** a Windows Filtering Platform kill switch that blocks traffic outside the tunnel during connection, route loss and shutdown.
- **Not yet completed:** DNS leak tests, IPv6 leak enforcement, route rollback/failure-injection tests, packet-level integration tests and independent security review.
- Public volunteer relays are operated by third parties and may be unreliable or untrustworthy. Do not use the current prototype for sensitive traffic.

## Next implementation sequence

1. Implement the WFP kill switch and test that traffic cannot escape before, during or after a tunnel failure.
2. Add an official server-directory adapter that reads each relay's actual protocol support, advertised SSTP hostname and port, rather than assuming default port availability.
3. Add an independent WireGuard connector using a protocol library as a component, not a separate VPN application.
4. Add a SoftEther protocol connector without embedding or launching the full SoftEther client.
5. Add native IKEv2 support and broaden server providers.
6. Complete route/DNS/IPv6 leak tests, Windows CI and live relay validation before enabling each connector by default.

## Current status

The PR now contains working connector architecture and native Windows SSTP/L2TP connection code, not just a UI scaffold. It remains an early implementation: the kill switch and full leak-prevention test suite are still outstanding, and the free-server directory adapter needs richer protocol metadata.
