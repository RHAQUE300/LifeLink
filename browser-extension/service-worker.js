'use strict';

const SUPABASE_URL = 'https://tvjaljmlmeywkhabdymg.supabase.co';
const SUPABASE_KEY = 'sb_publishable_8HzYmRtQ2BkhutcoHAm3Gw_ZbXMHZZG';
const API_URL = 'https://lifelink-api.ruhaque300.workers.dev';
const KEEPALIVE_URL = 'wss://lifelink-api.ruhaque300.workers.dev/api/browser-sync/keepalive';
const SYNC_INTERVAL_MS = 10000;
const FALLBACK_ALARM_MINUTES = 0.5;
const MAX_HISTORY = 50000;
const MAX_DOWNLOADS = 1000;
const PAGE_SOURCE = 'lifelink-browser-runtime';
const UNSUPPORTED = [
  'Saved browser passwords are not exposed by the public Edge extension API.',
  'Browser autofill profiles and payment-card records are not exposed by the public Edge extension API. LifeLink Desktop may import compatible native profile metadata separately.'
];

let keepAliveSocket = null;
let syncTimer = null;
let syncFlight = null;
let keepAliveConnecting = false;

const safeUrl = value => {
  try {
    const url = new URL(String(value || ''));
    if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password) return null;
    url.hash = '';
    return url.href;
  } catch (_) { return null; }
};

async function localState() {
  const values = await chrome.storage.local.get(['lifelinkAccount', 'lifelinkProfileId', 'lifelinkSyncStats']);
  let profileId = values.lifelinkProfileId;
  if (!profileId) {
    profileId = crypto.randomUUID();
    await chrome.storage.local.set({ lifelinkProfileId: profileId });
  }
  return {
    account: values.lifelinkAccount || null,
    profileId,
    stats: values.lifelinkSyncStats || {}
  };
}

async function sessionState() {
  try {
    return await chrome.storage.session.get(['lifelinkAccessSession', 'lifelinkVaultPassphrase']);
  } catch (_) {
    return {};
  }
}

async function saveStats(patch) {
  const current = (await localState()).stats;
  const next = { ...current, ...patch, updatedAt: Date.now() };
  await chrome.storage.local.set({ lifelinkSyncStats: next });
  return next;
}

async function supabaseRequest(path, options = {}, accessToken = '') {
  const headers = {
    apikey: SUPABASE_KEY,
    Accept: 'application/json',
    ...(options.body ? { 'Content-Type': 'application/json' } : {}),
    ...(accessToken ? { Authorization: 'Bearer ' + accessToken } : {})
  };
  const response = await fetch(SUPABASE_URL + path, {
    ...options, headers: { ...headers, ...(options.headers || {}) },
    cache: 'no-store', credentials: 'omit'
  });
  let body = null;
  try { body = await response.json(); } catch (_) {}
  if (!response.ok) {
    const message = body?.msg || body?.message || body?.error_description || body?.error;
    throw new Error(String(message || 'LifeLink account request failed (' + response.status + ')').slice(0, 280));
  }
  return body;
}

async function refreshAccessSession(force = false) {
  const state = await localState();
  const session = await sessionState();
  const cached = session.lifelinkAccessSession;
  if (!force && cached?.accessToken && Number(cached.expiresAt) > Date.now() + 60000) return cached;
  if (!state.account?.refreshToken) throw new Error('Sign in to your LifeLink account in the extension first.');
  const tokens = await supabaseRequest('/auth/v1/token?grant_type=refresh_token', {
    method: 'POST',
    body: JSON.stringify({ refresh_token: state.account.refreshToken })
  });
  if (!tokens?.access_token || !tokens?.refresh_token || !tokens?.user?.id) {
    throw new Error('LifeLink could not refresh the account session. Sign in again.');
  }
  const next = {
    accessToken: tokens.access_token,
    expiresAt: Date.now() + Math.max(60, Number(tokens.expires_in) || 3600) * 1000,
    userId: tokens.user.id,
    email: String(tokens.user.email || state.account.email || '')
  };
  await chrome.storage.session.set({ lifelinkAccessSession: next });
  await chrome.storage.local.set({
    lifelinkAccount: {
      userId: tokens.user.id,
      email: next.email,
      refreshToken: tokens.refresh_token
    }
  });
  return next;
}

