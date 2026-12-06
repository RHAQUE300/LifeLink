const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const html = fs.readFileSync('index.html', 'utf8');

function extractFunction(name, nextName) {
  const start = html.indexOf('function ' + name + '(');
  assert.notEqual(start, -1, name + ' must exist');
  const end = html.indexOf('function ' + nextName + '(', start + 1);
  assert.notEqual(end, -1, 'next function boundary for ' + name + ' must exist');
  return html.slice(start, end);
}

const canonicalSource = extractFunction('lifeLinkBrowserCanonicalSite', 'lifeLinkBrowserIsDuplicateSite');
const duplicateSource = extractFunction('lifeLinkBrowserIsDuplicateSite', 'lifeLinkBrowserNormaliseName');
const normaliseSource = extractFunction('lifeLinkBrowserNormaliseName', 'lifeLinkBrowserLibraryEntries');
const filterSource = extractFunction('lifeLinkUnaddedDeviceApps', 'addDeviceAppToShelf');
const librarySource = extractFunction('lifeLinkBrowserLibraryEntries', 'lifeLinkBrowserProfilesForRuntime');
const profilesSource = extractFunction('lifeLinkBrowserProfilesForRuntime', 'lifeLinkBrowserRuntimeSelection');
const runtimeSource = extractFunction('lifeLinkBrowserRuntimeSelection', 'lifeLinkBrowserEntryIsAdded');
const now = Date.now();
const context = vm.createContext({
  URL, Date, Set, Array, String, Math,
  S: { links: [], browserRuntimeAssignments: {} },
  lifeLinkBrowserVaultRecords: [
    { kind:'bookmark', title:'Docs', url:'https://docs.example.com/', sourceBrowser:'Google Chrome', sourceProfile:'Profile 1', updatedAt:now },
    { kind:'history', title:'Docs', url:'https://www.docs.example.com/editor', sourceBrowser:'Mozilla Firefox', sourceProfile:'default-release', lastVisitedAt:now, updatedAt:now },
    { kind:'cookie', title:'Docs session', url:'https://docs.example.com/', sourceBrowser:'Microsoft Edge', sourceProfile:'Default', updatedAt:now }
  ],
  lifeLinkDesktopApps: [{ id:'pwa-docs', name:'Docs PWA', isPwa:true, url:'https://docs.example.com/' }],
  lifeLinkDesktopBrowserProfiles: [
    { id:'chrome-profile', browser:'Google Chrome', profile:'Profile 1', account:'Work', bookmarks:8, historyAvailable:true },
    { id:'firefox-profile', browser:'Mozilla Firefox', profile:'default-release', account:'Personal', bookmarks:-1, historyAvailable:true },
    { id:'edge-profile', browser:'Microsoft Edge', profile:'Default', account:'Personal', bookmarks:4, historyAvailable:true }
  ],
  lifeLinkBrowserRuntimeAvailable: false
});
vm.runInContext([canonicalSource, duplicateSource, normaliseSource, librarySource, profilesSource, runtimeSource, filterSource].join('\n'), context);

assert.equal(context.lifeLinkBrowserCanonicalSite('https://www.example.com/path?q=1'), 'example.com');
assert.equal(context.lifeLinkBrowserCanonicalSite('http://example.com/another-path'), 'example.com');
assert.equal(context.lifeLinkBrowserCanonicalSite('file:///C:/secret'), '');
assert.equal(context.lifeLinkBrowserCanonicalSite('javascript:alert(1)'), '');
assert.equal(context.lifeLinkBrowserCanonicalSite('https://user:pass@example.com'), '');

assert.equal(context.lifeLinkBrowserIsDuplicateSite('https://www.example.com/a', [
  'https://example.com/b', 'https://other.example/'
]), true, 'same host should be treated as one website across browser sources');
assert.equal(context.lifeLinkBrowserIsDuplicateSite('https://different.example/', [
  'https://example.com/'
]), false);
assert.equal(context.lifeLinkBrowserNormaliseName('Example Web App'), 'example');
assert.equal(context.lifeLinkBrowserNormaliseName('Example PWA'), 'example');

const installed = [
  { id:'edge', name:'Microsoft Edge' },
  { id:'notepad', name:'Notepad' },
  { id:'pwa-mail', name:'Mail PWA', isPwa:true },
  { id:'calculator', name:'Calculator' }
];
const deviceTiles = [{ id:'device:edge', localAppId:'edge' }];
const selectedIds = ['device:edge'];
assert.deepEqual(
  Array.from(context.lifeLinkUnaddedDeviceApps(installed, deviceTiles, selectedIds), app => app.id),
  ['calculator', 'notepad'],
  'On device should exclude PWAs and apps already added to My apps'
);

const browserEntries = context.lifeLinkBrowserLibraryEntries();
assert.equal(browserEntries.length, 1, 'same website across browser profiles and an installed PWA should merge into one Browser entry');
assert.equal(browserEntries[0].siteKey, 'docs.example.com');
assert.equal(browserEntries[0].isPwa, true, 'installed PWA identity should be retained when merged with bookmark/history data');
assert.equal(browserEntries[0].sources.length, 3, 'all source browser profiles should remain attached to the merged entry');
assert.equal(browserEntries[0].recordCount, 3, 'the two website records and installed PWA should be represented in the merged entry; cookie data remains a runtime signal');
const automaticRuntime = context.lifeLinkBrowserRuntimeSelection(browserEntries[0]);
assert.equal(automaticRuntime.browser, 'Microsoft Edge', 'the profile with the strongest site-specific session signal should be selected');
context.S.browserRuntimeAssignments['docs.example.com'] = { profileId:'chrome-profile', browser:'Google Chrome', profile:'Profile 1' };
assert.equal(context.lifeLinkBrowserRuntimeSelection(browserEntries[0]).browser, 'Google Chrome', 'a manual per-site browser assignment should override automatic ranking');

assert.match(html, /id="app-tab-mine">My apps/);
assert.match(html, /id="app-tab-discover">Discover/);
assert.match(html, /id="app-tab-browser">Browser/);
assert.match(html, /id="app-tab-device">On device/);
assert.match(html, /function lifeLinkBrowserRuntimeCard\(/);
assert.match(html, /function lifeLinkBrowserSiteCard\(/);
assert.match(html, /function lifeLinkBrowserSetRuntimeAssignment\(/);
assert.match(html, /function lifeLinkBrowserAddEntryToMyApps\(/);
assert.match(html, /\.ll-vault-dialog-form\{display:grid/);
assert.match(html, /data-ll-reveal/);
console.log('LifeLink browser library regression tests passed.');
