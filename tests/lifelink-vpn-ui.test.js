'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const network = require('../lifelink-network.js');

{
  const panel = { innerHTML: '' };
  network.renderQuickIsland(panel, {
    connectionStatus: 'disconnected',
    connectionMessage: 'Ready to connect.',
    status: 'Found 12 free SSTP-compatible relays.',
    servers: [],
    selectedId: '',
    loading: false,
    bytesReceived: 0,
    bytesSent: 0
  });
  assert.match(panel.innerHTML, /class="ll-vpn-quick"/,
    'quick VPN controls must render inside the existing floating island');
  assert.match(panel.innerHTML, /data-vpn-quick-action="power"/,
    'quick VPN island must expose a real power action');
  assert.match(panel.innerHTML, /Connect automatically/,
    'disconnected quick control must offer automatic connection');
  assert.match(panel.innerHTML, /Ready to connect\./,
    'quick island must surface the live connection message');
}

{
  const panel = { innerHTML: '' };
  network.renderQuickIsland(panel, {
    connectionStatus: 'connected',
    connectionMessage: 'Tunnel established.',
    servers: [{ id: '203.0.113.9', ip: '203.0.113.9', country: 'Test location' }],
    selectedId: '203.0.113.9',
    loading: false,
    bytesReceived: 1024 * 1024,
    bytesSent: 1024
  });
  assert.match(panel.innerHTML, /is-connected/,
    'connected state must visibly change the power control');
  assert.match(panel.innerHTML, /Connected/,
    'connected state must be identified accurately');
  assert.match(panel.innerHTML, /Limited protection: public IPv4, off-tunnel IPv6 and common DNS ports are blocked on wired\/Wi-Fi only; other adapters and full DNS leak protection are not verified/,
    'connected quick controls must accurately disclose the scoped firewall protection and remaining coverage gaps');
  assert.match(panel.innerHTML, /Test location/,
    'quick island must identify the selected relay');
  assert.match(panel.innerHTML, /1\.00 MB/,
    'quick island must show live received traffic');
}

{
  const values = new Map();
  const storage = {
    localStorage: {
      getItem(key) { return values.has(key) ? values.get(key) : null; },
      setItem(key, value) { values.set(key, value); }
    }
  };
  network.saveLastRelay(storage, {
    id: '198.51.100.24',
    label: 'Japan · 198.51.100.24',
    kind: 'relay'
  });
  assert.equal(network.loadLastRelay(storage).label, 'Japan · 198.51.100.24',
    'the last selected relay label must survive a page refresh without storing credentials');
  const panel = { innerHTML: '' };
  network.renderQuickIsland(panel, {
    connectionStatus: 'error',
    connectionMessage: 'TLS handshake failed.',
    servers: [],
    selectedId: '',
    lastRelay: network.loadLastRelay(storage),
    loading: false,
    bytesReceived: 0,
    bytesSent: 0
  });
  assert.match(panel.innerHTML, /Japan · 198\.51\.100\.24/,
    'the quick island must show the last known relay when the live directory selection is unavailable');
  assert.doesNotMatch(panel.innerHTML, /Unknown relay/,
    'the quick island must not fall back to an unhelpful unknown-relay label');
}