async function signInAccount(email, password) {
  const tokens = await supabaseRequest('/auth/v1/token?grant_type=password', {
    method: 'POST',
    body: JSON.stringify({ email: String(email || '').trim().toLowerCase(), password: String(password || '') })
  });
  if (!tokens?.access_token || !tokens?.refresh_token || !tokens?.user?.id) {
    throw new Error('LifeLink did not return a valid account session.');
  }
  const session = {
    accessToken: tokens.access_token,
    expiresAt: Date.now() + Math.max(60, Number(tokens.expires_in) || 3600) * 1000,
    userId: tokens.user.id,
    email: String(tokens.user.email || email || '')
  };
  await chrome.storage.local.set({
    lifelinkAccount: {
      userId: session.userId,
      email: session.email,
      refreshToken: tokens.refresh_token
    }
  });
  await chrome.storage.session.set({ lifelinkAccessSession: session });
  return session;
}

async function readAccountRow(session) {
  const query = '/rest/v1/lifelink_user_data?select=data,updated_at&user_id=eq.' + encodeURIComponent(session.userId);
  const rows = await supabaseRequest(query, { method: 'GET' }, session.accessToken);
  if (!Array.isArray(rows) || !rows.length || !rows[0]?.data || typeof rows[0].data !== 'object' ||
      typeof rows[0].updated_at !== 'string') {
    throw new Error('Your LifeLink account has no cloud workspace yet. Sign in to LifeLink once and let the workspace finish its first cloud sync.');
  }
  return { data: rows[0].data, updatedAt: rows[0].updated_at };
}

async function readAccountData(session) {
  return (await readAccountRow(session)).data;
}

async function writeAccountData(session, data, baseVaultUpdatedAt, passphrase) {
  let pendingVault = data.browserVaultCloud;
  for (let attempt = 0; attempt < 4; attempt++) {
    const latestRow = await readAccountRow(session);
    const latestData = latestRow.data;
    if (Number(latestData.browserVaultDeletedAt || 0) >= Number(pendingVault?.updatedAt || 0)) {
      throw new Error('LIFELINK_BROWSER_VAULT_DELETED: the encrypted Browser Vault was deleted in LifeLink.');
    }
    const latestVault = latestData.browserVaultCloud;
    if (latestVault && pendingVault &&
        Number(latestVault.updatedAt || 0) > Number(baseVaultUpdatedAt || 0)) {
      const latest = await LifeLinkBrowserVault.unlock(latestVault, passphrase);
      const pending = await LifeLinkBrowserVault.unlock(pendingVault, passphrase);
      const records = LifeLinkBrowserVault.mergeRecords(latest.records, pending.records);
      pendingVault = await LifeLinkBrowserVault.seal(records, latest.key, latestVault);
      baseVaultUpdatedAt = latestVault.updatedAt;
    }

    const mergedData = { ...latestData, browserVaultCloud: pendingVault };
    const currentSync = latestData.browserImportSync && typeof latestData.browserImportSync === 'object'
      ? latestData.browserImportSync : {};
    const incomingSync = data.browserImportSync && typeof data.browserImportSync === 'object'
      ? data.browserImportSync : {};
    const mergedProfiles = new Map();
    for (const profile of Array.isArray(currentSync.profiles) ? currentSync.profiles : []) {
      if (profile?.profileId) mergedProfiles.set(profile.profileId, profile);
    }
    for (const profile of Array.isArray(incomingSync.profiles) ? incomingSync.profiles : []) {
      if (!profile?.profileId) continue;
      const previous = mergedProfiles.get(profile.profileId);
      if (!previous || Number(profile.lastSyncAt || 0) >= Number(previous.lastSyncAt || 0)) {
        mergedProfiles.set(profile.profileId, profile);
      }
    }
    if (mergedProfiles.size || currentSync.updatedAt || incomingSync.updatedAt) {
      mergedData.browserImportSync = {
        version: 1,
        updatedAt: Math.max(Number(currentSync.updatedAt || 0), Number(incomingSync.updatedAt || 0), Date.now()),
        profiles: [...mergedProfiles.values()].slice(-20)
      };
    }

    // Compare-and-set the workspace row using updated_at. If another Edge
    // profile or the website wrote after our read, PostgREST returns no rows;
    // retry against the new row instead of losing the concurrent update.
    const query = '/rest/v1/lifelink_user_data?user_id=eq.' + encodeURIComponent(session.userId) +
      '&updated_at=eq.' + encodeURIComponent(latestRow.updatedAt);
    const rows = await supabaseRequest(query, {
      method: 'PATCH',
      headers: { Prefer: 'return=representation' },
      body: JSON.stringify({ data: mergedData, updated_at: new Date().toISOString() })
    }, session.accessToken);
    if (Array.isArray(rows) && rows.length) return rows[0]?.data || mergedData;
  }
  throw new Error('The LifeLink workspace changed repeatedly during browser sync. The import will retry on the next cycle.');
}

