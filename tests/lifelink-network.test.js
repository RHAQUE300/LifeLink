'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const network = require('../lifelink-network.js');

const {
  isVpnSessionActive,
  hasNativeMacVpnBridge,
  loadVpnDiagnostics,
  saveVpnDiagnostic,
  loadVpnSessionHistory,
  saveVpnSessionHistory,
  loadActiveVpnSession,
  saveActiveVpnSession,
  loadLastProfileName,
  saveLastProfileName,
  formatBytes,
  formatDuration,
  normaliseManagementEvent,
  render,
  renderQuickIsland
} = network;

assert.equal(formatBytes(0), '0 B');
assert.equal(formatBytes(1024), '1.00 KB');
assert.equal(formatBytes(1024 * 1024), '1.00 MB');
assert.equal(formatDuration(0), '00:00:00');
assert.equal(formatDuration(3661000), '01:01:01');

assert.equal(isVpnSessionActive('connected'), true);
assert.equal(isVpnSessionActive('connecting'), true);
assert.equal(isVpnSessionActive('disconnecting'), true);
assert.equal(isVpnSessionActive('disconnected'), false);
assert.equal(isVpnSessionActive('error'), false);
assert.equal(hasNativeMacVpnBridge({ __LIFELINK_NATIVE_MAC__: true, webkit: { messageHandlers: { lifelinkNative: { postMessage() {} } } } }), false);

{
  const panel = { innerHTML: '' };
  render(panel, {
    mode: 'wireguard',
    status: 'WireGuard profile import is ready.',
    connectionStatus: 'disconnected',
    connectionMessage: 'Import a provider-issued WireGuard .conf profile to connect.',
    connectedSinceUtc: null,
    bytesReceived: 0,
    bytesSent: 0,
    activeProfileName: '',
    lastProfileName: 'Example Provider',
    managementEvents: [],
    managementState: 'Waiting for the official WireGuard tunnel service',
    sessionHistory: [],
    activeSession: null,
    diagnosticHistory: []
  });
  assert.match(panel.innerHTML, /Import WireGuard profile \(\.conf\)/);
  assert.match(panel.innerHTML, /Last profile: Example Provider/);
  assert.match(panel.innerHTML, /Live VPN activity/);
  assert.match(panel.innerHTML, /Connection history/);
  assert.match(panel.innerHTML, /Security and kill-switch coverage/);
  assert.match(panel.innerHTML, /Advanced WireGuard configuration/);
  assert.match(panel.innerHTML, /official WireGuard MSI/);
}

{
  const panel = { innerHTML: '' };
  renderQuickIsland(panel, {
    connectionStatus: 'connected',
    activeProfileName: 'Example Provider',
    connectedSinceUtc: Date.now() - 3661000,
    bytesReceived: 1048576,
    bytesSent: 2048,
    connectionMessage: 'Tunnel established.'
  });
  assert.match(panel.innerHTML, /WireGuard connected/);
  assert.match(panel.innerHTML, /Example Provider/);
  assert.match(panel.innerHTML, /Connected for 01:01:01/);
  assert.match(panel.innerHTML, /↓ 1\.00 MB · ↑ 2\.00 KB/);
}

assert.equal(normaliseManagementEvent({
  sequence: 3, kind: 'state', timestampUtc: '2026-12-25T00:00:00.000Z',
  message: 'CONNECTED', state: 'CONNECTED'
}).state, 'CONNECTED');
assert.equal(normaliseManagementEvent({ sequence: 0, kind: 'log' }), null);
assert.equal(normaliseManagementEvent({ sequence: 4, kind: 'unexpected' }), null);
const bytecount = normaliseManagementEvent({ sequence: 5, kind: 'bytecount', bytesReceived: 2048, bytesSent: 1024 });
assert.equal(bytecount.bytesReceived, 2048);
assert.equal(bytecount.bytesSent, 1024);

