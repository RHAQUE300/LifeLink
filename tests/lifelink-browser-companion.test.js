const assert = require('node:assert/strict');
const fs = require('node:fs');

const chromium = JSON.parse(fs.readFileSync('browser-extension/manifest.json', 'utf8'));
const firefox = JSON.parse(fs.readFileSync('browser-extension/manifest.firefox.json', 'utf8'));
const index = fs.readFileSync('index.html', 'utf8');
const extension = fs.readFileSync('browser-extension/service-worker.js', 'utf8');
const popup = fs.readFileSync('browser-extension/popup.js', 'utf8');
const popupHtml = fs.readFileSync('browser-extension/popup.html', 'utf8');
const vault = fs.readFileSync('browser-extension/vault.js', 'utf8');
const worker = fs.readFileSync('cloudflare-worker.js', 'utf8');
const readme = fs.readFileSync('browser-extension/README.md', 'utf8');
const deviceInventory = fs.readFileSync('desktop/LifeLink.Desktop/DeviceInventory.cs', 'utf8');
const mainWindow = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml.cs', 'utf8');
const protocol = fs.readFileSync('desktop/LifeLink.Desktop/DesktopProtocolRouter.cs', 'utf8');

assert.equal(chromium.manifest_version, 3);
assert.equal(firefox.manifest_version, 3);
assert.equal(firefox.background.service_worker, 'service-worker.js');
assert.ok(chromium.permissions.includes('alarms'));
assert.equal(chromium.content_scripts, undefined, 'the importer must not inject a LifeLink page bridge');
assert.equal(firefox.content_scripts, undefined, 'the importer must not inject a LifeLink page bridge');
assert.ok(extension.includes('sender.tab || !extensionPage'), 'content scripts must not be able to invoke account or import operations');
assert.ok(extension.includes('updatedAt: Date.now()'), 'changed metadata must receive a current update timestamp');
assert.ok(extension.includes('updated_at=eq.'), 'concurrent account writes must use optimistic row concurrency');
assert.ok(extension.includes('new Map()') && extension.includes('mergedProfiles'), 'per-profile statistics must merge across Edge profiles');

for (const permission of ['bookmarks', 'history', 'downloads', 'cookies', 'tabs']) {
  assert.ok(chromium.optional_permissions.includes(permission), 'missing read permission: ' + permission);
}
assert.ok(chromium.optional_permissions.includes('topSites'), 'Chromium New Tab quicklinks must use an optional permission');
assert.ok(firefox.optional_permissions.includes('topSites'), 'Firefox New Tab quicklinks must use an optional permission');
assert.equal(chromium.version, '1.6.2');
assert.equal(firefox.version, '1.6.2');
assert.equal(chromium.permissions.includes('topSites'), false, 'quicklinks must not widen first-run required permissions');
assert.equal(firefox.permissions.includes('topSites'), false, 'quicklinks must remain separately optional in Firefox');
assert.ok(chromium.optional_host_permissions.includes('https://*/*'));
assert.ok(chromium.host_permissions.some(value => value.includes('supabase.co')));
assert.ok(chromium.host_permissions.some(value => value.includes('workers.dev')));
assert.equal(chromium.host_permissions.some(value => value.startsWith('wss:')), false);

// The companion must sign into the LifeLink account, discover that account's
// existing encrypted Browser Data Library, and resume with a passphrase-only
// unlock after the browser restarts.
assert.ok(extension.includes('signInAccount(payload.email, payload.password)'));
assert.ok(extension.includes('readAccountData(session)'));
assert.ok(extension.includes('accountData.browserVaultCloud'));
assert.ok(extension.includes("case 'account.connect'"));
assert.ok(extension.includes("case 'account.unlock'"));
assert.ok(extension.includes('lifelinkVaultPassphrase'));
assert.ok(extension.includes('chrome.storage.session'));
assert.ok(extension.includes('lifelinkAccount'));
assert.ok(popup.includes("request('account.connect'"));
assert.ok(popup.includes("request('account.unlock'"));
assert.ok(popup.includes("chrome.permissions.request({ permissions: ['topSites'] })"),
  'New Tab quicklink access must require a separate user-initiated optional permission request');