async function getProfile() {
  const state = await localState();
  const brands = (globalThis.navigator?.userAgentData?.brands || []).map(x => String(x.brand || '')).join(' ');
  const ua = String(globalThis.navigator?.userAgent || '');
  const browser = /Edg\//i.test(ua) || /Microsoft Edge/i.test(brands) ? 'Microsoft Edge' :
    /OPR\//i.test(ua) || /Opera/i.test(brands) ? 'Opera' :
    /Vivaldi/i.test(ua) ? 'Vivaldi' :
    /Brave/i.test(ua) ? 'Brave' :
    /Firefox\//i.test(ua) ? 'Mozilla Firefox' :
    /Chrome\//i.test(ua) || /Google Chrome/i.test(brands) ? 'Google Chrome' : 'Chromium browser';
  return {
    id: state.profileId,
    browser,
    name: 'Extension profile ' + state.profileId.slice(0, 8)
  };
}

function flattenBookmarks(nodes, path, profile, out) {
  for (const node of Array.isArray(nodes) ? nodes : []) {
    if (node.url) {
      const url = safeUrl(node.url);
      if (url) out.push({
        kind: 'bookmark', id: 'bookmark-' + String(node.id || ''),
        title: String(node.title || url), url, folder: path.join(' / ') || 'Bookmarks',
        sourceBrowser: profile.browser, sourceProfile: profile.name,
        updatedAt: Date.now()
      });
    } else if (Array.isArray(node.children)) {
      const label = String(node.title || '').trim();
      flattenBookmarks(node.children, label ? [...path, label] : path, profile, out);
    }
  }
}

// Browser-defined New Tab shortcuts are represented as bookmark records so they
// use the existing encrypted vault and Resource Index paths. The browser owns
// the list; this function never edits or pins/unpins anything.
function flattenTopSites(items, profile, out) {
  const seen = new Set();
  let added = 0;
  const stableUrlId = value => {
    let hash = 2166136261;
    for (const char of String(value)) { hash ^= char.charCodeAt(0); hash = Math.imul(hash, 16777619); }
    return (hash >>> 0).toString(36);
  };
  (Array.isArray(items) ? items : []).slice(0, 100).forEach(item => {
    const url = safeUrl(item && item.url);
    if (!url || seen.has(url)) return;
    seen.add(url);
    out.push({
      kind: 'bookmark', id: 'top-site-' + stableUrlId(url),
      title: String(item.title || url).slice(0, 220), url,
      folder: 'New Tab Quicklinks',
      sourceBrowser: profile.browser, sourceProfile: profile.name,
      updatedAt: Date.now()
    });
    added++;
  });
  return added;
}

