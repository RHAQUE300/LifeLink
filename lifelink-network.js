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
  const VPN_SESSION_HISTORY_STORAGE_KEY = 'lifelink.vpn.sessions.v1';
  const VPN_ACTIVE_SESSION_STORAGE_KEY = 'lifelink.vpn.activeSession.v1';
  const VPN_PREFERENCES_STORAGE_KEY = 'lifelink.vpn.preferences.v1';
  const MAX_MANAGEMENT_EVENTS = 100;
  let activeVpnQuickPanel = null;
  let activeVpnQuickUpdate = null;
  let activeVpnManualPanel = null;
  let activeVpnControls = null;

  function formatDuration(milliseconds) {
    const totalSeconds = Math.max(0, Math.floor(Number(milliseconds) / 1000));
    const hours = Math.floor(totalSeconds / 3600);
    const minutes = Math.floor((totalSeconds % 3600) / 60);
    const seconds = totalSeconds % 60;
    return [hours, minutes, seconds].map(value => String(value).padStart(2, '0')).join(':');
  }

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

  function loadVpnSessionHistory(target) {
    try {
      const parsed = JSON.parse(target.localStorage.getItem(VPN_SESSION_HISTORY_STORAGE_KEY) || '[]');
      return Array.isArray(parsed) ? parsed.filter(item => item && typeof item.startedAt === 'string').slice(-10) : [];
    } catch { return []; }
  }

  function saveVpnSessionHistory(target, entry) {
    const history = loadVpnSessionHistory(target);
    history.push(entry);
    const retained = history.slice(-10);
    try { target.localStorage.setItem(VPN_SESSION_HISTORY_STORAGE_KEY, JSON.stringify(retained)); } catch {}
    return retained;
  }

  function loadVpnPreferences(target) {
    try {
      const parsed = JSON.parse(target.localStorage.getItem(VPN_PREFERENCES_STORAGE_KEY) || '{}');
      return {
        protocolPreference: ['auto', 'sstp', 'l2tp'].includes(String(parsed.protocolPreference)) ? String(parsed.protocolPreference) : 'auto',
        maxRetries: [1, 2, 3, 5].includes(Number(parsed.maxRetries)) ? Number(parsed.maxRetries) : 3
      };
    } catch { return { protocolPreference: 'auto', maxRetries: 3 }; }
  }

  function saveVpnPreferences(target, state) {
    const safe = {
      protocolPreference: ['auto', 'sstp', 'l2tp'].includes(String(state.protocolPreference)) ? String(state.protocolPreference) : 'auto',
      maxRetries: [1, 2, 3, 5].includes(Number(state.maxRetries)) ? Number(state.maxRetries) : 3
    };
    try { target.localStorage.setItem(VPN_PREFERENCES_STORAGE_KEY, JSON.stringify(safe)); } catch {}
    return safe;
  }

  function loadActiveVpnSession(target) {
    try {
      const item = JSON.parse(target.localStorage.getItem(VPN_ACTIVE_SESSION_STORAGE_KEY) || 'null');
      if (!item || typeof item.startedAt !== 'string') return null;
      return item;
    } catch { return null; }
  }

  function saveActiveVpnSession(target, session) {
    try {
      if (session) target.localStorage.setItem(VPN_ACTIVE_SESSION_STORAGE_KEY, JSON.stringify(session));
      else target.localStorage.removeItem(VPN_ACTIVE_SESSION_STORAGE_KEY);
    } catch {}
  }

  if (root && root.addEventListener && !root.__lifeLinkVpnTelemetryListener) {
    root.__lifeLinkVpnTelemetryListener = event => {
      if (!activeVpnState || !event.detail) return;
      const item = normaliseManagementEvent(event.detail);
      if (!item || activeVpnState.managementEvents.some(existing => existing.sequence === item.sequence)) return;
      activeVpnState.managementEvents.push(item);
      activeVpnState.managementEvents.sort((left, right) => left.sequence - right.sequence);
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
      if (next === 'connected') {
        const suppliedStart = Date.parse(String(event.detail.connectedSinceUtc || ''));
        if (Number.isFinite(suppliedStart)) activeVpnState.connectedSinceUtc = suppliedStart;
        else if (previous !== 'connected' || !activeVpnState.connectedSinceUtc) activeVpnState.connectedSinceUtc = Date.now();
        if (!activeVpnState.activeSession) {
          const relay = activeVpnState.servers.find(server => server.id === activeVpnState.selectedId);
          activeVpnState.activeSession = {
            startedAt: new Date(activeVpnState.connectedSinceUtc).toISOString(),
            connectedAt: new Date(activeVpnState.connectedSinceUtc).toISOString(),
            relay: relay ? relay.country + ' · ' + relay.ip : (activeVpnState.activeProfileName || activeVpnState.lastRelay?.label || 'LifeLink VPN'),
            protocol: activeVpnState.protocolPreference || 'auto',
            mode: activeVpnState.mode || 'automatic'
          };
        } else if (!activeVpnState.activeSession.connectedAt) {
          activeVpnState.activeSession.connectedAt = new Date(activeVpnState.connectedSinceUtc).toISOString();
        }
        saveActiveVpnSession(root, activeVpnState.activeSession);
      } else if (next === 'disconnected' || next === 'error') {
        activeVpnState.connectedSinceUtc = null;
        if (activeVpnState.activeSession) {
          const endedAt = new Date().toISOString();
          const connectedAt = Date.parse(String(activeVpnState.activeSession.connectedAt || ''));
          const startedAt = Date.parse(String(activeVpnState.activeSession.startedAt || endedAt));
          const durationMs = Number.isFinite(connectedAt) ? Math.max(0, Date.parse(endedAt) - connectedAt) : 0;
          activeVpnState.sessionHistory = saveVpnSessionHistory(root, {
            ...activeVpnState.activeSession,
            endedAt,
            durationMs,
            result: next === 'disconnected' ? (previous === 'connected' ? 'disconnected' : 'cancelled') : (previous === 'connected' ? 'interrupted' : 'failed'),
            message: activeVpnState.connectionMessage
          });
          activeVpnState.activeSession = null;
          saveActiveVpnSession(root, null);
        }
      }
      if (['error', 'disconnected'].includes(next) &&
          ['connecting', 'connected'].includes(previous)) {
        const failedRelay = activeVpnState.servers.find(server => server.id === activeVpnState.selectedId);
        activeVpnState.diagnosticHistory = saveVpnDiagnostic(root, {
          timestamp: new Date().toISOString(),
          status: next,
          relay: failedRelay ? failedRelay.country + ' · ' + failedRelay.ip :
            (activeVpnState.activeProfileName ? activeVpnState.activeProfileName + ' · imported LifeLink native VPN profile' :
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
          !/administrator approval|not installed|invalid vpn|vpn profile|profile rejected|unsupported|platform only|could not send|process may still be active|could not confirm shutdown|could not confirm teardown|automatic protocol fallback was stopped|control channel|session is already running|firewall|kill-switch|off-tunnel traffic protection/i.test(activeVpnState.connectionMessage)) {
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
      const rawHostName = String(record.HostName || '').trim();
      const hostName = rawHostName.includes('.') ? rawHostName : rawHostName + '.opengw.net';
      if (!/^(?:\d{1,3}\.){3}\d{1,3}$/.test(ip) || !isPublicIpv4(ip)) continue;
      if (!/^[a-z0-9-]+\.opengw\.net$/i.test(hostName)) continue;
      const octets = ip.split('.').map(Number);
      if (octets.some(part => part > 255)) continue;
      rows.push({
        id: ip,
        ip,
        hostName,
        country: String(record.CountryLong || 'Unknown'),
        countryCode: String(record.CountryShort || '').toUpperCase(),
        pingMs: Number(record.Ping) > 0 ? Number(record.Ping) : null,
        speedMbps: Number(record.Speed) > 0 ? Number(record.Speed) / 1000000 : null,
        sessions: Number(record.NumVpnSessions) || 0,
        score: Number(record.Score) || 0,
        host: hostName, protocol: 'auto',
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

  function hasNativeMacVpnBridge() { return false; }

  function render(panel, state) {
    const sessionActive = isVpnSessionActive(state.connectionStatus);
    const servers = state.servers;
    const countries = [...new Set(servers.map(server => server.country))].sort((a, b) => a.localeCompare(b));
    const selectedCountry = state.country;
    const visible = selectedCountry === 'all' ? servers : servers.filter(server => server.country === selectedCountry);
    const selected = servers.find(server => server.id === state.selectedId) || null;
    const latestDiagnostic = state.diagnosticHistory && state.diagnosticHistory[state.diagnosticHistory.length - 1];
    const managementEvents = (state.managementEvents || []).slice(-50);
    const managementState = state.managementState || 'Waiting for LifeLink native VPN';
    const diagnosticHtml = latestDiagnostic
      ? '<details open style="margin-top:12px;padding:12px;border:1px solid var(--gb);border-radius:12px;background:rgba(180,60,40,.06)">' +
        '<summary style="cursor:pointer;font-weight:600">Last VPN failure · saved across refreshes</summary>' +
        '<p class="sub" style="margin:8px 0 4px">' + escapeHtml(latestDiagnostic.timestamp) + ' · ' + escapeHtml(latestDiagnostic.relay) + ' · ' + escapeHtml(latestDiagnostic.status) + '</p>' +
        '<pre style="white-space:pre-wrap;overflow-wrap:anywhere;max-height:260px;overflow:auto;font:12px/1.5 monospace;margin:6px 0">' + escapeHtml(latestDiagnostic.message) + '</pre>' +
        '<button type="button" class="btn" data-vpn-action="copy-diagnostics">Copy saved VPN diagnostics</button></details>'
      : '';
    const liveEventsHtml = managementEvents.length
      ? '<div style="display:grid;gap:6px;margin-top:8px">' + managementEvents.slice(-20).reverse().map(item =>
          '<div style="padding:8px 10px;border:1px solid var(--gb);border-radius:9px"><small style="color:var(--mut)">' +
          escapeHtml(item.timestampUtc) + ' · ' + escapeHtml(item.kind) + (item.state ? ' · ' + escapeHtml(item.state) : '') +
          '</small><div style="overflow-wrap:anywhere">' + escapeHtml(item.message || item.state || 'VPN event') + '</div></div>').join('') + '</div>'
      : '<p class="sub">Activity will appear here as LifeLink reports connection, route and tunnel state changes.</p>';
    const activityHtml = '<details style="margin-top:12px;padding:12px;border:1px solid var(--gb);border-radius:12px">' +
      '<summary style="cursor:pointer;font-weight:600">VPN activity · ' + managementEvents.length + ' events · ' + escapeHtml(managementState) + '</summary>' +
      liveEventsHtml + '<button type="button" class="btn" data-vpn-action="copy-live-log" style="margin-top:8px">Copy activity log</button></details>';
    const history = (state.sessionHistory || []).slice(-5).reverse();
    const historyHtml = '<details style="margin-top:12px;padding:12px;border:1px solid var(--gb);border-radius:12px">' +
      '<summary style="cursor:pointer;font-weight:600">Connection history · ' + (state.sessionHistory || []).length + ' saved sessions</summary>' +
      (history.length ? '<div style="display:grid;gap:8px;margin-top:10px">' + history.map(item =>
        '<div style="padding:8px 10px;border:1px solid var(--gb);border-radius:9px"><b>' + escapeHtml(item.relay || 'VPN relay') +
        '</b><div class="sub">' + escapeHtml(item.startedAt || '') + ' · ' + escapeHtml(item.result || 'unknown') +
        ' · ' + formatDuration(Number(item.durationMs) || 0) + '</div>' +
        (item.message ? '<small>' + escapeHtml(item.message) + '</small>' : '') + '</div>').join('') + '</div>' :
        '<p class="sub">Completed VPN sessions will be saved here on this device.</p>') + '</details>';
    const advancedHtml = '<details style="margin-top:12px;padding:12px;border:1px solid var(--gb);border-radius:12px">' +
      '<summary style="cursor:pointer;font-weight:600">Advanced connection settings</summary>' +
      '<div class="row" style="gap:10px;flex-wrap:wrap;margin-top:10px">' +
      '<label for="lifelink-vpn-protocol" style="font-size:12px;font-weight:600">Protocol preference</label>' +
      '<select id="lifelink-vpn-protocol" data-vpn-action="protocol" ' + (sessionActive ? 'disabled ' : '') + '>' +
      '<option value="auto"' + (state.protocolPreference === 'auto' ? ' selected' : '') + '>Automatic (SSTP / L2TP-IPsec)</option>' +
      '<option value="sstp"' + (state.protocolPreference === 'sstp' ? ' selected' : '') + '>SSTP only</option>' +
      '<option value="l2tp"' + (state.protocolPreference === 'l2tp' ? ' selected' : '') + '>L2TP/IPsec only</option></select>' +
      '<label for="lifelink-vpn-retries" style="font-size:12px;font-weight:600">Automatic failover attempts</label>' +
      '<select id="lifelink-vpn-retries" data-vpn-action="retries" ' + (sessionActive ? 'disabled ' : '') + '>' +
      [1,2,3,5].map(value => '<option value="' + value + '"' + (Number(state.maxRetries) === value ? ' selected' : '') + '>' + value + '</option>').join('') +
      '</select></div><p class="sub" style="margin:8px 0 0">WireGuard profiles are imported separately. Unsupported protocols are never silently converted or selected.</p></details>';
    const securityState = state.connectionStatus === 'connected' ? 'Verified active for this tunnel on wired and wireless interfaces.' :
      state.connectionStatus === 'connecting' ? 'Being installed and verified before the tunnel is reported connected.' :
      state.connectionStatus === 'disconnecting' ? 'Teardown is in progress; the firewall lock remains until shutdown is confirmed.' :
      state.connectionStatus === 'error' ? 'Needs attention. A fail-closed firewall lock may still be active; use Disconnect to recover.' :
      'Not active because no VPN tunnel is connected.';
    const securityHtml = '<details style="margin-top:12px;padding:12px;border:1px solid var(--gb);border-radius:12px">' +
      '<summary style="cursor:pointer;font-weight:600">Security and kill-switch coverage</summary>' +
      '<p class="sub"><b>Current status:</b> ' + escapeHtml(securityState) + '</p>' +
      '<p class="sub">When connected, LifeLink verifies the Windows firewall policy and tunnel route before reporting success. The current policy blocks public IPv4 traffic except the selected VPN relay, off-tunnel IPv6, and common DNS, DoT, DoH, DoQ and local name-resolution ports on wired and wireless interfaces.</p>' +
      '<p class="sub">Important limitation: other adapter classes, custom DNS transports and every possible leak path have not been independently verified. This is not yet an independently audited privacy VPN; do not rely on it for sensitive traffic until live packet-level testing is complete.</p></details>';
    const nativeBridge = root && root.chrome && root.chrome.webview || null;
    const connectDisabled = !nativeBridge || !selected ||
      ['disconnecting'].includes(state.connectionStatus);
    const connectLabel = (state.connectionStatus === 'connected' || state.connectionStatus === 'connecting' || state.connectionStatus === 'error' ? 'Disconnect VPN' : state.connectionStatus === 'disconnecting' ? 'Disconnecting…' : 'Connect' + (selected ? ' to ' + escapeHtml(selected.country) : ''));
    panel.innerHTML = [
      '<section class="glass card" style="grid-column:1/-1;padding:20px">',
      '<div class="row" style="justify-content:space-between;gap:12px;flex-wrap:wrap;border:0;padding-top:0">',
      '<div><h2 style="margin:0">LifeLink VPN</h2><p class="sub" style="margin:4px 0 0">Free public relays plus imported WireGuard profiles · LifeLink-managed native Windows connectors</p></div>',
      '<span class="tag low">SSTP + L2TP/IPsec · WireGuard import</span></div>',
      '<div class="row" style="gap:8px;flex-wrap:wrap"><button type="button" class="btn pri" data-vpn-action="automatic" ' + (sessionActive ? 'disabled ' : '') + 'aria-pressed="' + String(state.mode === 'automatic') + '">⚡ Automatic</button><button type="button" class="btn" data-vpn-action="manual" ' + (sessionActive ? 'disabled ' : '') + 'aria-pressed="' + String(state.mode === 'manual') + '">🌐 Manual selection</button><button type="button" class="btn" data-vpn-action="refresh">↻ Refresh free servers</button><button type="button" class="btn" data-vpn-action="import-wireguard" ' + (sessionActive ? 'disabled ' : '') + '>Import WireGuard .conf</button></div>',
      '<p class="sub" style="margin:8px 0 12px">' + escapeHtml(state.status) + '</p>',
      '<div class="row" style="gap:10px;flex-wrap:wrap"><label for="lifelink-vpn-country" style="font-size:12px;font-weight:600">Free country</label><select id="lifelink-vpn-country" data-vpn-action="country" ' + (sessionActive ? 'disabled ' : '') + 'style="max-width:260px"><option value="all">All free locations</option>' + countries.map(country => '<option value="' + escapeHtml(country) + '"' + (country === selectedCountry ? ' selected' : '') + '>' + escapeHtml(country) + '</option>').join('') + '</select><span class="tag">' + visible.length + ' available</span></div>',
      '<div style="display:grid;gap:8px;margin-top:14px">',
      visible.slice(0, 40).map(server => '<button type="button" ' + (['connected','connecting','disconnecting'].includes(state.connectionStatus) ? 'disabled ' : '') + 'class="glass" data-vpn-server="' + escapeHtml(server.id) + '" aria-pressed="' + String(state.selectedId === server.id) + '" style="display:flex;align-items:center;gap:12px;text-align:left;padding:12px;border-radius:14px;cursor:pointer;border:1px solid ' + (state.selectedId === server.id ? 'var(--ac)' : 'var(--gb)') + ';background:rgba(255,255,255,.42)"><span style="font-size:20px">🌐</span><span style="flex:1;min-width:0"><b>' + escapeHtml(server.country) + '</b><small style="display:block;color:var(--mut)">' + escapeHtml(server.hostName) + ' · ' + escapeHtml(server.ip) + '</small></span><span style="text-align:right;font-size:11px;color:var(--mut)">' + (server.pingMs == null ? 'Ping n/a' : server.pingMs + ' ms') + '<br>' + (server.speedMbps == null ? 'Speed n/a' : server.speedMbps.toFixed(1) + ' Mbps') + '</span></button>').join(''),
      '</div>',
      servers.length ? '' : '<p class="sub">No free VPN servers were returned. Refresh to try again.</p>',
      '<div class="row" style="border-top:1px solid var(--gb);margin-top:14px;padding-top:14px;gap:8px;flex-wrap:wrap"><button type="button" class="btn pri" data-vpn-action="connect" ' + (connectDisabled ? 'disabled' : '') + '>' + connectLabel + '</button><span class="sub" style="margin:0">' + escapeHtml(state.connectionMessage) + '</span></div>',
      diagnosticHtml,
      activityHtml,
      historyHtml,
      advancedHtml,
      securityHtml,
      '<p class="sub" style="font-size:11px;margin:12px 0 0">These are volunteer-operated public relays, not audited commercial VPN servers. Availability and privacy practices vary. Do not use unknown relays for sensitive accounts. LifeLink never substitutes paid servers or paid trials.</p>',
      '</section>'
    ].join('');
  }

  function mount(panel) {
    const preferences = loadVpnPreferences(root);
    const state = activeVpnState || { mode: 'automatic', country: 'all', servers: [], selectedId: '', status: 'Searching the free VPN directory…', loading: false, connectionStatus: 'disconnected', connectionMessage: 'Checking native VPN engine…', connectedSinceUtc: null, bytesReceived: 0, bytesSent: 0, protocolPreference: preferences.protocolPreference, maxRetries: preferences.maxRetries, managementEvents: [], managementState: 'Waiting for LifeLink native VPN', sessionHistory: loadVpnSessionHistory(root), activeSession: loadActiveVpnSession(root), failedServerIds: [], retryCount: 0, diagnosticHistory: loadVpnDiagnostics(root), lastRelay: loadLastRelay(root) };
    activeVpnState = state;
    activeVpnManualPanel = panel;
    const update = () => {
      if (activeVpnManualPanel) render(activeVpnManualPanel, state);
      if (activeVpnQuickUpdate) activeVpnQuickUpdate();
    };
    activeVpnUpdate = update;
    const nativeBridge = root && root.chrome && root.chrome.webview || null;
    const startServer = chosen => {
      if (!chosen || !nativeBridge || typeof nativeBridge.postMessage !== 'function') return;
      cancelPendingFailover();
      connectionAttempt += 1;
      state.selectedId = chosen.id;
      state.activeProfileName = '';
      state.lastRelay = saveLastRelay(root, { id: chosen.id, label: chosen.country + ' · ' + chosen.ip, kind: 'relay' });
      state.managementEvents = [];
      state.managementState = 'Starting LifeLink native VPN';
      state.bytesReceived = 0;
      state.bytesSent = 0;
      state.connectionStatus = 'connecting';
      state.connectedSinceUtc = null;
      state.activeSession = { startedAt: new Date().toISOString(), connectedAt: null, relay: chosen.country + ' · ' + chosen.ip, protocol: state.protocolPreference || 'auto', mode: state.mode || 'automatic' };
      saveActiveVpnSession(root, state.activeSession);
      state.connectionMessage = 'Connecting to the free ' + chosen.country + ' relay using LifeLink adaptive native VPN protocols…';
      update();
      try {
        nativeBridge.postMessage({ type: 'lifelink.vpn.connect', host: chosen.host || chosen.hostName || chosen.ip, ip: chosen.ip, protocol: state.protocolPreference || 'auto', country: chosen.country });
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
      if (state.mode !== 'automatic' || state.retryCount >= state.maxRetries) {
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
      state.connectionMessage = 'The previous free relay failed. Its full error is saved below; trying another free relay in 8 seconds (' + state.retryCount + '/' + state.maxRetries + ')…';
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
          ? 'Found ' + state.servers.length + ' public relay candidate(s). LifeLink will verify each relay’s advertised protocol before connecting.' + (isVpnSessionActive(state.connectionStatus) ? ' Current VPN session was left untouched.' : ' Best available candidate is highlighted.')
          : 'No public relay candidates are currently listed.';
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
        state.connectionMessage = 'No compatible free relay is currently available. Refresh the directory and try again.';
        update();
        return false;
      }
      state.selectedId = chosen.id;
      startServer(chosen);
      return true;
    };
    const toggleConnection = async () => {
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
            state.status = 'Live LifeLink native VPN management events copied to the clipboard.';
            update();
          }).catch(() => {
            state.status = 'Clipboard access was denied. The live LifeLink native VPN console remains visible.';
            update();
          });
        } else {
          state.status = 'Clipboard access is unavailable. The live LifeLink native VPN console remains visible.';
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
      } else if (action === 'import-wireguard') {
        if (isVpnSessionActive(state.connectionStatus)) return;
        if (!nativeBridge || typeof nativeBridge.postMessage !== 'function') {
          state.connectionMessage = 'WireGuard profile import is available in the installed LifeLink Desktop app.';
          update();
          return;
        }
        state.status = 'Choose a WireGuard .conf profile. Its private key remains on this device.';
        update();
        try {
          nativeBridge.postMessage({ type: 'lifelink.vpn.importWireGuard' });
        } catch (error) {
          state.connectionMessage = 'LifeLink could not open the native WireGuard import dialog: ' + String(error && error.message || error);
          update();
        }
      } else if (action === 'connect') {
        if (!nativeBridge || typeof nativeBridge.postMessage !== 'function') {
          state.connectionMessage = 'The native VPN hand-off is available in the installed LifeLink Desktop app.';
          update();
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
    panel.addEventListener('change', event => {
      if (isVpnSessionActive(state.connectionStatus)) return;
      if (event.target.matches('[data-vpn-action="country"]')) {
        state.country = event.target.value;
        const first = state.servers.find(server => state.country === 'all' || server.country === state.country);
        if (first) state.selectedId = first.id;
        update();
        return;
      }
      if (event.target.matches('[data-vpn-action="protocol"]')) {
        const value = String(event.target.value || 'auto').toLowerCase();
        state.protocolPreference = ['auto', 'sstp', 'l2tp'].includes(value) ? value : 'auto';
        saveVpnPreferences(root, state);
        update();
        return;
      }
      if (event.target.matches('[data-vpn-action="retries"]')) {
        const value = Number(event.target.value);
        state.maxRetries = [1, 2, 3, 5].includes(value) ? value : 3;
        saveVpnPreferences(root, state);
        update();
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
    const statusText = connected ? 'Connected' : status === 'connecting' ? 'Connecting…' :
      status === 'disconnecting' ? 'Disconnecting…' : status === 'error' ? 'Connection needs attention' : 'Not connected';
    const actionText = connected || status === 'error' ? 'Disconnect LifeLink VPN' :
      status === 'connecting' || status === 'disconnecting' ? 'Connection in progress' : 'Connect automatically';
    const locationText = selected ? escapeHtml(selected.country + ' · ' + selected.ip) :
      (state.lastRelay && state.lastRelay.label ? escapeHtml(state.lastRelay.label) :
        (state.loading ? 'Finding a suitable free relay…' : 'Automatic · best available free relay'));
    const durationMs = connected && Number.isFinite(Number(state.connectedSinceUtc))
      ? Math.max(0, Date.now() - Number(state.connectedSinceUtc)) : null;
    panel.innerHTML = '<div class="ll-vpn-quick">' +
      '<button type="button" class="ll-vpn-power' + (connected ? ' is-connected' : '') + (status === 'connecting' ? ' is-connecting' : '') + '" data-vpn-quick-action="power" aria-label="' + escapeHtml(actionText) + '" title="' + escapeHtml(actionText) + '"' +
        (status === 'connecting' || status === 'disconnecting' || (state.loading && !state.servers.length) ? ' disabled' : '') + '>' +
        '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M12 2v10"/><path d="M6.2 5.8a8 8 0 1 0 11.6 0"/></svg></button>' +
      '<div class="ll-vpn-quick-copy"><div class="ll-vpn-quick-status"><span class="ll-vpn-quick-dot' + (connected ? ' is-connected' : status === 'connecting' ? ' is-connecting' : '') + '"></span><strong>' + escapeHtml(statusText) + '</strong></div>' +
      '<div class="ll-vpn-quick-meta">' + locationText + '</div>' +
      '<p class="sub">' + escapeHtml(state.connectionMessage || state.status || 'LifeLink VPN is ready.') + '</p>' +
      (connected ? '<p class="sub" role="note" style="margin:6px 0 0;color:var(--mut)">Limited protection: public IPv4, off-tunnel IPv6 and common DNS ports are blocked on wired/Wi-Fi only; other adapters and full DNS leak protection are not verified.</p>' : '') +
      (connected && durationMs !== null ? '<div class="ll-vpn-quick-meta">Connected for ' + escapeHtml(formatDuration(durationMs)) + '</div>' : '') +
      (connected ? '<div class="ll-vpn-quick-meta">↓ ' + escapeHtml(formatBytes(state.bytesReceived)) + ' · ↑ ' + escapeHtml(formatBytes(state.bytesSent)) + '</div>' : '') +
      '</div>' +
      '</div>';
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

  const api = { parseCsvLine, parseServerDirectory, rankServers, loadServers, isVpnSessionActive, hasNativeMacVpnBridge, loadVpnDiagnostics, saveVpnDiagnostic, formatBytes, formatDuration, normaliseManagementEvent, loadLastRelay, saveLastRelay, loadVpnSessionHistory, saveVpnSessionHistory, loadActiveVpnSession, saveActiveVpnSession, loadVpnPreferences, saveVpnPreferences, render, renderQuickIsland, mountQuickIsland, mount };
  if (root) root.LifeLinkNetwork = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof window !== 'undefined' ? window : globalThis);