assert.ok(popup.includes("request('sync.run')"),
  'granting New Tab quicklink permission must immediately refresh the encrypted Browser Data Library');
assert.ok(popupHtml.includes('id="enableQuicklinks"') && popupHtml.includes('id="quicklinksOptIn"') &&
  popupHtml.includes('id="quicklinksCount"'),
  'the extension must explain and display the optional quicklink import state');
assert.ok(popup.includes("showStats(status.stats, status.permissions)"),
  'the popup must show the New Tab permission state from the browser runtime');
assert.ok(popupHtml.includes('id="email"'));
assert.ok(popupHtml.includes('id="password"'));
assert.ok(popupHtml.includes('id="passphrase"'));
assert.ok(popupHtml.includes('id="unlockPassphrase"'));

// Import is read-only and all supported browser APIs are collected by default.
for (const token of [
  'chrome.bookmarks.getTree()',
  'chrome.history.search(',
  'chrome.cookies.getAll({})',
  'chrome.cookies.getPartitionKey',
  'chrome.downloads.search(',
  'chrome.tabs.query({})',
  'chrome.topSites',
  'topSitesApi.get()',
  'browser.topSites',
  'topSitesApi.get({ includePinned: true })',
  'slice(0, 100)',
  'await topSitesApi.get();',
  "folder: 'New Tab Quicklinks'",
  "const quicklinkCount = flattenTopSites(topSiteItems, profile, records)",
  'LifeLinkBrowserVault.mergeRecords',
  'LifeLinkBrowserVault.seal',
  'sourceBrowser: profile.browser',
  'sourceProfile: profile.name'
]) assert.ok(extension.includes(token), 'missing background importer capability: ' + token);
for (const forbiddenWrite of [
  'chrome.cookies.set(',
  'chrome.cookies.remove(',
  'chrome.bookmarks.create(',
  'chrome.bookmarks.remove(',
  'chrome.history.addUrl(',
  'chrome.history.deleteUrl(',
  'chrome.downloads.download(',
  'chrome.tabs.create(',
  'chrome.tabs.remove('
]) assert.equal(extension.includes(forbiddenWrite), false, 'import-only extension contains write operation: ' + forbiddenWrite);

// The WebSocket keeps the MV3 worker alive for the requested ten-second loop.
// Alarms are a 30-second recovery path, not a false ten-second timer claim.
assert.ok(extension.includes('SYNC_INTERVAL_MS = 10000'));
assert.ok(extension.includes('new WebSocket(KEEPALIVE_URL)'));
assert.ok(extension.includes("syncAllBrowserData('ten-second-heartbeat')"));
assert.ok(extension.includes('setInterval('));
assert.ok(extension.includes("periodInMinutes: FALLBACK_ALARM_MINUTES"));
assert.ok(extension.includes('FALLBACK_ALARM_MINUTES = 0.5'));
assert.ok(extension.includes("if (!state.account?.refreshToken || !session.lifelinkVaultPassphrase)"), 'background alarms must stop when the account or library session is unavailable');
assert.ok(extension.includes("if (syncTimer !== null) return; // the authenticated ten-second channel is healthy"), 'the recovery alarm must not duplicate ten-second scans');
assert.ok(extension.includes('publishImportStats(session, stats)'));
assert.ok(extension.includes("'/api/browser-sync/status'"));
assert.ok(extension.includes('chrome.alarms.onAlarm'));
assert.ok(extension.includes('browserVaultCloud'));
assert.ok(extension.includes('priorRecords'));