async function collectAllBrowserData(profile) {
  const permissionState = await chrome.permissions.getAll();
  const granted = new Set(permissionState.permissions || []);
  const missing = ['bookmarks', 'history', 'downloads', 'cookies', 'tabs'].filter(x => !granted.has(x));
  if (missing.length) throw new Error('Automatic import is paused because these read permissions are missing: ' + missing.join(', ') + '.');

  let topSiteItems = [], topSitesError = '';
  if (granted.has('topSites')) {
    const firefoxTopSites = typeof browser !== 'undefined' &&
      browser.topSites && typeof browser.topSites.get === 'function';
    const topSitesApi = firefoxTopSites ? browser.topSites : chrome.topSites;
    if (topSitesApi && typeof topSitesApi.get === 'function') {
      try {
        topSiteItems = firefoxTopSites
          ? await topSitesApi.get({ includePinned: true, limit: 100 })
          : await topSitesApi.get();
      } catch (_) {
        topSitesError = 'The browser granted New Tab quicklink access but could not return its current quicklink list.';
      }
    } else {
      topSitesError = 'This browser does not expose a supported New Tab quicklink API.';
    }
  }

  let [bookmarkTree, historyRows, cookies, downloads, tabs, cookieStores] = await Promise.all([
    chrome.bookmarks.getTree(),
    chrome.history.search({ text: '', startTime: 0, maxResults: MAX_HISTORY }),
    chrome.cookies.getAll({}),
    chrome.downloads.search({ limit: MAX_DOWNLOADS }),
    chrome.tabs.query({}),
    chrome.cookies.getAllCookieStores().catch(() => [])
  ]);
  if (Array.isArray(cookieStores) && cookieStores.length) {
    const perStore = await Promise.all(cookieStores.filter(store => store?.id).map(store =>
      chrome.cookies.getAll({ storeId: store.id }).catch(() => [])));
    const allCookies = new Map();
    for (const cookie of [...(cookies || []), ...perStore.flat()]) {
      const key = [cookie.storeId || '', cookie.domain || '', cookie.path || '/', cookie.name || '', JSON.stringify(cookie.partitionKey || {})].join('|');
      allCookies.set(key, cookie);
    }
    cookies = [...allCookies.values()];
  }

  // Scan partitioned cookies for top-level sites represented by open tabs.
  // Browser APIs do not expose an enumeration of every closed partition.
  if (typeof chrome.cookies.getPartitionKey === 'function') {
    const partitionKeys = new Map();
    await Promise.all((tabs || []).filter(tab => Number.isInteger(tab.id) && safeUrl(tab.url)).map(async tab => {
      try {
        const key = await chrome.cookies.getPartitionKey({ tabId: tab.id, frameId: 0 });
        if (key && typeof key === 'object') partitionKeys.set(JSON.stringify(key), key);
      } catch (_) {}
    }));
    const partitioned = await Promise.all([...partitionKeys.values()].map(key =>
      chrome.cookies.getAll({ partitionKey: key }).catch(() => [])));
    const mergedCookies = new Map();
    for (const cookie of [...(cookies || []), ...partitioned.flat()]) {
      const key = [cookie.storeId || '', cookie.domain || '', cookie.path || '/', cookie.name || '', JSON.stringify(cookie.partitionKey || {})].join('|');
      mergedCookies.set(key, cookie);
    }
    cookies = [...mergedCookies.values()];
  }

  const records = [];
  flattenBookmarks(bookmarkTree, [], profile, records);
  const quicklinkCount = flattenTopSites(topSiteItems, profile, records);

  for (const item of historyRows || []) {
    const url = safeUrl(item.url);
    if (!url) continue;
    const visited = Number(item.lastVisitTime) || 0;
    records.push({
      kind: 'history', id: 'history-' + String(item.id || ''),
      title: String(item.title || url), url, folder: 'History',
      lastVisitedAt: visited, updatedAt: Date.now(),
      notes: 'Visit count: ' + (Number(item.visitCount) || 0),
      sourceBrowser: profile.browser, sourceProfile: profile.name
    });
  }

  for (const cookie of cookies || []) {
    const domain = String(cookie.domain || '').replace(/^\./, '').toLowerCase();
    if (!domain || !/^[a-z0-9.-]+$/i.test(domain)) continue;
    const path = String(cookie.path || '/');
    const url = safeUrl((cookie.secure ? 'https://' : 'http://') + domain + path);
    if (!url) continue;
    records.push({
      kind: 'cookie', title: String(cookie.name || 'Cookie'), url, folder: 'Cookies',
      name: String(cookie.name || ''), value: String(cookie.value || ''),
      domain: String(cookie.domain || domain), path,
      secure: cookie.secure === true, httpOnly: cookie.httpOnly === true,
      hostOnly: cookie.hostOnly === true,
      session: cookie.session === true, sameSite: String(cookie.sameSite || 'unspecified'),
      ...(Number.isFinite(Number(cookie.expirationDate)) && Number(cookie.expirationDate) > 0
        ? { expirationDate: Number(cookie.expirationDate) } : {}),
      ...(cookie.storeId ? { storeId: String(cookie.storeId) } : {}),
      ...(cookie.partitionKey && typeof cookie.partitionKey === 'object'
        ? { partitionKey: cookie.partitionKey } : {}),
      updatedAt: Math.max(Number(cookie.lastAccess) * 1000 || 0, Number(cookie.creation) * 1000 || 0, Date.now()),
      sourceBrowser: profile.browser, sourceProfile: profile.name
    });
  }

  for (const item of downloads || []) {
    const url = safeUrl(item.finalUrl || item.url);
    if (!url) continue;
    const fileName = String(item.filename || '').replace(/^.*[\\/]/, '').slice(0, 500);
    records.push({
      kind: 'download', id: 'download-' + String(item.id || ''),
      title: fileName || url, url, folder: 'Downloads',
      lastVisitedAt: Date.parse(item.endTime || item.startTime || '') || 0,
      updatedAt: Date.now(),
      metadata: {
        state: String(item.state || ''),
        totalBytes: Number(item.totalBytes) || 0,
        bytesReceived: Number(item.bytesReceived) || 0
      },
      sourceBrowser: profile.browser, sourceProfile: profile.name
    });
  }

  for (const item of tabs || []) {
    const url = safeUrl(item.url);
    if (!url) continue;
    records.push({
      kind: 'tab', id: 'tab-' + String(item.id || '') + '-' + String(item.windowId || ''),
      title: String(item.title || url), url, folder: 'Open tabs',
      metadata: { active: item.active === true, pinned: item.pinned === true },
      sourceBrowser: profile.browser, sourceProfile: profile.name
    });
  }

  const counts = {
    bookmarks: bookmarkTree ? records.filter(x => x.kind === 'bookmark' && x.folder !== 'New Tab Quicklinks').length : 0,
    quicklinks: quicklinkCount,
    history: (historyRows || []).length,
    cookies: (cookies || []).length,
    downloads: (downloads || []).length,
    tabs: (tabs || []).length
  };
  const unsupported = [...UNSUPPORTED];
  if (!granted.has('topSites')) {
    unsupported.push('New Tab quicklinks are off until you explicitly enable the optional Top Sites permission in the companion popup.');
  } else if (topSitesError) {
    unsupported.push(topSitesError);
  }
  if (typeof chrome.cookies.getPartitionKey === 'function') {
    unsupported.push('Partitioned cookies are scanned for open top-level tab contexts only; closed contexts cannot be enumerated by the public browser API.');
  } else {
    unsupported.push('This browser version does not expose the partition-key API needed to read partitioned cookies.');
  }
  if ((historyRows || []).length >= MAX_HISTORY) unsupported.push('History scan reached the ' + MAX_HISTORY.toLocaleString() + ' record safety cap.');
  if ((downloads || []).length >= MAX_DOWNLOADS) unsupported.push('Downloads scan reached the ' + MAX_DOWNLOADS.toLocaleString() + ' record safety cap.');
  return { records: LifeLinkBrowserVault.cleanRecords(records), counts, unsupported };
}