{
  const values = new Map();
  const target = { localStorage: {
    getItem(key) { return values.has(key) ? values.get(key) : null; },
    setItem(key, value) { values.set(key, value); },
    removeItem(key) { values.delete(key); }
  } };
  assert.deepEqual(loadVpnSessionHistory(target), []);
  const session = { startedAt: '2026-12-27T00:00:00.000Z', endedAt: '2026-12-27T00:10:00.000Z', profile: 'Example Provider', durationMs: 600000, result: 'disconnected' };
  assert.deepEqual(saveVpnSessionHistory(target, session), [session]);
  assert.deepEqual(loadVpnSessionHistory(target), [session]);
  const activeSession = { startedAt: '2026-12-27T01:00:00.000Z', profile: 'Example Provider' };
  saveActiveVpnSession(target, activeSession);
  assert.deepEqual(loadActiveVpnSession(target), activeSession);
  saveActiveVpnSession(target, null);
  assert.equal(loadActiveVpnSession(target), null);
  saveLastProfileName(target, 'Example Provider');
  assert.equal(loadLastProfileName(target), 'Example Provider');
  assert.equal(saveLastProfileName(target, '  '), 'WireGuard profile');
}

{
  let stored = null;
  const target = { localStorage: {
    getItem(key) { return key === 'lifelink.vpn.diagnostics.v1' ? stored : null; },
    setItem(key, value) { if (key === 'lifelink.vpn.diagnostics.v1') stored = value; }
  } };
  const failure = {
    timestamp: '2026-12-25T00:00:00.000Z',
    status: 'error',
    relay: 'Example Provider',
    message: 'The official WireGuard service did not complete a peer handshake.'
  };
  assert.deepEqual(loadVpnDiagnostics(target), []);
  assert.deepEqual(saveVpnDiagnostic(target, failure), [failure]);
  assert.deepEqual(loadVpnDiagnostics(target), [failure]);
}

{
  const nativeListeners = {};
  const dispatched = [];
  const fakeWindow = {
    addEventListener() {},
    dispatchEvent(event) { dispatched.push(event); },
    CustomEvent: class CustomEvent {
      constructor(type, options) { this.type = type; this.detail = options.detail; }
    },
    chrome: { webview: { addEventListener(type, listener) { nativeListeners[type] = listener; } } }
  };
  const source = fs.readFileSync(require.resolve('../lifelink-network.js'), 'utf8');
  vm.runInNewContext(source, { window: fakeWindow, globalThis: fakeWindow, module: { exports: {} } });
  assert.equal(typeof nativeListeners.message, 'function');
  nativeListeners.message({ data: {
    type: 'lifelink.vpnStatus', status: 'connected', message: 'Tunnel established.',
    connected: true, connectedSinceUtc: '2026-12-25T00:00:00.000Z', profileName: 'Example Provider'
  } });
  assert.equal(dispatched.length, 1);
  assert.equal(dispatched[0].detail.connectedSinceUtc, '2026-12-25T00:00:00.000Z');
  assert.equal(dispatched[0].detail.profileName, 'Example Provider');
  nativeListeners.message({ data: {
    type: 'lifelink.vpnTelemetry', sequence: 9, kind: 'state',
    timestampUtc: '2026-12-25T00:00:00.000Z', state: 'CONNECTED',
    message: 'Tunnel established.', bytesReceived: null, bytesSent: null
  } });
  assert.equal(dispatched.length, 2);
  assert.equal(dispatched[1].detail.sequence, 9);
  nativeListeners.message({ data: { type: 'lifelink.unrelated' } });
  assert.equal(dispatched.length, 2);
}

{
  const source = fs.readFileSync(require.resolve('../lifelink-network.js'), 'utf8');
  assert.doesNotMatch(source, /VPN Gate|vpngate|opengw\.net|loadServers|parseServerDirectory/i,
    'the WireGuard-only workspace must not fetch or retain the VPN Gate relay directory');
  assert.match(source, /lifelink\.vpn\.importWireGuard/,
    'the workspace must use the native WireGuard profile picker');
}

console.log('LifeLink official WireGuard workspace tests passed.');