// Extension UI is setup/unlock plus read-only statistics. No per-site capture,
// restore, CSV import or selective import workflow remains.
for (const id of ['connectForm', 'unlockPanel', 'statsPanel', 'records', 'scanned', 'lastSync', 'nextSync']) {
  assert.ok(popupHtml.includes('id="' + id + '"'), 'missing extension status/setup element: ' + id);
}
for (const obsolete of ['captureSiteData', 'cookies.capture', 'cookies.restore', 'vault.import', 'credentials.importCsv', 'restoreCookies(']) {
  assert.equal(extension.includes(obsolete), false, 'legacy interactive operation remains: ' + obsolete);
  assert.equal(popupHtml.includes(obsolete), false, 'legacy interactive control remains: ' + obsolete);
}
assert.ok(popupHtml.includes('Import-only mode'));
assert.ok(popupHtml.includes('Sign out of extension'));
assert.ok(readme.includes('10-second interval'));
assert.ok(readme.includes('New Tab quicklinks (optional)'));
assert.ok(readme.includes("Chrome's public `topSites` API returns frequently visited New Tab sites"));
assert.ok(readme.includes('user-customised shortcut tiles'));
assert.ok(readme.includes('New Tab Quicklinks'));
assert.ok(readme.includes('30-second alarm interval'));
assert.ok(readme.includes('Install and connect the Companion separately in each profile'));

// Shared vault format preserves browser-library records and read-page captures,
// including cookie partition keys and existing personal/payment data.
for (const kind of ['bookmark','history','credential','cookie','tab','download','autofill','payment','page']) {
  assert.ok(vault.includes("'" + kind + "'"), 'shared vault format omits ' + kind);
}
assert.ok(vault.includes('item.partitionKey'));
assert.ok(vault.includes('item.sourceBrowser'));
assert.ok(vault.includes('item.sourceProfile'));

// Authenticated Worker endpoints are the only remote receiver for background
// sync status and the WebSocket lifetime channel.
assert.ok(worker.includes('async function browserSyncKeepalive'));
assert.ok(worker.includes('async function browserSyncStatusRoute'));
assert.ok(worker.includes('await verifyUser(authRequest, env)'));
assert.ok(worker.includes('await verifyUser(request, env)'));
assert.ok(worker.includes('browser-sync:' + '" + user.id + ":"'));
assert.ok(worker.includes('/api/browser-sync/keepalive'));
assert.ok(worker.includes('/api/browser-sync/status'));
assert.ok(worker.includes('return browserSyncStatusRoute(request, env, url, user)'), 'authenticated browser sync status route must be reachable');
assert.ok(worker.includes('request.method === "DELETE"'), 'browser sync profile status must support account reset');
assert.ok(worker.includes('env.GOOGLE_TOKENS.delete(name)'), 'reset must clear saved per-profile sync status');
assert.ok(extension.includes('browserVaultDeletedAt'), 'the companion must honour Browser Vault deletion tombstones');
assert.ok(extension.includes('LIFELINK_BROWSER_VAULT_DELETED'), 'a stale companion write must not resurrect a deleted vault');
assert.ok(extension.includes('forgetDeletedBrowserVaultSession'), 'the companion must stop background sync when its vault is deleted');
assert.ok(index.includes('function lifeLinkBrowserVaultDelete('), 'Browser tab must expose the vault delete workflow');
assert.ok(index.includes('Complete data reset'), 'Browser tab must expose the complete data reset workflow');
assert.equal(index.includes('Apps · Browser'), false, 'Apps title must not append Browser');
assert.equal(index.includes('Open in LifeLink Desktop ↗'), false, 'desktop handoff control must be removed');