function countKinds(records) {
  const counts = {};
  for (const item of records || []) counts[item.kind] = (counts[item.kind] || 0) + 1;
  return counts;
}

async function publishImportStats(session, stats) {
  const response = await fetch(API_URL + '/api/browser-sync/status', {
    method: 'POST',
    headers: {
      Authorization: 'Bearer ' + session.accessToken,
      'X-Requested-With': 'XMLHttpRequest',
      'Content-Type': 'application/json'
    },
    body: JSON.stringify({
      profileId: stats.profileId, browser: stats.browser, profile: stats.profile,
      state: stats.state, lastAttemptAt: stats.lastAttemptAt,
      lastSuccessAt: stats.lastSuccessAt, nextSyncAt: stats.nextSyncAt,
      syncIntervalMs: stats.syncIntervalMs,
      scanned: stats.scanned, totalRecords: stats.totalRecords,
      counts: stats.counts, lastBatchCounts: stats.lastBatchCounts,
      cloudWrite: stats.cloudWrite, lastError: stats.lastError,
      unsupported: stats.unsupported
    }),
    cache: 'no-store'
  });
  let result = {};
  try { result = await response.json(); } catch (_) {}
  if (!response.ok || result.saved !== true) {
    throw new Error(String(result.error || 'LifeLink did not accept the import statistics.').slice(0, 220));
  }
  return true;
}


async function forgetDeletedBrowserVaultSession() {
  stopHeartbeat();
  try { await chrome.alarms.clear('lifelink-browser-sync'); } catch (_) {}
  await chrome.storage.session.remove(['lifelinkVaultPassphrase']);
  await saveStats({
    state: 'setup-required',
    lastError: 'The LifeLink Browser Vault was deleted or reset. Create a new vault in LifeLink, then unlock the Browser Companion again.'
  });
}