{
  const html = fs.readFileSync(path.join(__dirname, '..', 'index.html'), 'utf8');
  assert.match(html, /id="network-header-launcher" onclick="openIsland\('vpn'\)"/,
    'the header VPN control must open the floating VPN island, not the Apps drawer');
  assert.match(html, /else if\(mode=='vpn'\)[\s\S]*?mountQuickIsland/,
    'the VPN island must use the shared LifeLink floating-island surface');
  assert.match(html, /vpn:\(\)=>[\s\S]*?id="lifelink-vpn-full"/,
    'manual VPN selection must have a dedicated full-page route');
  assert.match(html, /rt==='vpn'&&window\.LifeLinkNetwork\)window\.LifeLinkNetwork\.mount/,
    'the dedicated VPN route must mount the complete manual interface');
  const networkSource = fs.readFileSync(path.join(__dirname, '..', 'lifelink-network.js'), 'utf8');
  assert.doesNotMatch(networkSource, /repairRuntime|repair-runtime|external VPN client/,
    'the VPN workspace must not install or launch an external VPN application');
  assert.match(networkSource, /could not confirm teardown|automatic protocol fallback was stopped/i,
    'automatic failover must stop when the native engine cannot verify teardown of the previous tunnel');
  assert.match(networkSource, /firewall\|kill-switch\|off-tunnel traffic protection/i,
    'automatic failover must be suppressed when Windows firewall kill-switch protection is uncertain');
  assert.match(networkSource, /protocol: 'auto'/,
    'automatic mode must let the native engine select only protocols advertised by the official relay directory');
  assert.match(networkSource, /LifeLink will verify each relay’s advertised protocol before connecting/,
    'the UI must describe CSV entries as candidates rather than claiming every entry supports a specific protocol');
  const integrationsScriptIndex = html.indexOf('<script src="./lifelink-integrations.js"></script>');
  const vpnBootstrapIndex = html.indexOf('<script>if(location.hash');
  const vpnBootstrap = html.slice(vpnBootstrapIndex, vpnBootstrapIndex + 120);
  assert.ok(integrationsScriptIndex >= 0 && vpnBootstrapIndex > integrationsScriptIndex &&
    vpnBootstrap.includes('#/vpn') && vpnBootstrap.includes('render()</script>'),
    'a direct refresh on the dedicated VPN route must mount after all app modules load');
  assert.match(html, /if\(U\.appTab==='network'\)[\s\S]*?location\.hash='#\/vpn'/,
    'legacy Apps-network navigation must redirect to the standalone VPN page');
  assert.match(html, /if\(U\.appTab==='network'\)[\s\S]*?U\.appTab='mine'/,
    'the legacy Apps tab must reset so the Apps page remains accessible after VPN navigation');
}


{
  const validWireGuard = [
    '[Interface]',
    'PrivateKey = xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx',
    'Address = 10.66.0.2/32',
    '',
    '[Peer]',
    'PublicKey = yyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyyy',
    'Endpoint = wg.example.net:51820',
    'AllowedIPs = 0.0.0.0/0, ::/0'
  ].join('\n');
  assert.equal(network.isWireGuardProfileText(validWireGuard), true,
    'the provider importer must recognise a WireGuard Interface/Peer configuration');
  assert.equal(network.isWireGuardProfileText('client\nremote vpn.example.net 1194'), false,
    'the provider importer must reject unrelated or OpenVPN content');
  assert.equal(network.isWireGuardProfileText(validWireGuard + 'x'.repeat(32769)), false,
    'the provider importer must reject files larger than the 32 KiB profile limit');
  assert.equal(network.isWireGuardProfileText('[Interface]\nPrivateKey = abc\u0000[Peer]'), false,
    'the provider importer must reject NUL-containing profile content');

  const source = fs.readFileSync(path.join(__dirname, '..', 'lifelink-network.js'), 'utf8');
  assert.ok(source.includes('accept=".conf,text/plain"'),
    'the native WireGuard provider input must accept .conf files only');
  assert.match(source, /data-vpn-profile-file/,
    'the VPN page must expose a real file input for provider profiles');
  assert.ok(source.includes("type: 'lifelink.vpn.connectProfile'"),
    'the imported configuration must use the dedicated native provider-profile bridge');
  assert.match(source, /profileType: 'wireguard'/,
    'the profile hand-off must explicitly identify the WireGuard protocol');
  assert.match(source, /Connect a WireGuard provider/,
    'the user must have a distinct WireGuard provider import section');
  assert.match(source, /activeProfileType !== 'wireguard'/,
    'free-relay automatic failover must never take over a provider WireGuard session');
  const desktop = fs.readFileSync(path.join(__dirname, '..', 'desktop', 'LifeLink.Desktop', 'MainWindow.xaml.cs'), 'utf8');
  assert.ok(desktop.includes('case "lifelink.vpn.connectProfile"'),
    'LifeLink Desktop must route the provider-profile bridge message');
  assert.ok(!desktop.includes('WireGuardDependencyInstaller.EnsureInstalled'),
    'the desktop bridge must not install the runtime before backend profile validation');
  const wireGuardEngine = fs.readFileSync(path.join(__dirname, '..', 'desktop', 'LifeLink.Desktop', 'Vpn', 'WireGuardTunnelEngine.cs'), 'utf8');
  assert.ok(wireGuardEngine.indexOf('WireGuardProfileParser.Parse(source)') <
    wireGuardEngine.indexOf('WireGuardDependencyInstaller.EnsureInstalled'),
    'the WireGuard engine must fully validate the profile before requesting its signed runtime install');
  assert.match(desktop, /HasRasVpnRecoveryLock/,
    'recovery must respect which VPN provider owns the shared Windows firewall lock');
}

console.log('LifeLink VPN floating-island, provider import and dedicated-page regression tests passed.');
