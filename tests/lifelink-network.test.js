'use strict';
const assert = require('node:assert/strict');
const {
  parseServerDirectory,
  rankServers,
  isVpnSessionActive,
  loadServers,
  hasMacTunnelblickBridge
} = require('../lifelink-network.js');

const csv = [
  '*vpn_servers',
  '#HostName,IP,Score,Ping,Speed,CountryLong,CountryShort,NumVpnSessions,Uptime,TotalUsers,TotalTraffic,LogType,Operator,Message,OpenVPN_ConfigData_Base64',
  'jp-relay,219.100.37.81,2897411,20,973331924,Japan,JP,178,5175759264,14032461,845494673838351,2weeks,Operator,"Japan, volunteer relay",YWJjZA==',
  'us-relay,198.51.100.10,100,90,100000000,United States,US,2,1000,100,2000,2weeks,Operator,US relay,YWJjZA==',
  'bad-row,999.1.1.1,100,10,1000,Nowhere,XX,1,100,1,1,2weeks,Operator,Invalid IP,YWJjZA==',
  'no-config,203.0.113.5,100,10,1000,Nowhere,XX,1,100,1,1,2weeks,Operator,Missing config,'
].join('\\n');

const servers = parseServerDirectory(csv);
assert.equal(servers.length, 2, 'only valid public relay rows with OpenVPN configurations are retained');
assert.equal(servers[0].country, 'Japan');
assert.equal(servers[0].free, true);
assert.equal(servers[0].source, 'VPN Gate public volunteer relay');
assert.equal(servers[0].speedMbps, 973.331924);
assert.equal(servers[0].openVpnConfigBase64, 'YWJjZA==');
assert.equal(rankServers(servers)[0].country, 'Japan', 'automatic ranking prioritises lower latency');
assert.equal(isVpnSessionActive('connected'), true);
assert.equal(isVpnSessionActive('connecting'), true);
assert.equal(isVpnSessionActive('disconnecting'), true);
assert.equal(isVpnSessionActive('disconnected'), false);
assert.equal(isVpnSessionActive('error'), false);
assert.equal(isVpnSessionActive('handoff'), false, 'Tunnelblick hand-off must not be represented as a confirmed active tunnel');
assert.equal(hasMacTunnelblickBridge({ __LIFELINK_NATIVE_MAC__: true, webkit: { messageHandlers: { lifelinkNative: { postMessage() {} } } } }), true);
assert.equal(hasMacTunnelblickBridge({ __LIFELINK_NATIVE_MAC__: true, webkit: { messageHandlers: {} } }), false);
assert.equal(hasMacTunnelblickBridge({ webkit: { messageHandlers: { lifelinkNative: { postMessage() {} } } } }), false);
assert.throws(() => parseServerDirectory('*vpn_servers\\n#Wrong,Header\\nx,y'), /unrecognised format/);
assert.equal(parseServerDirectory('*vpn_servers\\n#HostName,IP,Score,Ping,Speed,CountryLong,CountryShort,NumVpnSessions,Uptime,TotalUsers,TotalTraffic,LogType,Operator,Message,OpenVPN_ConfigData_Base64\\n').length, 0);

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