async function syncAllBrowserData(reason = 'interval') {
  if (syncFlight) return syncFlight;
  syncFlight = (async () => {
    const state = await localState();
    const sessionData = await sessionState();
    const phrase = sessionData.lifelinkVaultPassphrase;
    if (!state.account?.refreshToken || !phrase) {
      await saveStats({ state: 'setup-required', lastError: 'Sign in and unlock the LifeLink Browser Data Library in the extension.' });
      return { skipped: true };
    }

    const startedAt = Date.now();
    const profile = await getProfile();
    const session = await refreshAccessSession();
    const accountData = await readAccountData(session);
    const encryptedVault = accountData.browserVaultCloud;
    if (Number(accountData.browserVaultDeletedAt || 0) >= Number(encryptedVault?.updatedAt || 0) || !encryptedVault) {
      await forgetDeletedBrowserVaultSession();
      return { skipped: true, reason: 'vault-deleted' };
    }

    const collected = await collectAllBrowserData(profile);
    const latestAccountData = await readAccountData(session);
    const latestEncryptedVault = latestAccountData.browserVaultCloud;
    if (Number(latestAccountData.browserVaultDeletedAt || 0) >= Number(latestEncryptedVault?.updatedAt || 0) || !latestEncryptedVault) {
      await forgetDeletedBrowserVaultSession();
      return { skipped: true, reason: 'vault-deleted' };
    }
    const unlocked = await LifeLinkBrowserVault.unlock(latestEncryptedVault, phrase);
    const priorRecords = unlocked.records.filter(item =>
      !(item.kind === 'tab' && item.sourceBrowser === profile.browser && item.sourceProfile === profile.name));
    const merged = LifeLinkBrowserVault.mergeRecords(priorRecords, collected.records);
    const changed = JSON.stringify(merged) !== JSON.stringify(unlocked.records);
    const nextData = { ...latestAccountData };
    let cloudWrite = false;
    let encrypted = encryptedVault;

    if (changed) {
      encrypted = await LifeLinkBrowserVault.seal(merged, unlocked.key, latestEncryptedVault);
      const priorSync = latestAccountData.browserImportSync && typeof latestAccountData.browserImportSync === 'object'
        ? latestAccountData.browserImportSync : {};
      const profiles = Array.isArray(priorSync.profiles) ? priorSync.profiles.slice() : [];
      const profileStats = {
        profileId: profile.id, browser: profile.browser, profile: profile.name,
        lastSyncAt: Date.now(),
        nextSyncAt: Date.now() + (syncTimer !== null ? SYNC_INTERVAL_MS : 30000),
        syncIntervalMs: syncTimer !== null ? SYNC_INTERVAL_MS : 30000,
        recordCount: merged.filter(x =>
          x.sourceBrowser === profile.browser && x.sourceProfile === profile.name).length,
        scanned: collected.records.length, counts: collected.counts,
        lastBatchCounts: collected.counts, lastError: '',
        unsupported: collected.unsupported
      };
      const index = profiles.findIndex(x => x && x.profileId === profile.id);
      if (index >= 0) profiles[index] = profileStats;
      else profiles.push(profileStats);
      nextData.browserVaultCloud = encrypted;
      nextData.browserImportSync = { version: 1, updatedAt: Date.now(), profiles: profiles.slice(-20) };
      await writeAccountData(session, nextData, latestEncryptedVault.updatedAt, phrase);
      cloudWrite = true;
    }

    const stats = {
      state: 'connected', browser: profile.browser, profile: profile.name,
      accountEmail: session.email, profileId: profile.id,
      lastAttemptAt: startedAt, lastSuccessAt: Date.now(),
      nextSyncAt: Date.now() + SYNC_INTERVAL_MS,
      syncIntervalMs: syncTimer !== null ? SYNC_INTERVAL_MS : 30000,
      scanned: collected.records.length, totalRecords: merged.filter(x =>
        x.sourceBrowser === profile.browser && x.sourceProfile === profile.name).length,
      counts: countKinds(merged.filter(x => x.sourceBrowser === profile.browser && x.sourceProfile === profile.name)),
      lastBatchCounts: collected.counts, cloudWrite,
      lastError: '', unsupported: collected.unsupported
    };
    await saveStats(stats);
    try {
      await publishImportStats(session, stats);
    } catch (error) {
      await saveStats({ ...stats, statusPublishError: String(error?.message || error).slice(0, 220) });
    }
    return stats;
  })().catch(async error => {
    const message = String(error?.message || error).slice(0, 280);
    if (message.includes('LIFELINK_BROWSER_VAULT_DELETED')) {
      await forgetDeletedBrowserVaultSession();
      return { skipped: true, reason: 'vault-deleted' };
    }
    const previous = (await localState()).stats || {};
    const errorStats = {
      ...previous, state: 'error', lastAttemptAt: Date.now(),
      nextSyncAt: Date.now() + SYNC_INTERVAL_MS,
      syncIntervalMs: syncTimer !== null ? SYNC_INTERVAL_MS : 30000,
      lastError: message
    };
    await saveStats(errorStats);
    // Publish failures as statistics too, without transferring browser values.
    try {
      const session = await refreshAccessSession();
      const profile = await getProfile();
      await publishImportStats(session, {
        ...errorStats, browser: profile.browser, profile: profile.name,
        profileId: profile.id, accountEmail: session.email,
        scanned: Number(previous.scanned) || 0,
        totalRecords: Number(previous.totalRecords) || 0,
        counts: previous.counts || {},
        lastBatchCounts: previous.lastBatchCounts || {},
        cloudWrite: false, unsupported: previous.unsupported || []
      });
    } catch (_) {}
    return { error: message };
  }).finally(() => { syncFlight = null; });
  return syncFlight;
}

