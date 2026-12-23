'use strict';
const assert = require('node:assert/strict');
const vpn = require('../lifelink-free-vpn.js');

assert.equal(vpn.isPublicIpv4('219.100.37.25'), true);
for (const ip of ['127.0.0.1', '10.0.0.1', '192.168.1.2', '169.254.1.1', '224.0.0.1', '0.0.0.0', '999.1.1.1', '::1']) {
  assert.equal(vpn.isPublicIpv4(ip), false, ip + ' must not be accepted as a public IPv4 endpoint');
}
const valid = vpn.normalizeServer({
  id: 'jp-1', ip: '219.100.37.25', hostname: 'public-vpn-71',
  country_code: 'JP', country_name: 'Japan', ping_ms: 12,
  speed_bps: 50000000, num_vpn_sessions: 4, score: 100,
  openvpn_config_base64: Buffer.from('client\ndev tun\nproto tcp\nremote 219.100.37.25 443\n').toString('base64')
});
assert.equal(valid.countryCode, 'JP');
assert.equal(valid.ip, '219.100.37.25');
assert.equal(vpn.normalizeServer({ ...valid, ip: '192.168.0.1' }), null);
assert.equal(vpn.normalizeServer({ ...valid, openvpn_config_base64: 'not base64!' }), null);
const ranked = vpn.rankServers([
  { id: 'slow', pingMs: 180, speedBps: 1000000, sessions: 20 },
  { id: 'fast', pingMs: 18, speedBps: 90000000, sessions: 2 }
]);
assert.equal(ranked[0].id, 'fast');
const config = Buffer.from('client\ndev tun\nproto tcp\nremote 219.100.37.25 443\n').toString('base64');
assert.match(vpn.decodeOpenVpnConfig({ ip: '219.100.37.25', configBase64: config }), /remote 219\.100\.37\.25 443/);
assert.throws(() => vpn.decodeOpenVpnConfig({
  ip: '219.100.37.25',
  configBase64: Buffer.from('client\nremote 8.8.8.8 443\n').toString('base64')
}), /does not match/);
console.log('LifeLink free VPN directory tests passed.');
