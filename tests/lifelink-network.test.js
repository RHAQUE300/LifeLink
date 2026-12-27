'use strict';
const assert = require('node:assert/strict');
const {
  parseServerDirectory,
  rankServers,
  isVpnSessionActive,
  loadServers,
  hasNativeMacVpnBridge,
  loadVpnDiagnostics,
  saveVpnDiagnostic,
  loadVpnSessionHistory,
  saveVpnSessionHistory,
  loadActiveVpnSession,
  saveActiveVpnSession,
  loadVpnPreferences,
  saveVpnPreferences,
  formatBytes,
  formatDuration,
  render,
  renderQuickIsland,
  normaliseManagementEvent
} = require('../lifelink-network.js');

const fs = require('node:fs');
const vm = require('node:vm');

assert.equal(formatBytes(0), '0 B');
assert.equal(formatBytes(1024), '1.00 KB');
assert.equal(formatBytes(1024 * 1024), '1.00 MB');
assert.equal(formatDuration(0), '00:00:00');
assert.equal(formatDuration(3661000), '01:01:01');
{
  const panel = { innerHTML: '' };
  render(panel, {
    mode: 'automatic', country: 'all', servers: [], selectedId: '',
    status: 'VPN directory ready', loading: false,
    connectionStatus: 'disconnected', connectionMessage: 'LifeLink VPN is ready.',
    connectedSinceUtc: null, bytesReceived: 0, bytesSent: 0,
    protocolPreference: 'auto', maxRetries: 3,
    managementEvents: [], managementState: 'Waiting for LifeLink native VPN',
    sessionHistory: [], activeSession: null, failedServerIds: [], retryCount: 0,
    diagnosticHistory: [], lastRelay: null
  });
  assert.match(panel.innerHTML, /VPN activity/, 'the workspace exposes a live VPN activity console');
  assert.match(panel.innerHTML, /Connection history/, 'the workspace exposes saved VPN session history');
  assert.match(panel.innerHTML, /Security and kill-switch coverage/, 'the workspace explains its actual protection scope');
  assert.match(panel.innerHTML, /Protocol preference/, 'the workspace exposes supported protocol selection');
  assert.match(panel.innerHTML, /Automatic failover attempts/, 'the workspace exposes automatic failover settings');
  assert.match(panel.innerHTML, /Automatic \(SSTP \/ L2TP-IPsec\)/, 'the protocol selector exposes only implemented native protocols');
}

{
  const panel = { innerHTML: '' };
  renderQuickIsland(panel, {
    connectionStatus: 'connected', selectedId: 'jp',
    servers: [{ id: 'jp', country: 'Japan', ip: '198.51.100.10' }],
    connectedSinceUtc: Date.now() - 3661000,
    bytesReceived: 1048576, bytesSent: 2048,
    connectionMessage: 'Tunnel established.'
  });
  assert.match(panel.innerHTML, /Connected for 01:01:01/, 'the VPN island shows the live connected duration');
  assert.match(panel.innerHTML, /↓ 1\.00 MB · ↑ 2\.00 KB/, 'the VPN island shows native tunnel traffic counters');
}
assert.equal(normaliseManagementEvent({
  sequence: 3, kind: 'state', timestampUtc: '2026-12-25T00:00:00.000Z',
  message: 'CONNECTED · SUCCESS', state: 'CONNECTED'
}).state, 'CONNECTED', 'the UI accepts real LifeLink native VPN state notifications');
assert.equal(normaliseManagementEvent({ sequence: 0, kind: 'log' }), null,
  'the UI rejects event entries without a positive sequence number');
assert.equal(normaliseManagementEvent({ sequence: 4, kind: 'unexpected' }), null,
  'the UI rejects unrecognised management event kinds');
const bytecount = normaliseManagementEvent({ sequence: 5, kind: 'bytecount', bytesReceived: 2048, bytesSent: 1024 });
assert.equal(bytecount.bytesReceived, 2048, 'native adapter receive counters are normalised');
assert.equal(bytecount.bytesSent, 1024, 'native adapter transmit counters are normalised');