function stopHeartbeat() {
  if (syncTimer !== null) clearInterval(syncTimer);
  syncTimer = null;
  if (keepAliveSocket) {
    try { keepAliveSocket.close(); } catch (_) {}
  }
  keepAliveSocket = null;
}

async function connectKeepAlive() {
  if (keepAliveConnecting || (keepAliveSocket && keepAliveSocket.readyState < 2)) return;
  const state = await localState();
  const sessionData = await sessionState();
  if (!state.account?.refreshToken || !sessionData.lifelinkVaultPassphrase) return;
  keepAliveConnecting = true;
  try {
    const session = await refreshAccessSession();
    const socket = new WebSocket(KEEPALIVE_URL);
    keepAliveSocket = socket;
    socket.addEventListener('open', () => {
      try { socket.send(JSON.stringify({ type: 'auth', token: session.accessToken })); }
      catch (_) { socket.close(); }
    });
    socket.addEventListener('message', event => {
      let message;
      try { message = JSON.parse(String(event.data || '')); } catch (_) { return; }
      if (message.type === 'ready' && !syncTimer) {
        syncTimer = setInterval(() => {
          if (keepAliveSocket?.readyState === WebSocket.OPEN) {
            try { keepAliveSocket.send(JSON.stringify({ type: 'ping' })); } catch (_) {}
          }
          syncAllBrowserData('ten-second-heartbeat');
        }, SYNC_INTERVAL_MS);
        syncAllBrowserData('socket-connected');
      }
    });
    socket.addEventListener('close', () => {
      if (keepAliveSocket === socket) {
        keepAliveSocket = null;
        if (syncTimer !== null) clearInterval(syncTimer);
        syncTimer = null;
      }
    });
    socket.addEventListener('error', () => {
      try { socket.close(); } catch (_) {}
    });
  } catch (error) {
    await saveStats({ state: 'connected-degraded', lastError: 'Ten-second background channel unavailable; the browser alarm will retry. ' + String(error?.message || error).slice(0, 160) });
  } finally {
    keepAliveConnecting = false;
  }
}

async function activateBackgroundSync() {
  const state = await localState();
  const session = await sessionState();
  if (!state.account?.refreshToken || !session.lifelinkVaultPassphrase) {
    try { await chrome.alarms.clear('lifelink-browser-sync'); } catch (_) {}
    stopHeartbeat();
    return;
  }
  try {
    await chrome.alarms.create('lifelink-browser-sync', { periodInMinutes: FALLBACK_ALARM_MINUTES });
  } catch (_) {}
  await connectKeepAlive();
}

