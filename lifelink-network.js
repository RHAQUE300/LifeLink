(function (root) {
  'use strict';

  let activeVpnState = null;
  let activeVpnUpdate = null;
  const VPN_DIAGNOSTICS_STORAGE_KEY = 'lifelink.vpn.diagnostics.v1';
  const VPN_LAST_PROFILE_STORAGE_KEY = 'lifelink.vpn.lastProfile.v1';
  const VPN_SESSION_HISTORY_STORAGE_KEY = 'lifelink.vpn.sessions.v1';
  const VPN_ACTIVE_SESSION_STORAGE_KEY = 'lifelink.vpn.activeSession.v1';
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

  function loadLastProfileName(target) {
    try {
      const value = target.localStorage.getItem(VPN_LAST_PROFILE_STORAGE_KEY);
      return typeof value === 'string' && value.trim() ? value.slice(0, 180) : '';
    } catch { return ''; }
  }

  function saveLastProfileName(target, name) {
    const trimmed = String(name || '').trim();
    const safe = (trimmed || 'WireGuard profile').slice(0, 180);
    try { target.localStorage.setItem(VPN_LAST_PROFILE_STORAGE_KEY, safe); } catch {}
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

  function loadActiveVpnSession(target) {
    try {
      const item = JSON.parse(target.localStorage.getItem(VPN_ACTIVE_SESSION_STORAGE_KEY) || 'null');
      return item && typeof item.startedAt === 'string' ? item : null;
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
      if (event.detail.profileName) {
        activeVpnState.activeProfileName = String(event.detail.profileName).slice(0, 180);
        activeVpnState.lastProfileName = saveLastProfileName(root, activeVpnState.activeProfileName);
      }

      if (next === 'connecting') {
        activeVpnState.connectedSinceUtc = null;
        if (!activeVpnState.activeSession) {
          activeVpnState.activeSession = {
            startedAt: new Date().toISOString(),
            connectedAt: null,
            profile: activeVpnState.activeProfileName || activeVpnState.lastProfileName || 'WireGuard profile',
            protocol: 'WireGuard'
          };
          saveActiveVpnSession(root, activeVpnState.activeSession);
        }
      } else if (next === 'connected') {
        const suppliedStart = Date.parse(String(event.detail.connectedSinceUtc || ''));
        if (Number.isFinite(suppliedStart)) activeVpnState.connectedSinceUtc = suppliedStart;
        else if (previous !== 'connected' || !activeVpnState.connectedSinceUtc) activeVpnState.connectedSinceUtc = Date.now();
        if (!activeVpnState.activeSession) {
          activeVpnState.activeSession = {
            startedAt: new Date(activeVpnState.connectedSinceUtc).toISOString(),
            connectedAt: new Date(activeVpnState.connectedSinceUtc).toISOString(),
            profile: activeVpnState.activeProfileName || activeVpnState.lastProfileName || 'WireGuard profile',
            protocol: 'WireGuard'
          };
        } else if (!activeVpnState.activeSession.connectedAt) {
          activeVpnState.activeSession.connectedAt = new Date(activeVpnState.connectedSinceUtc).toISOString();
        }
        saveActiveVpnSession(root, activeVpnState.activeSession);
      } else if (next === 'disconnected' || next === 'error') {
        activeVpnState.connectedSinceUtc = null;
        if (['error', 'disconnected'].includes(next) &&
            ['connecting', 'connected'].includes(previous)) {
          activeVpnState.diagnosticHistory = saveVpnDiagnostic(root, {
            timestamp: new Date().toISOString(),
            status: next,
            relay: activeVpnState.activeProfileName || activeVpnState.lastProfileName || 'WireGuard profile',
            message: activeVpnState.connectionMessage
          });
        }
        if (activeVpnState.activeSession) {
          const endedAt = new Date().toISOString();
          const connectedAt = Date.parse(String(activeVpnState.activeSession.connectedAt || ''));
          const durationMs = Number.isFinite(connectedAt) ? Math.max(0, Date.parse(endedAt) - connectedAt) : 0;
          activeVpnState.sessionHistory = saveVpnSessionHistory(root, {
            ...activeVpnState.activeSession,
            endedAt,
            durationMs,
            result: next === 'disconnected' ? (previous === 'connected' ? 'disconnected' : 'cancelled') :
              (previous === 'connected' ? 'interrupted' : 'failed'),
            message: activeVpnState.connectionMessage
          });
          activeVpnState.activeSession = null;
          saveActiveVpnSession(root, null);
        }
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
            connected: message.connected === true,
            connectedSinceUtc: message.connectedSinceUtc || null,
            profileName: message.profileName || ''
          }
        }));
      } else if (message.type === 'lifelink.vpnTelemetry') {
        root.dispatchEvent(new root.CustomEvent('lifelink.vpnTelemetry', { detail: message }));
      }
    };
    root.chrome.webview.addEventListener('message', root.__lifeLinkNativeVpnMessageListener);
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
    const profileName = state.activeProfileName || state.lastProfileName || 'No provider profile imported';
    const latestDiagnostic = state.diagnosticHistory && state.diagnosticHistory[state.diagnosticHistory.length - 1];
    const diagnosticHtml = latestDiagnostic
      ? '<details open style="margin-top:12px;padding:12px;border:1px solid var(--gb);border-radius:12px;background:rgba(180,60,40,.06)">' +
        '<summary style="cursor:pointer;font-weight:600">Last VPN failure · saved across refreshes</summary>' +
        '<p class="sub" style="margin:8px 0 4px">' + escapeHtml(latestDiagnostic.timestamp) + ' · ' + escapeHtml(latestDiagnostic.relay) + ' · ' + escapeHtml(latestDiagnostic.status) + '</p>' +
        '<pre style="white-space:pre-wrap;overflow-wrap:anywhere;max-height:260px;overflow:auto;font:12px/1.5 monospace;margin:6px 0">' + escapeHtml(latestDiagnostic.message) + '</pre>' +
        '<button type="button" class="btn" data-vpn-action="copy-diagnostics">Copy saved VPN diagnostics</button></details>'
      : '';
    const events = state.managementEvents || [];
    const liveEventsHtml = events.length
      ? '<div style="display:grid;gap:6px;margin-top:8px">' + events.slice(-20).reverse().map(item => {
          const traffic = item.kind === 'bytecount'
            ? '↓ ' + formatBytes(item.bytesReceived || 0) + ' · ↑ ' + formatBytes(item.bytesSent || 0)
            : (item.message || item.state || 'VPN event');
          return '<div style="padding:8px 10px;border:1px solid var(--gb);border-radius:9px"><small style="color:var(--mut)">' +
            escapeHtml(item.timestampUtc) + ' · ' + escapeHtml(item.kind) +
            (item.state ? ' · ' + escapeHtml(item.state) : '') +
            '</small><div style="overflow-wrap:anywhere">' + escapeHtml(traffic) + '</div></div>';
        }).join('') + '</div>'
      : '<p class="sub">Native WireGuard service and traffic events will appear here while the workspace is open.</p>';
    const activityHtml = '<details style="margin-top:12px;padding:12px;border:1px solid var(--gb);border-radius:12px">' +
      '<summary style="cursor:pointer;font-weight:600">Live VPN activity · ' + events.length + ' events · ' + escapeHtml(state.managementState || 'Waiting for WireGuard') + '</summary>' +
      liveEventsHtml + '<button type="button" class="btn" data-vpn-action="copy-live-log" style="margin-top:8px">Copy activity log</button></details>';
    const history = (state.sessionHistory || []).slice(-5).reverse();
    const historyHtml = '<details style="margin-top:12px;padding:12px;border:1px solid var(--gb);border-radius:12px">' +
      '<summary style="cursor:pointer;font-weight:600">Connection history · ' + (state.sessionHistory || []).length + ' saved sessions</summary>' +
      (history.length ? '<div style="display:grid;gap:8px;margin-top:10px">' + history.map(item =>
        '<div style="padding:8px 10px;border:1px solid var(--gb);border-radius:9px"><b>' + escapeHtml(item.profile || 'WireGuard profile') +
        '</b><div class="sub">' + escapeHtml(item.startedAt || '') + ' · ' + escapeHtml(item.result || 'unknown') +
        ' · ' + formatDuration(Number(item.durationMs) || 0) + '</div>' +
        (item.message ? '<small>' + escapeHtml(item.message) + '</small>' : '') + '</div>').join('') + '</div>' :
        '<p class="sub">Completed WireGuard sessions are saved locally on this device. No private keys or profile contents are stored in history.</p>') + '</details>';
    const securityState = state.connectionStatus === 'connected' ? 'Verified active for this tunnel on wired and wireless interfaces.' :
      state.connectionStatus === 'connecting' ? 'Being installed and verified before the tunnel is reported connected.' :
      state.connectionStatus === 'disconnecting' ? 'Teardown is in progress; the firewall lock remains until shutdown is confirmed.' :
      state.connectionStatus === 'error' ? 'Needs attention. A fail-closed firewall lock may still be active; use Disconnect to recover.' :
      'Not active because no VPN tunnel is connected.';
    const securityHtml = '<details style="margin-top:12px;padding:12px;border:1px solid var(--gb);border-radius:12px">' +
      '<summary style="cursor:pointer;font-weight:600">Security and kill-switch coverage</summary>' +
      '<p class="sub"><b>Current status:</b> ' + escapeHtml(securityState) + '</p>' +
      '<p class="sub">When connected, LifeLink verifies the Windows firewall policy and full-tunnel route. The current policy blocks public IPv4 traffic except the selected WireGuard endpoint, off-tunnel IPv6, and common DNS, DoT, DoH, DoQ and local name-resolution ports on wired and wireless interfaces.</p>' +
      '<p class="sub">Important limitation: other adapter classes, custom DNS transports and every possible leak path have not been independently verified. This is not an independently audited privacy VPN; do not rely on it for sensitive traffic until live packet-level testing is complete.</p></details>';
    const advancedHtml = '<details style="margin-top:12px;padding:12px;border:1px solid var(--gb);border-radius:12px">' +
      '<summary style="cursor:pointer;font-weight:600">Advanced WireGuard configuration</summary>' +
      '<p class="sub">LifeLink uses the official WireGuard for Windows installation and tunnel service. The official GUI is not launched by LifeLink; connection state and controls stay in the LifeLink interface. Portable copies require the official WireGuard installation to be present before connecting.</p>' +
      '<p class="sub">Provider profiles supply the peer endpoint, keys, DNS and keepalive settings. LifeLink validates the profile locally, pins the public endpoint for the firewall exception, and requires a full-tunnel route. Split-tunnel profiles and multi-peer configurations are not supported by this importer.</p>' +
      '<p class="sub">WireGuard driver installation requires the native LifeLink package matching the Windows OS architecture (x86, x64 or ARM64); an emulated app build cannot install a mismatched kernel driver.</p>' +
      '<p class="sub">The private key is kept on this device. Session history stores only profile name, timestamps, result and diagnostic message—not configuration contents or secrets.</p></details>';
    const primaryAction = ['connected', 'error', 'connecting'].includes(state.connectionStatus)
      ? '<button type="button" class="btn" data-vpn-action="disconnect">' +
        (state.connectionStatus === 'connecting' ? 'Cancel connection' : 'Disconnect LifeLink VPN') + '</button>'
      : state.connectionStatus === 'disconnecting'
        ? '<button type="button" class="btn" disabled>Disconnecting…</button>'
        : '<button type="button" class="btn pri" data-vpn-action="import-wireguard">Import WireGuard profile (.conf)</button>';
    panel.innerHTML = [
      '<section class="glass card" style="grid-column:1/-1;padding:20px">',
      '<div class="row" style="justify-content:space-between;gap:12px;flex-wrap:wrap;border:0;padding-top:0">',
      '<div><h2 style="margin:0">LifeLink VPN</h2><p class="sub" style="margin:4px 0 0">Official WireGuard tunnel service · provider configuration stays on this device</p></div>',
      '<span class="tag low">WireGuard</span></div>',
      '<div class="row" style="gap:8px;flex-wrap:wrap">' + primaryAction + '</div>',
      '<p class="sub" style="margin:8px 0 0">' + (state.connectionStatus === 'connected' ? 'Active profile: ' : 'Last profile: ') + escapeHtml(profileName) + '</p>',
      '<p class="sub" style="margin:14px 0">Import a configuration file supplied by your VPN provider to connect. The installed per-machine LifeLink build installs the official WireGuard MSI on first use, then manages its tunnel service without launching the WireGuard GUI. Portable copies require WireGuard for Windows to be installed separately. LifeLink does not create VPN servers or generate provider credentials.</p>',
      '<div class="row" style="border-top:1px solid var(--gb);margin-top:14px;padding-top:14px;gap:8px;flex-wrap:wrap"><span class="sub" style="margin:0">' + escapeHtml(state.connectionMessage || 'WireGuard profile required.') + '</span></div>',
      activityHtml,
      historyHtml,
      securityHtml,
      advancedHtml,
      diagnosticHtml,
      '<p class="sub" style="font-size:11px;margin:12px 0 0">Requires LifeLink Desktop and administrator approval for the official WireGuard installation and Windows firewall protection. Private keys are not sent to LifeLink servers.</p>',
      '</section>'
    ].join('');
  }

  function mount(panel) {
    const state = activeVpnState || {
      mode: 'wireguard',
      status: 'WireGuard profile import is ready.',
      connectionStatus: 'disconnected',
      connectionMessage: 'Import a provider-issued WireGuard .conf profile to connect.',
      connectedSinceUtc: null,
      bytesReceived: 0,
      bytesSent: 0,
      activeProfileName: '',
      lastProfileName: loadLastProfileName(root),
      managementEvents: [],
      managementState: 'Waiting for the official WireGuard tunnel service',
      sessionHistory: loadVpnSessionHistory(root),
      activeSession: loadActiveVpnSession(root),
      diagnosticHistory: loadVpnDiagnostics(root)
    };
    activeVpnState = state;
    activeVpnManualPanel = panel;
    const update = () => {
      if (activeVpnManualPanel) render(activeVpnManualPanel, state);
      if (activeVpnQuickUpdate) activeVpnQuickUpdate();
    };
    activeVpnUpdate = update;
    const nativeBridge = root && root.chrome && root.chrome.webview || null;
    const importWireGuardProfile = () => {
      if (!nativeBridge || typeof nativeBridge.postMessage !== 'function') {
        state.connectionMessage = 'WireGuard profile import is available in the installed LifeLink Desktop app.';
        update();
        return false;
      }
      if (isVpnSessionActive(state.connectionStatus)) return false;
      state.mode = 'wireguard';
      state.connectionMessage = 'Choose a provider-issued WireGuard .conf file. Its private key remains on this device.';
      update();
      try {
        nativeBridge.postMessage({ type: 'lifelink.vpn.importWireGuard' });
        return true;
      } catch (error) {
        state.connectionStatus = 'error';
        state.connectionMessage = 'LifeLink could not open the WireGuard profile picker: ' + String(error && error.message || error);
        update();
        return false;
      }
    };
    const toggleConnection = () => {
      if (['connected', 'connecting', 'error'].includes(state.connectionStatus)) {
        if (!nativeBridge || typeof nativeBridge.postMessage !== 'function') return false;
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
      return importWireGuardProfile();
    };
    activeVpnControls = { importWireGuardProfile, toggleConnection, state };
    panel.addEventListener('click', event => {
      const button = event.target.closest('[data-vpn-action]');
      if (!button) return;
      const action = button.dataset.vpnAction;
      if (action === 'copy-live-log') {
        const liveText = state.managementEvents.map(item => {
          const traffic = item.kind === 'bytecount'
            ? '↓ ' + formatBytes(item.bytesReceived || 0) + ' · ↑ ' + formatBytes(item.bytesSent || 0)
            : item.message;
          return [item.timestampUtc, item.kind, item.state, traffic].filter(Boolean).join(' · ');
        }).join('\n');
        const clipboard = root.navigator && root.navigator.clipboard;
        if (clipboard && typeof clipboard.writeText === 'function') {
          clipboard.writeText(liveText).then(() => {
            state.connectionMessage = 'Live WireGuard activity copied to the clipboard.';
            update();
          }).catch(() => {
            state.connectionMessage = 'Clipboard access was denied. The live activity console remains visible.';
            update();
          });
        } else {
          state.connectionMessage = 'Clipboard access is unavailable. The live activity console remains visible.';
          update();
        }
      } else if (action === 'copy-diagnostics') {
        const diagnosticText = state.diagnosticHistory.map(item =>
          [item.timestamp, item.status, item.relay, item.message].join(' · ')).join('\n\n');
        const clipboard = root.navigator && root.navigator.clipboard;
        if (clipboard && typeof clipboard.writeText === 'function') {
          clipboard.writeText(diagnosticText).then(() => {
            state.connectionMessage = 'Saved VPN diagnostics copied to the clipboard.';
            update();
          }).catch(() => {
            state.connectionMessage = 'Clipboard access was denied. The saved error remains visible above.';
            update();
          });
        } else {
          state.connectionMessage = 'Clipboard access is unavailable. The saved error remains visible above.';
          update();
        }
      } else if (action === 'import-wireguard') {
        if (!isVpnSessionActive(state.connectionStatus)) importWireGuardProfile();
      } else if (action === 'disconnect') {
        toggleConnection();
      }
    });
    if (nativeBridge && typeof nativeBridge.postMessage === 'function') {
      try { nativeBridge.postMessage({ type: 'lifelink.vpn.getStatus' }); }
      catch (error) {
        state.connectionMessage = 'LifeLink could not query the native VPN engine: ' + String(error && error.message || error);
      }
    } else {
      state.connectionMessage = 'Open LifeLink Desktop to use the device-wide WireGuard service.';
    }
    update();
    return { state };
  }

  function renderQuickIsland(panel, state) {
    if (!panel || !state) return;
    const status = String(state.connectionStatus || 'disconnected');
    const connected = status === 'connected';
    const statusText = connected ? 'WireGuard connected' : status === 'connecting' ? 'Connecting…' :
      status === 'disconnecting' ? 'Disconnecting…' : status === 'error' ? 'Connection needs attention' : 'WireGuard not connected';
    const actionText = connected || status === 'error' ? 'Disconnect LifeLink VPN' :
      status === 'connecting' || status === 'disconnecting' ? 'Connection in progress' : 'Import WireGuard profile';
    const profileText = state.activeProfileName || state.lastProfileName || 'WireGuard · provider profile required';
    const durationMs = connected && state.connectedSinceUtc != null && Number.isFinite(Number(state.connectedSinceUtc))
      ? Math.max(0, Date.now() - Number(state.connectedSinceUtc)) : null;
    panel.innerHTML = '<div class="ll-vpn-quick">' +
      '<button type="button" class="ll-vpn-power' + (connected ? ' is-connected' : '') + (status === 'connecting' ? ' is-connecting' : '') + '" data-vpn-quick-action="power" aria-label="' + escapeHtml(actionText) + '" title="' + escapeHtml(actionText) + '"' +
        (status === 'connecting' || status === 'disconnecting' ? ' disabled' : '') + '>' +
        '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M12 2v10"/><path d="M6.2 5.8a8 8 0 1 0 11.6 0"/></svg></button>' +
      '<div class="ll-vpn-quick-copy"><div class="ll-vpn-quick-status"><span class="ll-vpn-quick-dot' + (connected ? ' is-connected' : status === 'connecting' ? ' is-connecting' : '') + '"></span><strong>' + escapeHtml(statusText) + '</strong></div>' +
      '<div class="ll-vpn-quick-meta">' + escapeHtml(profileText) + '</div>' +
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

  const api = { isVpnSessionActive, hasNativeMacVpnBridge, loadVpnDiagnostics, saveVpnDiagnostic, loadVpnSessionHistory, saveVpnSessionHistory, loadActiveVpnSession, saveActiveVpnSession, loadLastProfileName, saveLastProfileName, formatBytes, formatDuration, normaliseManagementEvent, render, renderQuickIsland, mountQuickIsland, mount };
  if (root) root.LifeLinkNetwork = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof window !== 'undefined' ? window : globalThis);