{
  let sessions = null;
  let active = null;
  let preferences = null;
  const storage = {
    getItem(key) {
      if (key === 'lifelink.vpn.sessions.v1') return sessions;
      if (key === 'lifelink.vpn.activeSession.v1') return active;
      if (key === 'lifelink.vpn.preferences.v1') return preferences;
      return null;
    },
    setItem(key, value) {
      if (key === 'lifelink.vpn.sessions.v1') sessions = value;
      if (key === 'lifelink.vpn.activeSession.v1') active = value;
      if (key === 'lifelink.vpn.preferences.v1') preferences = value;
    },
    removeItem(key) {
      if (key === 'lifelink.vpn.activeSession.v1') active = null;
    }
  };
  const target = { localStorage: storage };
  assert.deepEqual(loadVpnSessionHistory(target), [], 'session history starts empty');
  const session = { startedAt: '2026-12-27T00:00:00.000Z', endedAt: '2026-12-27T00:10:00.000Z', relay: 'Japan · 198.51.100.10', durationMs: 600000, result: 'disconnected' };
  assert.deepEqual(saveVpnSessionHistory(target, session), [session], 'completed sessions are persisted');
  assert.deepEqual(loadVpnSessionHistory(target), [session], 'session history survives a new page mount');
  const activeSession = { startedAt: '2026-12-27T01:00:00.000Z', relay: 'United States · 203.0.113.10' };
  saveActiveVpnSession(target, activeSession);
  assert.deepEqual(loadActiveVpnSession(target), activeSession, 'active session metadata survives a page refresh');
  saveActiveVpnSession(target, null);
  assert.equal(loadActiveVpnSession(target), null, 'active session metadata is cleared after disconnect');
  assert.deepEqual(loadVpnPreferences(target), { protocolPreference: 'auto', maxRetries: 3 }, 'VPN preferences default safely');
  saveVpnPreferences(target, { protocolPreference: 'sstp', maxRetries: 5 });
  assert.deepEqual(loadVpnPreferences(target), { protocolPreference: 'sstp', maxRetries: 5 }, 'advanced VPN preferences persist');
}

{
  let stored = null;
  const storage = {
    getItem(key) { return key === 'lifelink.vpn.diagnostics.v1' ? stored : null; },
    setItem(key, value) { if (key === 'lifelink.vpn.diagnostics.v1') stored = value; }
  };
  const target = { localStorage: storage };
  const failure = {
    timestamp: '2026-12-25T00:00:00.000Z',
    status: 'error',
    relay: 'Japan · 219.100.37.81',
    message: 'TLS key negotiation failed before the relay responded.'
  };
  assert.deepEqual(loadVpnDiagnostics(target), [], 'diagnostic history starts empty');
  assert.deepEqual(saveVpnDiagnostic(target, failure), [failure], 'connection failures are persisted');
  assert.deepEqual(loadVpnDiagnostics(target), [failure], 'saved connection failures survive a new page mount');
}

{
  const nativeListeners = {};
  const dispatched = [];
  const fakeWindow = {
    __LIFELINK_NATIVE_MAC__: false,
    addEventListener() {},
    dispatchEvent(event) { dispatched.push(event); },
    CustomEvent: class CustomEvent {
      constructor(type, options) { this.type = type; this.detail = options.detail; }
    },
    chrome: { webview: { addEventListener(type, listener) { nativeListeners[type] = listener; } } }
  };
  const source = fs.readFileSync(require.resolve('../lifelink-network.js'), 'utf8');
  vm.runInNewContext(source, { window: fakeWindow, globalThis: fakeWindow, module: { exports: {} } });
  assert.equal(typeof nativeListeners.message, 'function', 'Windows WebView2 native message listener is registered');
  nativeListeners.message({ data: { type: 'lifelink.vpnStatus', status: 'connected', message: 'Tunnel established.', connected: true } });
  assert.equal(dispatched.length, 1, 'native VPN status is forwarded to the shared event channel');
  assert.equal(dispatched[0].type, 'lifelink.vpnStatus');
  assert.equal(dispatched[0].detail.status, 'connected');
  assert.equal(dispatched[0].detail.message, 'Tunnel established.');
  assert.equal(dispatched[0].detail.connected, true);
  nativeListeners.message({ data: JSON.stringify({ type: 'lifelink.vpnStatus', status: 'error', message: 'Relay failed.' }) });
  assert.equal(dispatched.length, 2, 'JSON-string native status messages are also supported');
  assert.equal(dispatched[1].detail.status, 'error');
  nativeListeners.message({ data: {
    type: 'lifelink.vpnTelemetry', sequence: 9, kind: 'state',
    timestampUtc: '2026-12-25T00:00:00.000Z', state: 'CONNECTED',
    message: 'Tunnel established.', bytesReceived: null, bytesSent: null
  } });
  assert.equal(dispatched.length, 3, 'native LifeLink native VPN telemetry reaches the live interface event channel');
  assert.equal(dispatched[2].type, 'lifelink.vpnTelemetry');
  assert.equal(dispatched[2].detail.sequence, 9);
  assert.equal(dispatched[2].detail.state, 'CONNECTED');
  nativeListeners.message({ data: { type: 'lifelink.unrelated' } });
  assert.equal(dispatched.length, 3, 'unrelated native messages are ignored');
}