async function connectAccountAndDiscoverVault(payload) {
  const permissionsGranted = await chrome.permissions.contains({
    permissions: ['bookmarks', 'history', 'downloads', 'cookies', 'tabs'],
    origins: ['http://*/*', 'https://*/*']
  });
  if (!permissionsGranted) {
    throw new Error('Allow the requested read-only browser permissions first. LifeLink needs them to import all supported browser data.');
  }
  const session = await signInAccount(payload.email, payload.password);
  const accountData = await readAccountData(session);
  const encryptedVault = accountData.browserVaultCloud;
  if (!encryptedVault) {
    throw new Error('Your account is signed in, but no Browser Data Library is linked yet. Open LifeLink, create the library once, and try again.');
  }
  await LifeLinkBrowserVault.unlock(encryptedVault, String(payload.passphrase || ''));
  await chrome.storage.session.set({ lifelinkVaultPassphrase: String(payload.passphrase || '') });
  await saveStats({
    state: 'connected', accountEmail: session.email, profile: (await getProfile()).name,
    lastError: '', unsupported: UNSUPPORTED
  });
  await activateBackgroundSync();
  await syncAllBrowserData('first-connect');
  return { connected: true, email: session.email, vaultRecords: encryptedVault.recordCount || 0 };
}

async function unlockAccountVault(passphrase) {
  const state = await localState();
  if (!state.account?.refreshToken) throw new Error('Sign in to your LifeLink account in the extension first.');
  const session = await refreshAccessSession();
  const accountData = await readAccountData(session);
  const encryptedVault = accountData.browserVaultCloud;
  if (!encryptedVault) throw new Error('No Browser Data Library was found for this account. Create it in LifeLink first.');
  await LifeLinkBrowserVault.unlock(encryptedVault, String(passphrase || ''));
  if (String(passphrase || '').length < 12) throw new Error('Enter the Browser Data Library passphrase you created in LifeLink.');
  await chrome.storage.session.set({ lifelinkVaultPassphrase: String(passphrase) });
  await saveStats({ state: 'connected', accountEmail: session.email, lastError: '' });
  await activateBackgroundSync();
  await syncAllBrowserData('vault-unlocked');
  return { unlocked: true, email: session.email, vaultRecords: encryptedVault.recordCount || 0 };
}

async function status() {
  const state = await localState();
  const session = await sessionState();
  const stats = state.stats || {};
  return {
    connected: !!state.account?.refreshToken,
    accountEmail: String(state.account?.email || ''),
    vaultUnlocked: !!session.lifelinkVaultPassphrase,
    stats,
    permissions: await chrome.permissions.getAll()
  };
}

async function handle(action, payload = {}) {
  switch (action) {
    case 'account.connect':
      return connectAccountAndDiscoverVault(payload);
    case 'account.unlock':
      return unlockAccountVault(payload.passphrase);
    case 'account.disconnect':
      stopHeartbeat();
      await chrome.storage.local.remove(['lifelinkAccount']);
      await chrome.storage.session.remove(['lifelinkAccessSession', 'lifelinkVaultPassphrase']);
      await chrome.alarms.clear('lifelink-browser-sync');
      await saveStats({ state: 'signed-out', accountEmail: '', lastError: '' });
      return { disconnected: true };
    case 'sync.status':
      return status();
    case 'sync.run':
      await activateBackgroundSync();
      return syncAllBrowserData('manual-recovery');
    default:
      throw new Error('Unsupported LifeLink background import operation.');
  }
}

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  const extensionPage = typeof sender.url === 'string' && sender.url.startsWith(chrome.runtime.getURL(''));
  // The import/account operations are callable only by trusted extension UI.
  // A content script or a web page must never be able to trigger a sync or
  // supply a passphrase through postMessage.
  if (sender.id !== chrome.runtime.id || sender.tab || !extensionPage ||
      !message || message.source !== PAGE_SOURCE) return false;
  Promise.resolve(handle(message.action, message.payload || {}))
    .then(result => sendResponse({ ok: true, result }))
    .catch(error => sendResponse({ ok: false, error: String(error?.message || error).slice(0, 400) }));
  return true;
});

chrome.alarms.onAlarm.addListener(alarm => {
  if (alarm.name !== 'lifelink-browser-sync') return;
  if (syncTimer !== null) return; // the authenticated ten-second channel is healthy
  connectKeepAlive();
  syncAllBrowserData('alarm-fallback');
});

function restrictExtensionSessionStorage() {
  try {
    const result = chrome.storage.session.setAccessLevel?.({ accessLevel: 'TRUSTED_CONTEXTS' });
    result?.catch?.(() => {});
  } catch (_) {}
}

chrome.runtime.onStartup.addListener(() => {
  activateBackgroundSync();
});
chrome.runtime.onInstalled.addListener(() => {
  restrictExtensionSessionStorage();
  activateBackgroundSync();
});

restrictExtensionSessionStorage();
activateBackgroundSync();
