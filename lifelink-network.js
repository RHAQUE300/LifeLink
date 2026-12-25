(function (root) {
  'use strict';

  const DIRECTORY_URLS = [
    'https://cdn.jsdelivr.net/gh/GeorgeXie2333/vpngate-list-mirror@latest/data/vpngate.csv',
    'https://raw.githubusercontent.com/GeorgeXie2333/vpngate-list-mirror/main/data/vpngate.csv'
  ];
  const REQUEST_TIMEOUT_MS = 15000;
  const MAX_RESPONSE_BYTES = 8 * 1024 * 1024;
  let activeVpnState = null;
  let activeVpnUpdate = null;
  let activeVpnFailover = null;
  const VPN_DIAGNOSTICS_STORAGE_KEY = 'lifelink.vpn.diagnostics.v1';
  const VPN_LAST_RELAY_STORAGE_KEY = 'lifelink.vpn.lastRelay.v1';
  const MAX_MANAGEMENT_EVENTS = 100;
  let activeVpnQuickPanel = null;
  let activeVpnQuickUpdate = null;
  let activeVpnManualPanel = null;
  let activeVpnControls = null;

  function formatBytes(value) {
    const bytes = Number(value);
    if (!Number.isFinite(bytes) || bytes < 0) return '0 B';
    if (bytes < 1024) return Math.round(bytes) + ' B';
    const units = ['KB', 'MB', 'GB', 'TB'];
    let amount = bytes / 1024;
    let index = 0;
    while (amount >= 1024 && index < units.length - 1) {
      amount /= 1024;
      index += 1;
    }
    return amount.toFixed(amount >= 100 ? 0 : amount >= 10 ? 1 : 2) + ' ' + units[index];
  }

  function detectImportedProfileType(profileText) {
    const source = String(profileText || '');
    if (/^\s*\[Interface\]\s*$/mi.test(source) && /^\s*\[Peer\]\s*$/mi.test(source))
      return 'wireguard';
    if (/^\s*(?:client|remote|dev|proto)\b|^\s*<(?:ca|cert|key)>/mi.test(source))
      return 'openvpn';
    return null;
  }

  function normaliseManagementEvent(message) {
    if (!message || !Number.isFinite(Number(message.sequence)) || Number(message.sequence) < 1) return null;
    const kind = String(message.kind || 'info').toLowerCase();
    if (!['connection', 'log', 'state', 'bytecount', 'info', 'warning'].includes(kind)) return null;
    const numeric = value => value == null || value === '' ? null :
      (Number.isFinite(Number(value)) && Number(value) >= 0 ? Number(value) : null);
    return {
      sequence: Number(message.sequence),
      kind,
      timestampUtc: String(message.timestampUtc || new Date().toISOString()),
      message: String(message.message || ''),
      state: String(message.state || ''),
      bytesReceived: numeric(message.bytesReceived),
      bytesSent: numeric(message.bytesSent)
    };
  }

  function loadVpnDiagnostics(target) {
    try {
      const parsed = JSON.parse(target.localStorage.getItem(VPN_DIAGNOSTICS_STORAGE_KEY) || '[]');
      return Array.isArray(parsed) ? parsed.filter(item => item && typeof item.message === 'string').slice(-5) : [];
    } catch { return []; }
  }

  function saveVpnDiagnostic(target, entry) {
    const history = loadVpnDiagnostics(target);
    history.push(entry);
    const retained = history.slice(-5);
    try { target.localStorage.setItem(VPN_DIAGNOSTICS_STORAGE_KEY, JSON.stringify(retained)); } catch {}
    return retained;
  }

  function loadLastRelay(target) {
    try {
      const parsed = JSON.parse(target.localStorage.getItem(VPN_LAST_RELAY_STORAGE_KEY) || 'null');
      if (!parsed || typeof parsed.label !== 'string' || !parsed.label.trim()) return null;
      return { id: String(parsed.id || '').slice(0, 180), label: parsed.label.slice(0, 180), kind: parsed.kind === 'profile' ? 'profile' : 'relay' };
    } catch { return null; }
  }

  function saveLastRelay(target, relay) {
    if (!relay || typeof relay.label !== 'string') return null;
    const safe = { id: String(relay.id || '').slice(0, 180), label: relay.label.slice(0, 180), kind: relay.kind === 'profile' ? 'profile' : 'relay' };
    try { target.localStorage.setItem(VPN_LAST_RELAY_STORAGE_KEY, JSON.stringify(safe)); } catch {}
    return safe;
  }

  if (root && root.addEventListener && !root.__lifeLinkVpnTelemetryListener) {
    root.__lifeLinkVpnTelemetryListener = event => {
      if (!activeVpnState || !event.detail) return;
      const item = normaliseManagementEvent(event.detail);
      if (!item || activeVpnState.managementEvents.some(existing => existing.sequence === item.sequence)) return;
      activeVpnState.managementEvents.push(item);
      activeVpnState.managementEvents = activeVpnState.managementEvents.slice(-MAX_MANAGEMENT_EVENTS);
      if (item.state) activeVpnState.managementState = item.state;
      if (item.kind === 'bytecount') {
        if (item.bytesReceived !== null) activeVpnState.bytesReceived = item.bytesReceived;
        if (item.bytesSent !== null) activeVpnState.bytesSent = item.bytesSent;
      }
      if (activeVpnUpdate) activeVpnUpdate();
    };
    root.addEventListener('lifelink.vpnTelemetry', root.__lifeLinkVpnTelemetryListener);
  }
  if (root && root.addEventListener && !root.__lifeLinkVpnStatusListener) {
    root.__lifeLinkVpnStatusListener = event => {
      if (!activeVpnState || !event.detail) return;
      const previous = activeVpnState.connectionStatus;
      const next = String(event.detail.status || 'disconnected');
      activeVpnState.connectionStatus = next;
      activeVpnState.connectionMessage = String(event.detail.message || 'VPN status unavailable.');
      if (['error', 'missing-runtime', 'disconnected'].includes(next) &&
          ['connecting', 'connected'].includes(previous)) {
        const failedRelay = activeVpnState.servers.find(server => server.id === activeVpnState.selectedId);
        activeVpnState.diagnosticHistory = saveVpnDiagnostic(root, {
          timestamp: new Date().toISOString(),
          status: next,
          relay: failedRelay ? failedRelay.country + ' · ' + failedRelay.ip :
            (activeVpnState.activeProfileName ? activeVpnState.activeProfileName + ' · imported OpenVPN profile' :
              activeVpnState.lastRelay && activeVpnState.lastRelay.label || activeVpnState.selectedId || 'Automatic relay (not resolved)'),
          message: activeVpnState.connectionMessage
        });
      }
      if (next === 'connected') {
        activeVpnState.failedServerIds = [];
        activeVpnState.retryCount = 0;
      } else if (['disconnected', 'error'].includes(next) &&
          ['connecting', 'connected'].includes(previous) &&
          activeVpnState.mode === 'automatic' &&
          activeVpnFailover &&
          !/administrator approval|not installed|invalid vpn|vpn profile|profile rejected|unsupported|platform only|could not send|process may still be active|could not confirm shutdown|control channel|session is already running/i.test(activeVpnState.connectionMessage)) {
        activeVpnFailover();
      }
      if (activeVpnUpdate) activeVpnUpdate();
    };
    root.addEventListener('lifelink.vpnStatus', root.__lifeLinkVpnStatusListener);
  }

  // Windows WebView2 sends native-to-page messages through chrome.webview,
  // whereas the VPN UI consumes the cross-platform lifelink.vpnStatus event.
  // Forward only the native VPN status message into that shared event channel.
  if (root && root.chrome && root.chrome.webview &&
      typeof root.chrome.webview.addEventListener === 'function' &&
      !root.__lifeLinkNativeVpnMessageListener) {
    root.__lifeLinkNativeVpnMessageListener = event => {
      let message = event && event.data;
      if (typeof message === 'string') {
        try { message = JSON.parse(message); } catch { return; }
      }
      if (!message) return;
      if (message.type === 'lifelink.vpnStatus') {
        root.dispatchEvent(new root.CustomEvent('lifelink.vpnStatus', {
          detail: {
            status: String(message.status || 'disconnected'),
            message: String(message.message || 'VPN status unavailable.'),
            connected: message.connected === true
          }
        }));
      } else if (message.type === 'lifelink.vpnTelemetry') {
        root.dispatchEvent(new root.CustomEvent('lifelink.vpnTelemetry', { detail: message }));
      }
    };
    root.chrome.webview.addEventListener('message', root.__lifeLinkNativeVpnMessageListener);
  }

  function parseCsvLine(line) {
    const fields = [];
    let value = '';
    let quoted = false;
    for (let i = 0; i < line.length; i += 1) {
      const char = line[i];
      if (char === '"') {
        if (quoted && line[i + 1] === '"') {
          value += '"';
          i += 1;
        } else {
          quoted = !quoted;
        }
      } else if (char === ',' && !quoted) {
        fields.push(value);
        value = '';
      } else {
        value += char;
      }
    }
    fields.push(value);
    return fields;
  }

  function isPublicIpv4(ip) {
    const parts = String(ip || '').split('.').map(Number);
    if (parts.length !== 4 || parts.some(part => !Number.isInteger(part) || part < 0 || part > 255)) return false;
    if (parts.join('.') !== String(ip)) return false;
    const [a, b, c] = parts;
    if (a === 0 || a === 10 || a === 127 || a >= 224) return false;
    if (a === 100 && b >= 64 && b <= 127) return false;
    if (a === 169 && b === 254) return false;
    if (a === 172 && b >= 16 && b <= 31) return false;
    if (a === 192 && (b === 0 || b === 168)) return false;
    if (a === 192 && b === 88 && c === 99) return false;
    if (a === 198 && (b === 18 || b === 19 || (b === 51 && c === 100))) return false;
    if (a === 203 && b === 0 && c === 113) return false;
    return true;
  }

  function parseServerDirectory(csv) {
    const lines = String(csv || '').replace(/^\uFEFF/, '').split(/\r?\n/);
    const headerLine = lines.findIndex(line => line.trim().startsWith('#HostName,'));
    if (headerLine < 0) throw new Error('The free-server directory returned an unrecognised format.');
    const headers = parseCsvLine(lines[headerLine].trim().slice(1));
    const rows = [];
    for (const line of lines.slice(headerLine + 1)) {
      if (!line.trim() || line.trim().startsWith('*')) continue;
      const values = parseCsvLine(line);
      if (values.length !== headers.length) continue;
      const record = Object.fromEntries(headers.map((header, index) => [header, values[index]]));
      const ip = String(record.IP || '');
      const config = String(record.OpenVPN_ConfigData_Base64 || '').trim();
      if (!/^(?:\d{1,3}\.){3}\d{1,3}$/.test(ip) || !isPublicIpv4(ip) || !config || !/^[A-Za-z0-9+/]+={0,2}$/.test(config)) continue;
      const octets = ip.split('.').map(Number);
      if (octets.some(part => part > 255)) continue;
      rows.push({
        id: ip,
        ip,
        hostName: String(record.HostName || ip),
        country: String(record.CountryLong || 'Unknown'),
        countryCode: String(record.CountryShort || '').toUpperCase(),
        pingMs: Number(record.Ping) > 0 ? Number(record.Ping) : null,
        speedMbps: Number(record.Speed) > 0 ? Number(record.Speed) / 1000000 : null,
        sessions: Number(record.NumVpnSessions) || 0,
        score: Number(record.Score) || 0,
        openVpnConfigBase64: config,
        source: 'VPN Gate public volunteer relay',
        free: true
      });
    }
    return rows;
  }

  function rankServers(servers) {
    return [...servers].sort((a, b) => {
      const pingA = a.pingMs == null ? Number.MAX_SAFE_INTEGER : a.pingMs;
      const pingB = b.pingMs == null ? Number.MAX_SAFE_INTEGER : b.pingMs;
      const speedA = a.speedMbps == null ? 0 : a.speedMbps;
      const speedB = b.speedMbps == null ? 0 : b.speedMbps;
      return pingA - pingB || speedB - speedA || b.score - a.score;
    });
  }

  async function loadServers(fetchImpl) {
    const fetcher = fetchImpl || (root && root.fetch);
    if (typeof fetcher !== 'function') throw new Error('Network requests are unavailable in this environment.');
    let lastError = null;
    for (const url of DIRECTORY_URLS) {
      // Give each mirror its own timeout. A stalled first mirror must not abort
      // the shared signal and prevent the fallback mirror from being attempted.
      const controller = typeof AbortController === 'function' ? new AbortController() : null;
      const timer = controller ? setTimeout(() => controller.abort(), REQUEST_TIMEOUT_MS) : null;
      try {
        const response = await fetcher(url, {
          method: 'GET', mode: 'cors', credentials: 'omit', cache: 'no-store',
          signal: controller ? controller.signal : undefined
        });
        if (!response || !response.ok) throw new Error('HTTP ' + (response ? response.status : 'unavailable'));
        const csv = await response.text();
        if (csv.length > MAX_RESPONSE_BYTES) throw new Error('The free-server directory response was unexpectedly large.');
        return rankServers(parseServerDirectory(csv));
      } catch (error) {
        lastError = error;
      } finally {
        if (timer !== null) clearTimeout(timer);
      }
    }
    throw new Error('The free VPN directory could not be reached. ' + String(lastError && lastError.message || ''));
  }

  function escapeHtml(value) {
    return String(value == null ? '' : value).replace(/[&<>"']/g, char => ({
      '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
    })[char]);
  }

  function isVpnSessionActive(status) {
    return ['connected', 'connecting', 'disconnecting'].includes(String(status || ''));
  }

  function hasMacTunnelblickBridge(target) {
    const handler = target && target.webkit && target.webkit.messageHandlers && target.webkit.messageHandlers.lifelinkNative;
    return !!(target && target.__LIFELINK_NATIVE_MAC__ && handler && typeof handler.postMessage === 'function');
  }

  function render(panel, state) {
    const sessionActive = isVpnSessionActive(state.connectionStatus);
    const servers = state.servers;
    const countries = [...new Set(servers.map(server => server.country))].sort((a, b) => a.localeCompare(b));
    const selectedCountry = state.country;
    const visible = selectedCountry === 'all' ? servers : servers.filter(server => server.country === selectedCountry);
    const selected = servers.find(server => server.id === state.selectedId) || null;
    const latestDiagnostic = state.diagnosticHistory && state.diagnosticHistory[state.diagnosticHistory.length - 1];
    const macTunnelblick = hasMacTunnelblickBridge(root);
    const managementEvents = (state.managementEvents || []).slice(-50);
    const managementState = state.managementState || 'Waiting for OpenVPN';
    const liveConsoleHtml = !macTunnelblick
      ? '<section style="margin-top:14px;padding:14px;border:1px solid var(--gb);border-radius:14px;background:rgba(20,28,45,.035)">' +
        '<div class="row" style="justify-content:space-between;align-items:center;gap:8px;flex-wrap:wrap;margin:0;padding:0;border:0">' +
          '<div><h3 style="margin:0;font-size:15px">OpenVPN live interface</h3><p class="sub" style="margin:3px 0 0">Authenticated management channel · same OpenVPN process</p></div>' +
          '<span class="tag">' + escapeHtml(managementState) + '</span></div>' +
        '<div style="display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:8px;margin-top:12px">' +
          '<div class="glass" style="padding:10px;border-radius:10px"><small class="sub">Received</small><div style="font-size:17px;font-weight:700">' + escapeHtml(formatBytes(state.bytesReceived)) + '</div></div>' +
          '<div class="glass" style="padding:10px;border-radius:10px"><small class="sub">Sent</small><div style="font-size:17px;font-weight:700">' + escapeHtml(formatBytes(state.bytesSent)) + '</div></div>' +
        '</div>' +
        '<div style="display:flex;align-items:center;justify-content:space-between;gap:8px;margin:12px 0 6px"><b style="font-size:12px">Live OpenVPN console</b><span class="sub" style="margin:0;font-size:11px">' + managementEvents.length + ' recent events</span></div>' +
        '<div role="log" aria-live="polite" aria-label="Live OpenVPN management events" style="max-height:240px;min-height:74px;overflow:auto;padding:10px;border-radius:10px;background:#101827;color:#d7e1f1;font:11px/1.55 ui-monospace,SFMono-Regular,Consolas,monospace">' +
          (managementEvents.length ? managementEvents.slice().reverse().map(item =>
            '<div style="padding:2px 0;border-bottom:1px solid rgba(255,255,255,.06)"><span style="color:#91a4c3">' + escapeHtml(new Date(item.timestampUtc).toLocaleTimeString()) + '</span> <span style="color:' + (item.kind === 'warning' ? '#ffbf69' : item.kind === 'state' ? '#80d6b2' : '#90b6ee') + '">' + escapeHtml(item.kind.toUpperCase()) + '</span> ' + escapeHtml(item.message) + '</div>'
          ).join('') : '<div style="color:#9aabc4">Waiting for the authenticated OpenVPN management feed. Connect to a relay to see real engine state and log events here.</div>') +
        '</div>' +
        '<div style="display:flex;justify-content:flex-end;margin-top:8px"><button type="button" class="btn" data-vpn-action="copy-live-log" ' + (managementEvents.length ? '' : 'disabled') + '>Copy live OpenVPN log</button></div>' +
        '</section>'
      : '';
    const diagnosticHtml = latestDiagnostic
      ? '<details open style="margin-top:12px;padding:12px;border:1px solid var(--gb);border-radius:12px;background:rgba(180,60,40,.06)">' +
        '<summary style="cursor:pointer;font-weight:600">Last VPN failure · saved across refreshes</summary>' +
        '<p class="sub" style="margin:8px 0 4px">' + escapeHtml(latestDiagnostic.timestamp) + ' · ' + escapeHtml(latestDiagnostic.relay) + ' · ' + escapeHtml(latestDiagnostic.status) + '</p>' +
        '<pre style="white-space:pre-wrap;overflow-wrap:anywhere;max-height:260px;overflow:auto;font:12px/1.5 monospace;margin:6px 0">' + escapeHtml(latestDiagnostic.message) + '</pre>' +
        '<button type="button" class="btn" data-vpn-action="copy-diagnostics">Copy saved VPN diagnostics</button></details>'
      : '';
    const nativeBridge = root && root.chrome && root.chrome.webview || (macTunnelblick ? {
      postMessage: payload => root.webkit.messageHandlers.lifelinkNative.postMessage(payload)
    } : null);
    const connectDisabled = !nativeBridge || !selected || state.connectionStatus === 'disconnecting' || (macTunnelblick && state.connectionStatus === 'connecting');
    const connectLabel = macTunnelblick ? 'Import to Tunnelblick' :
      (state.connectionStatus === 'connected' || state.connectionStatus === 'connecting' || state.connectionStatus === 'error' ? 'Disconnect VPN' : state.connectionStatus === 'disconnecting' ? 'Disconnecting…' : 'Connect' + (selected ? ' to ' + escapeHtml(selected.country) : ''));
    const runtimeLink = state.connectionStatus === 'missing-wireguard-runtime'
      ? ' <a href="https://www.wireguard.com/install/" target="_blank" rel="noopener noreferrer">Install WireGuard for Windows</a>'
      : state.connectionStatus === 'missing-runtime'
        ? (macTunnelblick ? ' <a href="https://www.tunnelblick.net/downloads.html" target="_blank" rel="noopener noreferrer">Install free Tunnelblick</a>' : ' <a href="https://openvpn.net/community-downloads/" target="_blank" rel="noopener noreferrer">Install OpenVPN Community</a>')
        : '';
    const importedWireGuard = state.importedProfileType === 'wireguard';
    const importedProtocolName = importedWireGuard ? 'WireGuard' : 'OpenVPN';
    const profileCredentialsHtml = !importedWireGuard
      ? '<div style="display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:8px;margin-top:10px"><label style="font-size:11px">Username<input type="text" data-vpn-field="importedUsername" autocomplete="username" value="' + escapeHtml(state.importedUsername || '') + '" placeholder="Optional" style="display:block;width:100%;margin-top:4px"></label><label style="font-size:11px">Password<input type="password" data-vpn-field="importedPassword" autocomplete="current-password" value="' + escapeHtml(state.importedPassword || '') + '" placeholder="Optional" style="display:block;width:100%;margin-top:4px"></label></div>'
      : '<p class="sub" style="font-size:10px;margin:8px 0 0">WireGuard keys are contained in the selected configuration. LifeLink validates the profile and stores the temporary tunnel file with Windows-only access permissions.</p>';
    const importProfileHtml = !macTunnelblick && nativeBridge
      ? '<section style="margin-top:16px;padding:14px;border:1px solid var(--gb);border-radius:14px;background:rgba(20,28,45,.025)">' +
        '<h3 style="font-size:14px;margin:0 0 4px">Use another VPN provider</h3>' +
        '<p class="sub" style="font-size:11px;margin:0 0 10px">Import a self-contained OpenVPN .ovpn profile or WireGuard .conf file. LifeLink detects the protocol and controls its native Windows tunnel service from this workspace—no separate VPN tray window is needed.</p>' +
        '<div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap"><input type="file" accept=".ovpn,.conf,application/x-openvpn-profile,text/plain" data-vpn-profile-file aria-label="Choose OpenVPN or WireGuard profile" style="max-width:100%"><span class="tag">' + (state.importedProfileBase64 ? importedProtocolName + ' profile ready' : state.activeProfileType && state.activeProfileName === state.importedProfileName && isVpnSessionActive(state.connectionStatus) ? 'Profile sent to engine' : 'No profile selected') + '</span></div>' +
        (state.importedProfileName ? '<p class="sub" style="font-size:11px;margin:7px 0 0">Selected: <b>' + escapeHtml(state.importedProfileName) + '</b> · ' + escapeHtml(importedProtocolName) + ' · ' + Math.round((state.importedProfileBytes || 0) / 1024) + ' KB</p>' : '') +
        profileCredentialsHtml +
        (importedWireGuard ? '' : '<p class="sub" style="font-size:10px;margin:8px 0 0">OpenVPN profiles must include certificates and keys inline; profiles that depend on external files, scripts, plugins or management directives are rejected. Optional credentials are used only for the active session and are not saved to your LifeLink account.</p>') +
        '<div class="row" style="border:0;justify-content:flex-end;gap:8px;margin-top:10px"><button type="button" class="btn" data-vpn-action="clear-profile" ' + (state.importedProfileBase64 ? '' : 'disabled') + '>Clear profile</button><button type="button" class="btn pri" data-vpn-action="connect-profile" ' + (state.importedProfileBase64 && state.connectionStatus !== 'connected' && state.connectionStatus !== 'connecting' && state.connectionStatus !== 'disconnecting' ? '' : 'disabled') + '>Connect with ' + importedProtocolName + '</button></div>' +
        '</section>'
      : '';
    panel.innerHTML = [
      '<section class="glass card" style="grid-column:1/-1;padding:20px">',
      '<div class="row" style="justify-content:space-between;gap:12px;flex-wrap:wrap;border:0;padding-top:0">',
      '<div><h2 style="margin:0">LifeLink VPN</h2><p class="sub" style="margin:4px 0 0">' + (macTunnelblick ? 'Free public relays · Tunnelblick hand-off for macOS' : 'VPN Gate free relays + imported OpenVPN and WireGuard providers · one LifeLink-controlled Windows VPN workspace') + '</p></div>',
      '<span class="tag low">VPN Gate + imported profiles</span></div>',
      '<div class="row" style="gap:8px;flex-wrap:wrap"><button type="button" class="btn pri" data-vpn-action="automatic" ' + (sessionActive ? 'disabled ' : '') + 'aria-pressed="' + String(state.mode === 'automatic') + '">⚡ Automatic</button><button type="button" class="btn" data-vpn-action="manual" ' + (sessionActive ? 'disabled ' : '') + 'aria-pressed="' + String(state.mode === 'manual') + '">🌐 Manual selection</button><button type="button" class="btn" data-vpn-action="refresh">↻ Refresh free servers</button></div>',
      '<p class="sub" style="margin:8px 0 12px">' + escapeHtml(state.status) + '</p>',
      '<div class="row" style="gap:10px;flex-wrap:wrap"><label for="lifelink-vpn-country" style="font-size:12px;font-weight:600">Free country</label><select id="lifelink-vpn-country" data-vpn-action="country" ' + (sessionActive ? 'disabled ' : '') + 'style="max-width:260px"><option value="all">All free locations</option>' + countries.map(country => '<option value="' + escapeHtml(country) + '"' + (country === selectedCountry ? ' selected' : '') + '>' + escapeHtml(country) + '</option>').join('') + '</select><span class="tag">' + visible.length + ' available</span></div>',
      '<div style="display:grid;gap:8px;margin-top:14px">',
      visible.slice(0, 40).map(server => '<button type="button" ' + (['connected','connecting','disconnecting'].includes(state.connectionStatus) ? 'disabled ' : '') + 'class="glass" data-vpn-server="' + escapeHtml(server.id) + '" aria-pressed="' + String(state.selectedId === server.id) + '" style="display:flex;align-items:center;gap:12px;text-align:left;padding:12px;border-radius:14px;cursor:pointer;border:1px solid ' + (state.selectedId === server.id ? 'var(--ac)' : 'var(--gb)') + ';background:rgba(255,255,255,.42)"><span style="font-size:20px">🌐</span><span style="flex:1;min-width:0"><b>' + escapeHtml(server.country) + '</b><small style="display:block;color:var(--mut)">' + escapeHtml(server.hostName) + ' · ' + escapeHtml(server.ip) + '</small></span><span style="text-align:right;font-size:11px;color:var(--mut)">' + (server.pingMs == null ? 'Ping n/a' : server.pingMs + ' ms') + '<br>' + (server.speedMbps == null ? 'Speed n/a' : server.speedMbps.toFixed(1) + ' Mbps') + '</span></button>').join(''),
      '</div>',
      servers.length ? '' : '<p class="sub">No free VPN servers were returned. Refresh to try again.</p>',
      '<div class="row" style="border-top:1px solid var(--gb);margin-top:14px;padding-top:14px;gap:8px;flex-wrap:wrap"><button type="button" class="btn pri" data-vpn-action="connect" ' + (connectDisabled ? 'disabled' : '') + '>' + connectLabel + '</button><span class="sub" style="margin:0">' + escapeHtml(state.connectionMessage) + runtimeLink + '</span></div>',
      importProfileHtml,
      diagnosticHtml,
      liveConsoleHtml,
      '<p class="sub" style="font-size:11px;margin:12px 0 0">These are volunteer-operated public relays, not audited commercial VPN servers. Availability and privacy practices vary. Do not use unknown relays for sensitive accounts. LifeLink never substitutes paid servers or paid trials.</p>',
      '</section>'
    ].join('');
  }

  function mount(panel) {
    const state = activeVpnState || { mode: 'automatic', country: 'all', servers: [], selectedId: '', status: 'Searching the free VPN directory…', loading: false, connectionStatus: 'disconnected', connectionMessage: 'Checking native VPN engine…', failedServerIds: [], retryCount: 0, diagnosticHistory: loadVpnDiagnostics(root), managementEvents: [], managementState: 'Waiting for OpenVPN', bytesReceived: 0, bytesSent: 0, importedProfileBase64: '', importedProfileName: '', importedProfileBytes: 0, importedProfileType: 'openvpn', importedUsername: '', importedPassword: '', activeProfileName: '', activeProfileType: '', lastRelay: loadLastRelay(root) };
    activeVpnState = state;
    activeVpnManualPanel = panel;
    const update = () => {
      if (activeVpnManualPanel) render(activeVpnManualPanel, state);
      if (activeVpnQuickUpdate) activeVpnQuickUpdate();
    };
    activeVpnUpdate = update;
    const macTunnelblick = hasMacTunnelblickBridge(root);
    const nativeBridge = root && root.chrome && root.chrome.webview || (macTunnelblick ? {
      postMessage: payload => root.webkit.messageHandlers.lifelinkNative.postMessage(payload)
    } : null);
    const startServer = chosen => {
      if (!chosen || !nativeBridge || typeof nativeBridge.postMessage !== 'function') return;
      cancelPendingFailover();
      connectionAttempt += 1;
      state.selectedId = chosen.id;
      state.activeProfileName = '';
      state.lastRelay = saveLastRelay(root, { id: chosen.id, label: chosen.country + ' · ' + chosen.ip, kind: 'relay' });
      state.managementEvents = [];
      state.managementState = 'Starting OpenVPN';
      state.bytesReceived = 0;
      state.bytesSent = 0;
      state.connectionStatus = 'connecting';
      state.connectionMessage = macTunnelblick
        ? 'Preparing the free ' + chosen.country + ' OpenVPN profile for Tunnelblick…'
        : 'Requesting Windows approval and connecting to the free ' + chosen.country + ' relay…';
      update();
      try {
        nativeBridge.postMessage({ type: 'lifelink.vpn.connect', ip: chosen.ip, configBase64: chosen.openVpnConfigBase64, country: chosen.country });
      } catch (error) {
        state.connectionStatus = 'error';
        state.connectionMessage = 'LifeLink could not send the VPN connection request to the desktop engine: ' + String(error && error.message || error);
        update();
      }
    };
    let pendingFailoverTimer = null;
    let connectionAttempt = 0;
    const cancelPendingFailover = () => {
      if (pendingFailoverTimer !== null) {
        clearTimeout(pendingFailoverTimer);
        pendingFailoverTimer = null;
      }
    };
    activeVpnFailover = () => {
      cancelPendingFailover();
      if (state.mode !== 'automatic' || state.retryCount >= 3) {
        state.connectionStatus = 'error';
        state.connectionMessage = 'The free relay disconnected and automatic retry limit was reached. No paid server will be used.';
        update();
        return;
      }
      if (state.selectedId && !state.failedServerIds.includes(state.selectedId)) state.failedServerIds.push(state.selectedId);
      const next = rankServers(state.servers).find(server => !state.failedServerIds.includes(server.id));
      if (!next) {
        state.connectionStatus = 'error';
        state.connectionMessage = 'No additional free relay is available for automatic failover.';
        update();
        return;
      }
      state.retryCount += 1;
      state.connectionMessage = 'The previous free relay failed. Its full error is saved below; trying another free relay in 8 seconds (' + state.retryCount + '/3)…';
      update();
      const failedAttempt = connectionAttempt;
      pendingFailoverTimer = setTimeout(() => {
        pendingFailoverTimer = null;
        if (connectionAttempt === failedAttempt && state.connectionStatus === 'error' && state.mode === 'automatic')
          startServer(next);
      }, 8000);
    };
    if (nativeBridge && typeof nativeBridge.postMessage === 'function') {
      try { nativeBridge.postMessage({ type: 'lifelink.vpn.getStatus' }); }
      catch (error) {
        state.connectionMessage = 'LifeLink could not query the native VPN engine: ' + String(error && error.message || error);
      }
    } else {
      state.connectionMessage = 'Open LifeLink Desktop to use the device-wide VPN engine.';
    }
    async function refresh() {
      if (state.loading) return;
      state.loading = true;
      state.status = 'Searching VPN Gate for free public relays…';
      update();
      try {
        state.servers = await loadServers();
        // Directory scans are read-only while a tunnel is active: never replace the
        // selected relay or change connection state as a side effect of refreshing.
        if (!isVpnSessionActive(state.connectionStatus)) {
          if (!state.servers.some(server => server.id === state.selectedId)) state.selectedId = state.servers[0] ? state.servers[0].id : '';
          if (state.mode === 'automatic' && state.servers.length) state.selectedId = rankServers(state.servers)[0].id;
        }
        state.status = state.servers.length
          ? 'Found ' + state.servers.length + ' free OpenVPN relay(s).' + (isVpnSessionActive(state.connectionStatus) ? ' Current VPN session was left untouched.' : ' Best available candidate is highlighted.')
          : 'No eligible free OpenVPN relays are currently listed.';
      } catch (error) {
        state.status = String(error && error.message || error);
      } finally {
        state.loading = false;
        update();
      }
    }
    const connectAutomatic = async () => {
      if (!nativeBridge || typeof nativeBridge.postMessage !== 'function') {
        state.connectionMessage = 'Open LifeLink Desktop to use the device-wide VPN engine.';
        update();
        return false;
      }
      state.mode = 'automatic';
      state.country = 'all';
      if (!state.servers.length) await refresh();
      // A user-initiated automatic reconnect starts a fresh candidate cycle;
      // failover exclusions only apply within the current connection attempt.
      state.failedServerIds = [];
      state.retryCount = 0;
      const chosen = rankServers(state.servers)[0];
      if (!chosen) {
        state.connectionMessage = 'No free OpenVPN relay is currently available. Refresh the directory and try again.';
        update();
        return false;
      }
      state.selectedId = chosen.id;
      startServer(chosen);
      return true;
    };
    const toggleConnection = async () => {
      if (macTunnelblick) {
        if (state.connectionStatus === 'connecting') return false;
        const chosen = state.servers.find(server => server.id === state.selectedId) || rankServers(state.servers)[0];
        if (!chosen) { state.connectionMessage = 'Refresh the free relay directory before connecting.'; update(); return false; }
        state.mode = 'manual';
        startServer(chosen);
        return true;
      }
      if (['connected', 'connecting', 'error'].includes(state.connectionStatus)) {
        cancelPendingFailover();
        connectionAttempt += 1;
        state.connectionStatus = 'disconnecting';
        state.connectionMessage = 'Requesting tunnel shutdown…';
        update();
        try {
          nativeBridge.postMessage({ type: 'lifelink.vpn.disconnect' });
          return true;
        } catch (error) {
          state.connectionStatus = 'error';
          state.connectionMessage = 'LifeLink could not send the VPN disconnect request: ' + String(error && error.message || error);
          update();
          return false;
        }
      }
      return connectAutomatic();
    };
    activeVpnControls = { connectAutomatic, toggleConnection, refresh, state };
    panel.addEventListener('click', event => {
      const serverButton = event.target.closest('[data-vpn-server]');
      if (serverButton) {
        state.mode = 'manual';
        state.selectedId = serverButton.dataset.vpnServer;
        update();
        return;
      }
      const button = event.target.closest('[data-vpn-action]');
      if (!button) return;
      const action = button.dataset.vpnAction;
      if (action === 'copy-live-log') {
        const liveText = state.managementEvents.map(item =>
          [item.timestampUtc, item.kind, item.state, item.message].filter(Boolean).join(' · ')).join('\n');
        const clipboard = root.navigator && root.navigator.clipboard;
        if (clipboard && typeof clipboard.writeText === 'function') {
          clipboard.writeText(liveText).then(() => {
            state.status = 'Live OpenVPN management events copied to the clipboard.';
            update();
          }).catch(() => {
            state.status = 'Clipboard access was denied. The live OpenVPN console remains visible.';
            update();
          });
        } else {
          state.status = 'Clipboard access is unavailable. The live OpenVPN console remains visible.';
          update();
        }
      } else if (action === 'copy-diagnostics') {
        const diagnosticText = state.diagnosticHistory.map(item =>
          [item.timestamp, item.status, item.relay, item.message].join('\\n')).join('\n\n');
        const clipboard = root.navigator && root.navigator.clipboard;
        if (clipboard && typeof clipboard.writeText === 'function') {
          clipboard.writeText(diagnosticText).then(() => {
            state.status = 'Saved VPN diagnostics copied to the clipboard.';
            update();
          }).catch(() => {
            state.status = 'Clipboard access was denied. The saved error remains visible above.';
            update();
          });
        } else {
          state.status = 'Clipboard access is unavailable. The saved error remains visible above.';
          update();
        }
      } else if (action === 'automatic') {
        if (isVpnSessionActive(state.connectionStatus)) return;
        state.mode = 'automatic';
        state.country = 'all';
        if (state.servers.length) state.selectedId = rankServers(state.servers)[0].id;
        state.status = state.selectedId ? 'Automatic mode selected the highest-ranked available free relay.' : 'Refresh the directory to find free relays.';
        update();
      } else if (action === 'manual') {
        if (isVpnSessionActive(state.connectionStatus)) return;
        state.mode = 'manual';
        state.status = 'Manual mode: choose any listed free server or country.';
        update();
      } else if (action === 'refresh') {
        void refresh();
      } else if (action === 'clear-profile') {
        state.importedProfileBase64 = '';
        state.importedProfileName = '';
        state.importedProfileBytes = 0;
        state.importedProfileType = 'openvpn';
        state.importedUsername = '';
        state.importedPassword = '';
        update();
      } else if (action === 'connect-profile') {
        if (!nativeBridge || typeof nativeBridge.postMessage !== 'function') {
          state.connectionMessage = 'Open LifeLink Desktop to connect an imported VPN profile.';
          update();
          return;
        }
        if (macTunnelblick) {
          state.connectionMessage = 'Imported provider profiles are currently supported by the LifeLink Windows VPN engines. The macOS Tunnelblick hand-off remains available for VPN Gate relays.';
          update();
          return;
        }
        if (!state.importedProfileBase64) {
          state.connectionMessage = 'Choose a self-contained .ovpn or WireGuard .conf profile before connecting.';
          update();
          return;
        }
        if (isVpnSessionActive(state.connectionStatus)) {
          state.connectionMessage = 'Disconnect the current VPN session before switching providers.';
          update();
          return;
        }
        const profileType = state.importedProfileType === 'wireguard' ? 'wireguard' : 'openvpn';
        const protocolName = profileType === 'wireguard' ? 'WireGuard' : 'OpenVPN';
        const profileName = String(state.importedProfileName || ('Imported ' + protocolName + ' profile')).replace(/\\.(?:ovpn|conf)$/i, '').slice(0, 120);
        state.mode = 'manual';
        state.activeProfileName = profileName;
        state.activeProfileType = profileType;
        state.selectedId = 'profile:' + profileName;
        state.lastRelay = saveLastRelay(root, { id: state.selectedId, label: profileName + ' · imported ' + protocolName + ' profile', kind: 'profile' });
        state.managementEvents = [];
        state.managementState = 'Starting imported ' + protocolName + ' profile';
        state.bytesReceived = 0;
        state.bytesSent = 0;
        state.connectionStatus = 'connecting';
        state.connectionMessage = 'Starting a ' + protocolName + ' connection to ' + profileName + '…';
        update();
        try {
          // Copy sensitive profile material into the one-shot native message,
          // then immediately release it from the page's long-lived UI state.
          nativeBridge.postMessage({
            type: 'lifelink.vpn.connectProfile',
            profileType,
            configBase64: state.importedProfileBase64,
            profileName,
            username: profileType === 'openvpn' ? state.importedUsername || '' : '',
            password: profileType === 'openvpn' ? state.importedPassword || '' : ''
          });
          state.importedProfileBase64 = '';
          state.importedUsername = '';
          state.importedPassword = '';
          state.connectionMessage = protocolName + ' profile sent to LifeLink. Sensitive profile data has been cleared from the page.';
          update();
        } catch (error) {
          state.connectionStatus = 'error';
          state.connectionMessage = 'LifeLink could not send the imported ' + protocolName + ' profile to the desktop VPN engine: ' + String(error && error.message || error);
          update();
        }
      } else if (action === 'connect') {
        if (!nativeBridge || typeof nativeBridge.postMessage !== 'function') {
          state.connectionMessage = 'The native VPN hand-off is available in the installed LifeLink Desktop app.';
          update();
          return;
        }
        if (macTunnelblick) {
          if (state.connectionStatus === 'connecting') return;
          const chosen = state.servers.find(server => server.id === state.selectedId);
          if (!chosen) {
            state.connectionMessage = 'Select a free VPN relay first.';
            update();
            return;
          }
          state.failedServerIds = [];
          state.retryCount = 0;
          startServer(chosen);
          return;
        }
        if (['connected','connecting','error'].includes(state.connectionStatus)) {
          cancelPendingFailover();
          connectionAttempt += 1;
          state.connectionStatus = 'disconnecting';
          state.connectionMessage = 'Requesting tunnel shutdown…';
          update();
          try {
            nativeBridge.postMessage({ type: 'lifelink.vpn.disconnect' });
          } catch (error) {
            state.connectionStatus = 'error';
            state.connectionMessage = 'LifeLink could not send the VPN disconnect request to the desktop engine: ' + String(error && error.message || error);
            update();
          }
          return;
        }
        const chosen = state.servers.find(server => server.id === state.selectedId);
        if (!chosen) {
          state.connectionMessage = 'Select a free VPN relay first.';
          update();
          return;
        }
        state.failedServerIds = [];
        state.retryCount = 0;
        startServer(chosen);
      }
    });
    panel.addEventListener('input', event => {
      const field = event.target && event.target.dataset && event.target.dataset.vpnField;
      if (field === 'importedUsername' || field === 'importedPassword') state[field] = String(event.target.value || '');
    });
    panel.addEventListener('change', event => {
      if (event.target.matches('[data-vpn-action="country"]')) {
        if (isVpnSessionActive(state.connectionStatus)) return;
        state.country = event.target.value;
        const first = state.servers.find(server => state.country === 'all' || server.country === state.country);
        if (first) state.selectedId = first.id;
        update();
        return;
      }
      if (event.target.matches('[data-vpn-profile-file]')) {
        const file = event.target.files && event.target.files[0];
        if (!file) return;
        if (file.size <= 0 || file.size > 512 * 1024) {
          state.connectionMessage = 'VPN profile must be between 1 byte and 512 KiB.';
          state.importedProfileBase64 = '';
          state.importedProfileName = '';
          state.importedProfileType = 'openvpn';
          update();
          return;
        }
        if (!/\\.(?:ovpn|conf)$/i.test(file.name || '')) {
          state.connectionMessage = 'Choose an .ovpn or .conf VPN profile.';
          update();
          return;
        }
        const reader = new root.FileReader();
        reader.onerror = () => { state.connectionMessage = 'LifeLink could not read the selected VPN profile.'; update(); };
        reader.onload = () => {
          try {
            const bytes = new Uint8Array(reader.result);
            const decodedText = new root.TextDecoder('utf-8', { fatal: true }).decode(bytes);
            const detectedProfileType = detectImportedProfileType(decodedText);
            if (!detectedProfileType) throw new Error('The file is neither a recognised WireGuard configuration nor an OpenVPN profile.');
            const isWireGuard = detectedProfileType === 'wireguard';
            let binary = '';
            for (let offset = 0; offset < bytes.length; offset += 0x8000)
              binary += String.fromCharCode(...bytes.subarray(offset, Math.min(offset + 0x8000, bytes.length)));
            state.importedProfileBase64 = root.btoa(binary);
            state.importedProfileName = file.name;
            state.importedProfileBytes = file.size;
            state.importedProfileType = isWireGuard ? 'wireguard' : 'openvpn';
            if (isWireGuard) {
              state.importedUsername = '';
              state.importedPassword = '';
            }
            state.connectionMessage = (isWireGuard ? 'WireGuard' : 'OpenVPN') + ' profile detected. LifeLink will use its matching native tunnel engine.';
          } catch (error) {
            state.importedProfileBase64 = '';
            state.importedProfileName = '';
            state.importedProfileType = 'openvpn';
            state.connectionMessage = 'LifeLink could not identify this VPN profile: ' + String(error && error.message || error);
          }
          update();
        };
        reader.readAsArrayBuffer(file);
      }
    });
    update();
    void refresh();
    return { refresh, state };
  }

  function renderQuickIsland(panel, state) {
    if (!panel || !state) return;
    const status = String(state.connectionStatus || 'disconnected');
    const connected = status === 'connected';
    const selected = (state.servers || []).find(server => server.id === state.selectedId) || null;
    const statusText = connected ? 'Protected' : status === 'connecting' ? 'Connecting…' :
      status === 'disconnecting' ? 'Disconnecting…' : status === 'error' ? 'Connection needs attention' :
      status === 'missing-runtime' || status === 'missing-wireguard-runtime' ? 'VPN engine unavailable' : 'Not connected';
    const actionText = connected || status === 'error' ? 'Disconnect LifeLink VPN' :
      status === 'connecting' || status === 'disconnecting' ? 'Connection in progress' : 'Connect automatically';
    const locationText = selected ? escapeHtml(selected.country + ' · ' + selected.ip) :
      (state.activeProfileName ? escapeHtml(state.activeProfileName + ' · imported ' + (state.activeProfileType === 'wireguard' ? 'WireGuard' : 'OpenVPN') + ' profile') :
        (state.lastRelay && state.lastRelay.label ? escapeHtml(state.lastRelay.label) :
          (state.loading ? 'Finding a suitable free relay…' : 'Automatic · best available free relay')));
    panel.innerHTML = '<div class="ll-vpn-quick">' +
      '<button type="button" class="ll-vpn-power' + (connected ? ' is-connected' : '') + (status === 'connecting' ? ' is-connecting' : '') + '" data-vpn-quick-action="power" aria-label="' + escapeHtml(actionText) + '" title="' + escapeHtml(actionText) + '"' +
        (status === 'connecting' || status === 'disconnecting' || (state.loading && !state.servers.length) ? ' disabled' : '') + '>' +
        '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M12 2v10"/><path d="M6.2 5.8a8 8 0 1 0 11.6 0"/></svg></button>' +
      '<div class="ll-vpn-quick-copy"><div class="ll-vpn-quick-status"><span class="ll-vpn-quick-dot' + (connected ? ' is-connected' : status === 'connecting' ? ' is-connecting' : '') + '"></span><strong>' + escapeHtml(statusText) + '</strong></div>' +
      '<div class="ll-vpn-quick-meta">' + locationText + '</div>' +
      '<p class="sub">' + escapeHtml(state.connectionMessage || state.status || 'LifeLink VPN is ready.') + '</p>' +
      (connected ? '<div class="ll-vpn-quick-meta">↓ ' + escapeHtml(formatBytes(state.bytesReceived)) + ' · ↑ ' + escapeHtml(formatBytes(state.bytesSent)) + '</div>' : '') +
      '</div></div>';
  }

  function mountQuickIsland(panel) {
    if (!panel) return null;
    if (!activeVpnState) {
      if (!root || !root.document || typeof root.document.createElement !== 'function') return null;
      mount(root.document.createElement('div'));
    }
    activeVpnQuickPanel = panel;
    activeVpnQuickUpdate = () => renderQuickIsland(panel, activeVpnState);
    panel.addEventListener('click', event => {
      const button = event.target && event.target.closest ? event.target.closest('[data-vpn-quick-action="power"]') : null;
      if (!button || button.disabled) return;
      if (activeVpnControls) void activeVpnControls.toggleConnection();
    });
    activeVpnQuickUpdate();
    return {
      state: activeVpnState,
      dispose() {
        if (activeVpnQuickPanel === panel) {
          activeVpnQuickPanel = null;
          activeVpnQuickUpdate = null;
        }
      }
    };
  }

  const api = { parseCsvLine, parseServerDirectory, rankServers, loadServers, isVpnSessionActive, hasMacTunnelblickBridge, loadVpnDiagnostics, saveVpnDiagnostic, formatBytes, detectImportedProfileType, normaliseManagementEvent, loadLastRelay, saveLastRelay, renderQuickIsland, mountQuickIsland, mount };
  if (root) root.LifeLinkNetwork = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof window !== 'undefined' ? window : globalThis);
