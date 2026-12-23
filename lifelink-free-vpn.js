(function (root, factory) {
  const api = factory();
  if (typeof module === 'object' && module.exports) module.exports = api;
  if (root) root.LifeLinkFreeVpn = api;
  if (typeof window !== 'undefined' && window.document) api.install(window);
})(typeof globalThis !== 'undefined' ? globalThis : this, function () {
  'use strict';
  const INDEX_URL = 'https://raw.githubusercontent.com/GeorgeXie2333/vpngate-list-mirror/main/latest.json';
  const DATA_URL = 'https://cdn.jsdelivr.net/gh/GeorgeXie2333/vpngate-list-mirror@';
  const MAX_DIRECTORY_BYTES = 16 * 1024 * 1024;
  const MAX_CONFIG_BYTES = 256 * 1024;
  const COUNTRY_NAMES = Object.freeze({ JP: 'Japan', US: 'United States', NL: 'Netherlands' });

  function isPublicIpv4(value) {
    const parts = String(value || '').split('.');
    if (parts.length !== 4) return false;
    const octets = parts.map(Number);
    if (octets.some((part, index) => !Number.isInteger(part) || part < 0 || part > 255 || String(part) !== parts[index])) return false;
    const [a, b] = octets;
    if (a === 0 || a === 10 || a === 127 || a >= 224) return false;
    if (a === 100 && b >= 64 && b <= 127) return false;
    if (a === 169 && b === 254) return false;
    if (a === 172 && b >= 16 && b <= 31) return false;
    if (a === 192 && b === 168) return false;
    if (a === 192 && b === 0) return false;
    if (a === 198 && (b === 18 || b === 19)) return false;
    if (a === 203 && b === 0) return false;
    return true;
  }

  function normalizeServer(raw) {
    if (!raw || typeof raw !== 'object') return null;
    const ip = String(raw.ip || '').trim();
    const countryCode = String(raw.country_code || '').trim().toUpperCase();
    const config = String(raw.openvpn_config_base64 || '').trim();
    if (!isPublicIpv4(ip) || !/^[A-Z]{2}$/.test(countryCode)) return null;
    if (!/^[A-Za-z0-9+/]+={0,2}$/.test(config) || config.length > Math.ceil(MAX_CONFIG_BYTES * 4 / 3)) return null;
    return {
      id: String(raw.id || ip).slice(0, 160), ip,
      hostname: String(raw.hostname || ip).slice(0, 120),
      countryCode,
      countryName: String(raw.country_name || COUNTRY_NAMES[countryCode] || countryCode).slice(0, 80),
      pingMs: Number.isFinite(Number(raw.ping_ms)) && Number(raw.ping_ms) >= 0 ? Number(raw.ping_ms) : null,
      speedBps: Number.isFinite(Number(raw.speed_bps)) && Number(raw.speed_bps) >= 0 ? Number(raw.speed_bps) : 0,
      sessions: Number.isFinite(Number(raw.num_vpn_sessions)) && Number(raw.num_vpn_sessions) >= 0 ? Number(raw.num_vpn_sessions) : 0,
      score: Number.isFinite(Number(raw.score)) ? Number(raw.score) : 0,
      configBase64: config
    };
  }

  function rankServers(servers) {
    return [...(Array.isArray(servers) ? servers : [])].sort((a, b) => {
      const ap = a.pingMs == null ? 999999 : a.pingMs;
      const bp = b.pingMs == null ? 999999 : b.pingMs;
      const as = Math.max(1, a.speedBps || 1);
      const bs = Math.max(1, b.speedBps || 1);
      return (ap + a.sessions * 2 - Math.log10(as) * 8) -
        (bp + b.sessions * 2 - Math.log10(bs) * 8);
    });
  }

  async function sha256Hex(buffer) {
    if (!globalThis.crypto || !globalThis.crypto.subtle) throw new Error('Secure hashing is unavailable in this browser.');
    const digest = await globalThis.crypto.subtle.digest('SHA-256', buffer);
    return Array.from(new Uint8Array(digest), byte => byte.toString(16).padStart(2, '0')).join('');
  }

  async function fetchVerifiedDirectory(fetcher) {
    const request = fetcher || (typeof fetch === 'function' ? fetch.bind(globalThis) : null);
    if (!request) throw new Error('Network requests are unavailable.');
    const indexResponse = await request(INDEX_URL, { credentials: 'omit', cache: 'no-store' });
    if (!indexResponse.ok) throw new Error('The free server directory is temporarily unavailable.');
    const index = await indexResponse.json();
    if (!index || index.schema_version !== 1 || !/^[a-f0-9]{40}$/.test(String(index.data_commit || '')))
      throw new Error('The free server directory has an unsupported or invalid version.');
    const descriptor = index.files && index.files['data/servers.json'];
    if (!descriptor || !Number.isInteger(descriptor.bytes) || descriptor.bytes < 2 ||
        descriptor.bytes > MAX_DIRECTORY_BYTES || !/^[a-f0-9]{64}$/.test(String(descriptor.sha256 || '')))
      throw new Error('The free server directory failed its integrity metadata checks.');
    const response = await request(DATA_URL + index.data_commit + '/data/servers.json',
      { credentials: 'omit', cache: 'no-store' });
    if (!response.ok) throw new Error('Could not download the free server list.');
    const bytes = await response.arrayBuffer();
    if (bytes.byteLength !== descriptor.bytes || await sha256Hex(bytes) !== descriptor.sha256)
      throw new Error('The free server list failed its integrity check. No servers were loaded.');
    const payload = JSON.parse(new TextDecoder().decode(bytes));
    if (!payload || payload.schema_version !== 1 || !Array.isArray(payload.servers) ||
        payload.servers.length !== descriptor.server_count || payload.servers.length > 5000)
      throw new Error('The free server list has an invalid structure.');
    const unique = new Map();
    payload.servers.forEach(raw => {
      const server = normalizeServer(raw);
      if (server && !unique.has(server.id)) unique.set(server.id, server);
    });
    return { index, servers: rankServers([...unique.values()]) };
  }

  function decodeOpenVpnConfig(server) {
    if (!server || !server.configBase64) throw new Error('This server has no OpenVPN configuration.');
    const binary = atob(server.configBase64);
    if (binary.length > MAX_CONFIG_BYTES) throw new Error('The VPN configuration is too large.');
    const config = new TextDecoder().decode(Uint8Array.from(binary, char => char.charCodeAt(0)));
    const remoteLines = config.split(/\r?\n/).filter(line => /^\s*remote\s+/i.test(line) && !/^\s*[#;]/.test(line));
    const escapedIp = server.ip.replace(/\./g, '\\.');
    if (!remoteLines.some(line => new RegExp('^\\s*remote\\s+' + escapedIp + '\\s+\\d+', 'i').test(line)))
      throw new Error('The downloaded configuration does not match the selected server.');
    return config;
  }

  function install(win) {
    let snapshot = null, selectedId = '', mode = 'automatic', busy = false;
    const escapeHtml = value => String(value == null ? '' : value).replace(/[&<>"']/g, char =>
      ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[char]);
    function settingsRoot() {
      const heading = [...win.document.querySelectorAll('h1')].find(item => item.textContent.trim() === 'Settings');
      if (!heading) return null;
      return heading.parentElement && heading.parentElement.querySelector('.col') ||
        heading.parentElement && heading.parentElement.nextElementSibling;
    }
    function selectedServer() {
      return snapshot && snapshot.servers.find(server => server.id === selectedId) || null;
    }
    function render() {
      const rootNode = settingsRoot();
      if (!rootNode) return;
      let card = win.document.getElementById('lifelink-free-vpn-card');
      if (!card) {
        card = win.document.createElement('section');
        card.id = 'lifelink-free-vpn-card';
        card.className = 'glass card';
        rootNode.insertBefore(card, rootNode.firstChild);
      }
      const servers = snapshot ? snapshot.servers : [];
      const countries = [...new Map(servers.map(server => [server.countryCode, server.countryName])).entries()]
        .sort((a, b) => a[1].localeCompare(b[1]));
      const selected = selectedServer();
      const countryRows = countries.map(([code, name]) => '<option value="' + escapeHtml(code) + '">' +
        escapeHtml(name) + ' · ' + servers.filter(server => server.countryCode === code).length + '</option>').join('');
      const serverRows = servers.slice(0, 80).map(server => '<option value="' + escapeHtml(server.id) + '"' +
        (server.id === selectedId ? ' selected' : '') + '>' + escapeHtml(server.countryName) + ' · ' +
        escapeHtml(server.ip) + ' · ' + (server.pingMs == null ? 'ping unknown' : server.pingMs + ' ms') + '</option>').join('');
      card.innerHTML =
        '<div style="display:flex;align-items:center;gap:12px;flex-wrap:wrap"><div style="font-size:24px">◈</div><div style="flex:1;min-width:180px"><h2 style="margin:0">LifeLink VPN</h2><p class="sub" style="margin:3px 0 0">Free public VPN Gate relays · automatic discovery and manual selection</p></div><span class="tag">Free servers only</span></div>' +
        '<p class="sub" style="font-size:12px;margin:12px 0">LifeLink checks a public directory of volunteer-operated relays. Server availability and privacy practices vary by operator; these relays are not suitable for sensitive accounts or confidential traffic.</p>' +
        '<div style="display:flex;gap:8px;flex-wrap:wrap;margin:10px 0"><button type="button" class="btn ' + (mode === 'automatic' ? 'pri' : '') + '" data-vpn-mode="automatic">Automatic · best available</button><button type="button" class="btn ' + (mode === 'manual' ? 'pri' : '') + '" data-vpn-mode="manual">Manual · choose server</button><button type="button" class="btn" id="lifelink-vpn-refresh" ' + (busy ? 'disabled' : '') + '>↻ Find free servers</button></div>' +
        (mode === 'manual' ? '<label for="lifelink-vpn-country" class="sub">Free country</label><select id="lifelink-vpn-country" style="max-width:100%;margin:4px 0 10px"><option value="">All free countries</option>' + countryRows + '</select><label for="lifelink-vpn-server" class="sub">Free server</label><select id="lifelink-vpn-server" style="max-width:100%;margin:4px 0 10px"><option value="">Choose a free server</option>' + serverRows + '</select>' : '') +
        '<div id="lifelink-vpn-result" class="glass card" style="padding:12px;margin:10px 0"><b>' +
        (selected ? escapeHtml(selected.countryName + ' · ' + selected.ip) : 'No server selected') +
        '</b><p class="sub" style="margin:4px 0 0">' + (selected ? escapeHtml((selected.pingMs == null ? 'Ping unavailable' :
        selected.pingMs + ' ms ping') + ' · ' + Math.round(selected.speedBps / 1000000) +
        ' Mbps reported speed · ' + selected.sessions + ' sessions') : 'Search to find currently listed free relays.') + '</p></div>' +
        '<div style="display:flex;gap:8px;flex-wrap:wrap"><button type="button" class="btn pri" id="lifelink-vpn-config" ' +
        (selected ? '' : 'disabled') + '>Download selected server config</button><span id="lifelink-vpn-status" class="sub" role="status" style="align-self:center">' +
        (snapshot ? 'Directory refreshed ' + escapeHtml(new Date(snapshot.index.fetched_at).toLocaleString()) : 'Not searched yet') + '</span></div>' +
        '<p class="sub" style="font-size:11px;margin:10px 0 0">Server discovery and selection are implemented here. This browser-only directory does not create a device VPN tunnel or route traffic. App-wide connection is enabled only by the native tunnel service, which is not yet installed in this build. CroxyProxy remains a separate browser tool.</p>';
      card.querySelectorAll('[data-vpn-mode]').forEach(button => button.addEventListener('click', () => {
        mode = button.dataset.vpnMode === 'manual' ? 'manual' : 'automatic';
        if (mode === 'automatic' && snapshot && snapshot.servers[0]) selectedId = snapshot.servers[0].id;
        render();
      }));
      const refresh = card.querySelector('#lifelink-vpn-refresh');
      if (refresh) refresh.addEventListener('click', refreshDirectory);
      const country = card.querySelector('#lifelink-vpn-country');
      const serverSelect = card.querySelector('#lifelink-vpn-server');
      if (country && serverSelect) {
        country.addEventListener('change', () => {
          const filtered = servers.filter(server => !country.value || server.countryCode === country.value);
          serverSelect.innerHTML = '<option value="">Choose a free server</option>' + filtered.slice(0, 80).map(server =>
            '<option value="' + escapeHtml(server.id) + '">' + escapeHtml(server.countryName) + ' · ' +
            escapeHtml(server.ip) + ' · ' + (server.pingMs == null ? 'ping unknown' : server.pingMs + ' ms') + '</option>').join('');
        });
        serverSelect.addEventListener('change', () => { selectedId = serverSelect.value; render(); });
      }
      const download = card.querySelector('#lifelink-vpn-config');
      if (download) download.addEventListener('click', () => {
        try {
          const server = selectedServer();
          if (!server) return;
          const config = decodeOpenVpnConfig(server);
          const blob = new Blob([config], { type: 'application/x-openvpn-profile' });
          const url = URL.createObjectURL(blob);
          const anchor = win.document.createElement('a');
          anchor.href = url;
          anchor.download = 'lifelink-' + server.countryCode.toLowerCase() + '-' + server.ip.replace(/\./g, '-') + '.ovpn';
          anchor.click();
          URL.revokeObjectURL(url);
          const status = card.querySelector('#lifelink-vpn-status');
          if (status) status.textContent = 'Configuration downloaded. Review it before importing into a trusted VPN client.';
        } catch (error) {
          const status = card.querySelector('#lifelink-vpn-status');
          if (status) status.textContent = error.message;
        }
      });
    }
    async function refreshDirectory() {
      if (busy) return;
      busy = true; render();
      try {
        snapshot = await fetchVerifiedDirectory();
        if (mode === 'automatic' || !snapshot.servers.some(server => server.id === selectedId))
          selectedId = snapshot.servers[0] ? snapshot.servers[0].id : '';
        render();
        const status = win.document.getElementById('lifelink-vpn-status');
        if (status) status.textContent = snapshot.servers.length + ' free OpenVPN relays found · updated ' +
          new Date(snapshot.index.fetched_at).toLocaleString();
      } catch (error) {
        render();
        const status = win.document.getElementById('lifelink-vpn-status');
        if (status) status.textContent = error.message;
      } finally { busy = false; render(); }
    }
    const observer = new win.MutationObserver(render);
    observer.observe(win.document.body, { childList: true, subtree: true });
    win.addEventListener('hashchange', render);
    render();
    win.LifeLinkFreeVpn.refresh = refreshDirectory;
    win.LifeLinkFreeVpn.getSnapshot = () => snapshot;
  }
  return { isPublicIpv4, normalizeServer, rankServers, fetchVerifiedDirectory, decodeOpenVpnConfig, install };
});