// The website silently merges encrypted vault snapshots on its ten-second
// background poll. Per-profile progress is intentionally not rendered in the UI.
assert.ok(index.includes('lifeLinkBrowserVaultStartCloudPoll'));
assert.ok(index.includes('lifeLinkBrowserVaultRefreshCloudState'));
assert.ok(index.includes('lifeLinkBrowserVaultCloudPollTimer=setInterval(()=>{'));
assert.equal(index.includes('lifeLinkBrowserImportStatusRefresh'),false,'UI-only status polling must remain removed');
assert.equal(index.includes('ll-browser-import-stats'),false,'foreground sync stats must remain hidden');
assert.equal(index.includes("heading.textContent='Automatic browser import'"),false,'the Browser page must not render a refresh panel');
assert.ok(index.includes(".eq('updated_at',latest.updated_at)"), 'website saves must compare-and-set the workspace row');
assert.equal(index.includes("importBrowsers.textContent='Import from all browsers'"), false);
assert.equal(index.includes("importFiles.textContent='Import files'"), false);
assert.equal(index.includes("exportAll.textContent='Export all'"), false);
assert.equal(index.includes("refresh.textContent='Refresh now'"), false);

// Retain the existing native-profile and WebView2 integration safety checks.
assert.ok(deviceInventory.includes('ReadFirefoxProfileName'));
assert.ok(deviceInventory.includes('ReadChromiumDownloads'));
assert.ok(deviceInventory.includes('ReadHistory'));
assert.equal(deviceInventory.includes('LaunchBrowserProfile'), false);
assert.equal(deviceInventory.includes('FindBrowserExecutable'), false);
assert.ok(mainWindow.includes('private async void HandlePopupRequest'));
assert.ok(mainWindow.includes('args.NewWindow = popupCore'));
assert.ok(mainWindow.includes('private async void HandlePopupRequest(WorkspacePane pane'));
assert.ok(mainWindow.includes('pane.View.CoreWebView2?.Navigate(target.AbsoluteUri)'));
assert.ok(mainWindow.includes('private void Bookmark_Click'));
assert.equal(mainWindow.includes('lifelink.openBrowserProfile'), false);
assert.equal(mainWindow.includes('ApplyBrowserCookies'), false);
assert.equal(mainWindow.includes('ExportWebsiteCookies'), false);
assert.equal(mainWindow.includes('BrowserVault.Store('), false);
assert.ok(protocol.includes('Registry.CurrentUser.CreateSubKey'));
assert.ok(protocol.includes('lifelink://open/apps'));
assert.ok(protocol.includes('NamedPipeServerStream'));

console.log('LifeLink account-linked background browser importer regression tests passed.');

const vm = require('node:vm');

// Execute the production New Tab quicklink mapper, including the same URL
// validation used by the browser importer.
const safeUrlStart = extension.indexOf('const safeUrl = value => {');
const safeUrlEnd = extension.indexOf('};', safeUrlStart) + 2;
const topSitesStart = extension.indexOf('function flattenTopSites(items, profile, out) {');
const topSitesEnd = extension.indexOf('\nasync function collectAllBrowserData', topSitesStart);
assert.ok(safeUrlStart >= 0 && safeUrlEnd > safeUrlStart &&
  topSitesStart >= 0 && topSitesEnd > topSitesStart,
  'production URL validation and New Tab quicklink mapper must remain independently testable');
const topSitesContext = { URL, Date, String, Array, Set, Math, Object };
vm.runInNewContext(
  extension.slice(safeUrlStart, safeUrlEnd) + '\n' +
  extension.slice(topSitesStart, topSitesEnd) + '\n' +
  'globalThis.flattenTopSites=flattenTopSites;',
  topSitesContext
);
const quicklinks = [];
const quicklinkCount = topSitesContext.flattenTopSites([
  { title: 'School Portal', url: 'https://school.example/' },
  { title: 'Same site with fragment', url: 'https://school.example/#home' },
  { title: 'Assignment Portal', url: 'https://assignments.example/start' },
  { title: 'Unsafe destination', url: 'javascript:alert(1)' },
  { title: 'Credential URL', url: 'https://user:pass@private.example/' }
], { browser: 'Microsoft Edge', name: 'Personal' }, quicklinks);
assert.equal(quicklinkCount, 2, 'valid unique HTTPS destinations should be imported; duplicate and unsafe URLs must be ignored');
assert.deepEqual(Array.from(quicklinks, item => item.url), [
  'https://school.example/', 'https://assignments.example/start'
]);
assert.ok(quicklinks.every(item => item.kind === 'bookmark' && item.folder === 'New Tab Quicklinks'),
  'quicklinks must use the existing encrypted bookmark record schema');