const csv = [
  '*vpn_servers',
  '#HostName,IP,Score,Ping,Speed,CountryLong,CountryShort,NumVpnSessions,Uptime,TotalUsers,TotalTraffic,LogType,Operator,Message',
  'jp-relay,219.100.37.81,2897411,20,973331924,Japan,JP,178,5175759264,14032461,845494673838351,2weeks,Operator,"Japan, volunteer relay"',
  'us-relay,8.8.4.4,100,90,100000000,United States,US,2,1000,100,2000,2weeks,Operator,US relay',
  'bad-row,999.1.1.1,100,10,1000,Nowhere,XX,1,100,1,1,2weeks,Operator,Invalid IP',
  'no-config,203.0.113.5,100,10,1000,Nowhere,XX,1,100,1,1,2weeks,Operator,Missing config,\nprivate-relay,192.168.1.2,100,10,1000,Private,XX,1,100,1,1,2weeks,Operator,Private relay,YWJjZA==\nloopback-relay,127.0.0.1,100,10,1000,Local,XX,1,100,1,1,2weeks,Operator,Loopback relay,YWJjZA==\ncarrier-relay,100.64.0.1,100,10,1000,Carrier,XX,1,100,1,1,2weeks,Operator,Carrier NAT relay,YWJjZA=='
].join('\n');

const servers = parseServerDirectory(csv);
assert.equal(servers.length, 2, 'only valid public SSTP relay rows are retained');
assert.equal(servers.some(server => ['192.168.1.2', '127.0.0.1', '100.64.0.1'].includes(server.ip)), false,
  'private, loopback and carrier-grade NAT addresses must never be offered as public VPN relays');
assert.equal(servers[0].country, 'Japan');
assert.equal(servers[0].free, true);
assert.equal(servers[0].source, 'VPN Gate public volunteer relay');
assert.equal(servers[0].speedMbps, 973.331924);
assert.equal(servers[0].host, 'jp-relay.opengw.net');
assert.equal(servers[0].protocol, 'auto', 'the desktop engine must choose only protocols verified by the official per-relay directory');
assert.equal(rankServers(servers)[0].country, 'Japan', 'automatic ranking prioritises lower latency');
assert.equal(isVpnSessionActive('connected'), true);
assert.equal(isVpnSessionActive('connecting'), true);
assert.equal(isVpnSessionActive('disconnecting'), true);
assert.equal(isVpnSessionActive('installing-runtime'), false, 'no external VPN runtime repair state exists');
assert.equal(isVpnSessionActive('disconnected'), false);
assert.equal(isVpnSessionActive('error'), false);
assert.equal(isVpnSessionActive('handoff'), false, 'an unconfirmed native hand-off must not be represented as an active tunnel');
assert.equal(hasNativeMacVpnBridge({ __LIFELINK_NATIVE_MAC__: true, webkit: { messageHandlers: { lifelinkNative: { postMessage() {} } } } }), false);
assert.equal(hasNativeMacVpnBridge({ __LIFELINK_NATIVE_MAC__: true, webkit: { messageHandlers: {} } }), false);
assert.equal(hasNativeMacVpnBridge({ webkit: { messageHandlers: { lifelinkNative: { postMessage() {} } } } }), false);
assert.throws(() => parseServerDirectory('*vpn_servers\n#Wrong,Header\nx,y'), /unrecognised format/);
assert.equal(parseServerDirectory('*vpn_servers\n#HostName,IP,Score,Ping,Speed,CountryLong,CountryShort,NumVpnSessions,Uptime,TotalUsers,TotalTraffic,LogType,Operator,Message,LifeLink native VPN_ConfigData_Base64\n').length, 0);
(async () => {
  let requests = 0;
  const fallbackServers = await loadServers(async () => {
    requests += 1;
    if (requests === 1) return { ok: false, status: 503, text: async () => '' };
    return { ok: true, text: async () => csv };
  });
  assert.equal(requests, 2, 'the second directory mirror is attempted when the first is unavailable');
  assert.equal(fallbackServers.length, 2, 'the fallback mirror supplies a usable relay list');
  console.log('LifeLink free VPN directory tests passed.');
})().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
