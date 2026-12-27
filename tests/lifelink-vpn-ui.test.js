'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const network = require('../lifelink-network.js');

{
  const panel = { innerHTML: '' };
  network.renderQuickIsland(panel, {
    connectionStatus: 'disconnected',
    connectionMessage: 'Import a provider-issued WireGuard profile.',
    activeProfileName: '',
    lastProfileName: 'Example Provider',
    loading: false,
    bytesReceived: 0,
    bytesSent: 0
  });
  assert.match(panel.innerHTML, /class="ll-vpn-quick"/);
  assert.match(panel.innerHTML, /data-vpn-quick-action="power"/);
  assert.match(panel.innerHTML, /Import WireGuard profile/);
  assert.match(panel.innerHTML, /Example Provider/);
}

{
  const panel = { innerHTML: '' };
  network.renderQuickIsland(panel, {
    connectionStatus: 'connected',
    connectionMessage: 'Official WireGuard tunnel connected.',
    activeProfileName: 'Example Provider',
    connectedSinceUtc: Date.now() - 3661000,
    bytesReceived: 1024 * 1024,
    bytesSent: 1024
  });
  assert.match(panel.innerHTML, /is-connected/);
  assert.match(panel.innerHTML, /WireGuard connected/);
  assert.match(panel.innerHTML, /Example Provider/);
  assert.match(panel.innerHTML, /1\.00 MB/);
  assert.match(panel.innerHTML, /Connected for 01:01:01/);
  assert.match(panel.innerHTML, /Limited protection: public IPv4, off-tunnel IPv6 and common DNS ports are blocked on wired\/Wi-Fi only/);
}

{
  const panel = { innerHTML: '' };
  network.renderQuickIsland(panel, {
    connectionStatus: 'connected',
    connectionMessage: 'Tunnel established.',
    activeProfileName: 'Example Provider',
    connectedSinceUtc: null,
    bytesReceived: 0,
    bytesSent: 0
  });
  assert.doesNotMatch(panel.innerHTML, /Connected for/,
    'a missing native connection timestamp must not be displayed as a multi-decade session');
}

{
  const panel = { innerHTML: '' };
  network.render(panel, {
    connectionStatus: 'connected',
    connectionMessage: 'Official WireGuard tunnel connected.',
    activeProfileName: 'Example Provider',
    lastProfileName: 'Example Provider',
    connectedSinceUtc: Date.now() - 1000,
    bytesReceived: 0,
    bytesSent: 0,
    managementEvents: [],
    managementState: 'CONNECTED',
    sessionHistory: [],
    activeSession: null,
    diagnosticHistory: []
  });
  assert.match(panel.innerHTML, /data-vpn-action="disconnect"/,
    'the dedicated VPN page must expose a disconnect control while connected');
}

{
  const values = new Map();
  const storage = {
    localStorage: {
      getItem(key) { return values.has(key) ? values.get(key) : null; },
      setItem(key, value) { values.set(key, value); }
    }
  };
  network.saveLastProfileName(storage, 'Example Provider');
  assert.equal(network.loadLastProfileName(storage), 'Example Provider');
}

{
  const html = fs.readFileSync(path.join(__dirname, '..', 'index.html'), 'utf8');
  assert.match(html, /id="network-header-launcher" onclick="openIsland\('vpn'\)"/,
    'the header VPN control must open the floating VPN island');
  assert.match(html, /else if\(mode=='vpn'\)[\s\S]*?mountQuickIsland/,
    'the VPN island must use the shared LifeLink floating-island surface');
  assert.match(html, /vpn:\(\)=>[\s\S]*?id="lifelink-vpn-full"/,
    'the dedicated WireGuard page must have its own full-page route');
  assert.match(html, /rt==='vpn'&&window\.LifeLinkNetwork\)window\.LifeLinkNetwork\.mount/,
    'the dedicated VPN route must mount the complete WireGuard interface');
  assert.match(html, /if\(U\.appTab==='network'\)[\s\S]*?location\.hash='#\/vpn'/,
    'legacy Apps-network navigation must redirect to the standalone VPN page');
  assert.match(html, /if\(U\.appTab==='network'\)[\s\S]*?U\.appTab='mine'/,
    'the legacy Apps tab must reset so the Apps page remains accessible after VPN navigation');

  const networkSource = fs.readFileSync(path.join(__dirname, '..', 'lifelink-network.js'), 'utf8');
  assert.doesNotMatch(networkSource, /VPN Gate|vpngate|opengw\.net|protocol: 'auto'/i,
    'the WireGuard-only workspace must not fetch public relays or advertise protocol fallback');
  assert.match(networkSource, /data-vpn-action="import-wireguard"/);
  assert.match(networkSource, /lifelink\.vpn\.importWireGuard/);
  assert.match(networkSource, /Live VPN activity/);
  assert.match(networkSource, /Connection history/);
  assert.match(networkSource, /Security and kill-switch coverage/);

  const serviceSource = fs.readFileSync(path.join(__dirname, '..', 'desktop/LifeLink.Desktop/Vpn/WindowsWireGuardTunnelService.cs'), 'utf8');
  const dependencyInstaller = fs.readFileSync(path.join(__dirname, '..', 'desktop/LifeLink.Desktop/WireGuardDependencyInstaller.cs'), 'utf8');
  const acquisitionScript = fs.readFileSync(path.join(__dirname, '..', 'desktop/installer/Acquire-WireGuardMsi.ps1'), 'utf8');
  assert.match(acquisitionScript, /https:\/\/download\.wireguard\.com\/windows-client\//);
  assert.match(acquisitionScript, /Get-AuthenticodeSignature/);
  assert.match(acquisitionScript, /WireGuard/);
  assert.match(acquisitionScript, /WireGuard LLC/);
  assert.match(dependencyInstaller, /DO_NOT_LAUNCH=1/);
  assert.match(dependencyInstaller, /VerifyOfficialMsiSignature/);
  assert.match(dependencyInstaller, /Get-AuthenticodeSignature/);
  assert.match(dependencyInstaller, /WireGuard LLC/);
  assert.match(dependencyInstaller, /\/qn/);
  assert.match(dependencyInstaller, /Verb = "runas"/);
  assert.match(dependencyInstaller, /WireGuard/);
  assert.match(dependencyInstaller, /wg\.exe/);
  assert.match(dependencyInstaller, /REINSTALL=ALL REINSTALLMODE=vomus/);
  assert.match(dependencyInstaller, /ProcessArchitecture != RuntimeInformation\.OSArchitecture/);
  assert.match(serviceSource, /\/installtunnelservice/);
  assert.match(serviceSource, /\/uninstalltunnelservice/);
}
console.log('LifeLink official WireGuard floating-island and workspace tests passed.');