assert.ok(quicklinks.every(item => item.sourceBrowser === 'Microsoft Edge' && item.sourceProfile === 'Personal'),
  'source browser/profile identities must be retained');
assert.ok(quicklinks.every(item => item.id.startsWith('top-site-')),
  'quicklink identities must be stable and URL-derived rather than tied to display order');
const reordered = [];
topSitesContext.flattenTopSites([
  { title: 'Assignment Portal', url: 'https://assignments.example/start' },
  { title: 'School Portal', url: 'https://school.example/' }
], { browser: 'Microsoft Edge', name: 'Personal' }, reordered);
assert.equal(
  reordered.find(item => item.url === 'https://school.example/').id,
  quicklinks.find(item => item.url === 'https://school.example/').id,
  'reordering New Tab sites must preserve their source item IDs'
);
assert.ok(!extension.includes("const missing = ['bookmarks', 'history', 'downloads', 'cookies', 'tabs', 'topSites']"),
  'the initial mandatory permission check must not require optional New Tab access');

const { TextEncoder, TextDecoder } = require('node:util');
const vaultScope = { TextEncoder, TextDecoder, URL, btoa, atob, Date, String, Number, Map, Math, Object, Array, JSON, console };
vaultScope.window = vaultScope;
vaultScope.globalThis = vaultScope;
vm.runInNewContext(vault, vaultScope);
const preservedPage = vaultScope.LifeLinkBrowserVault.mergeRecords([
  { id: 'page-1', kind: 'page', title: 'Docs', url: 'https://docs.example/guide#section', pageText: 'Read this page.', metadata: { siteName: 'Docs', headings: ['Guide'] } }
], []);
assert.equal(preservedPage.length, 1);
assert.equal(preservedPage[0].kind, 'page', 'companion sync must not rewrite a saved page capture into a bookmark');
assert.equal(preservedPage[0].url, 'https://docs.example/guide#section', 'page captures must keep their in-page fragment');
assert.equal(preservedPage[0].pageText, 'Read this page.');
assert.equal(preservedPage[0].metadata.siteName, 'Docs');
const manyPages = vaultScope.LifeLinkBrowserVault.cleanRecords(Array.from({ length: 81 }, (_, i) => ({ id: 'page-cap-' + i, kind: 'page', url: 'https://docs.example/' + i, updatedAt: i + 1 })));
assert.equal(manyPages.length, 80, 'page captures must be capped at the 80 most recently updated pages');
assert.equal(manyPages.some(item => item.id === 'page-cap-0'), false);
assert.equal(manyPages.some(item => item.id === 'page-cap-80'), true);
const mergedPages = vaultScope.LifeLinkBrowserVault.mergeRecords(
  Array.from({ length: 80 }, (_, i) => ({ id: 'left-page-' + i, kind: 'page', url: 'https://left.example/' + i, updatedAt: i + 1 })),
  Array.from({ length: 80 }, (_, i) => ({ id: 'right-page-' + i, kind: 'page', url: 'https://right.example/' + i, updatedAt: i + 81 }))
);
assert.equal(mergedPages.length, 80, 'merging two individually capped vaults must still retain only 80 pages');
assert.equal(mergedPages.every(item => item.id.startsWith('right-page-')), true,
  'merged page retention must keep the 80 most recently updated captures across both vaults');
const unknownKind = vaultScope.LifeLinkBrowserVault.mergeRecords([
  { kind: 'secret', url: 'https://example.com/item', title: 'Unknown' }
], []);
assert.equal(unknownKind[0].kind, 'bookmark', 'unsupported vault kinds must still be stored as bookmarks');
