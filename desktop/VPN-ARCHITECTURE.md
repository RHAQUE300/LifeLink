# LifeLink Adaptive VPN — connector architecture

LifeLink owns the product experience, connection orchestration, endpoint discovery, compatibility decisions, diagnostics, and security policy. Protocol support is provided by separately registered connector modules.

## Current foundation

- Canonical endpoint and connection-profile models.
- Explicit protocol catalogue: WireGuard, SoftEther, IKEv2/IPsec, SSTP, and L2TP/IPsec.
- Connector registry: only protocols with an installed connector can be selected as connectable.
- Provider-to-canonical-profile normalisation with endpoint, port, and authentication-type validation.
- Multi-directory discovery abstraction that isolates directory failures and filters out endpoints for which LifeLink has no connector.
- An official VPN Gate HTML parser that requires an explicit MS-SSTP advertisement and preserves the advertised SSTP hostname and non-standard TCP port. The compact VPN Gate CSV is not treated as proof of protocol availability.
- Secrets are separate from endpoint metadata and must never be logged or persisted in discovery caches.

## Critical compatibility rule

Configuration translation is not protocol translation. A profile for one wire protocol cannot be made compatible with a different server protocol by renaming fields or rewriting a file. Each connector must implement the actual handshake, cryptography, packet transport, authentication, lifecycle, and leak-safe teardown for its protocol.

## Implementation sequence

1. Implement and test a native Windows WireGuard connector, including adapter lifecycle, key handling, route/DNS policy, kill switch, and rollback.
2. Implement SoftEther compatibility as an independent connector after selecting and auditing a library/protocol implementation that does not require a separate VPN application.
3. Add native Windows IKEv2, SSTP, and L2TP/IPsec adapters where server-side authentication and certificate requirements are met.
4. Add directory providers with protocol metadata, operator/permission checks, freshness, health probes, and free/paid classification.
5. Connect the registry to the LifeLink island and workspace; expose only genuinely supported endpoints.
6. Add packet-level integration tests, failure injection, route-leak tests, Windows CI, and live relay tests before enabling a connector by default.

## Server reality

Public server directories do not imply universal compatibility. A free relay is usable only when its operator permits access and it exposes a protocol for which LifeLink has a complete connector and the required credentials or keys. The current public volunteer directory data is not automatically compatible with every connector.

## Status

This PR establishes the connector boundary and discovery contract only. It does not claim that a production tunnel connector or a verified free-server pool is complete. Do not expose a protocol as connectable until its connector and security tests are implemented.
