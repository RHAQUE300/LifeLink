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

const canonical = extractFunction('lifeLinkBrowserCanonicalSite', 'lifeLinkBrowserIsDuplicateSite');
const duplicate = extractFunction('lifeLinkBrowserIsDuplicateSite', 'lifeLinkBrowserNormaliseName');
const normalise = extractFunction('lifeLinkBrowserNormaliseName', 'lifeLinkBrowserLibraryEntries');
const library = extractFunction('lifeLinkBrowserLibraryEntries', 'lifeLinkBrowserEntryIsAdded');
const filter = extractFunction('lifeLinkUnaddedDeviceApps', 'addDeviceAppToShelf');

const now = Date.now();
const records = [
  { kind:'bookmark', title:'Docs', url:'https://docs.example.com/', sourceBrowser:'Google Chrome', sourceProfile:'Profile 1', updatedAt:now },
  { kind:'history', title:'Docs editor', url:'https://www.docs.example.com/editor', sourceBrowser:'Mozilla Firefox', sourceProfile:'default-release', lastVisitedAt:now, updatedAt:now },
  { kind:'cookie', title:'Docs session', url:'https://docs.example.com/', sourceBrowser:'Microsoft Edge', sourceProfile:'Default', updatedAt:now }
];
const context = vm.createContext({
  URL, Date, Set, Map, Array, String, Number, Math,
  S: { links: [] },
  lifeLinkBrowserVaultRecords: records,
  lifeLinkBrowserLibraryRecords: () => records,
  lifeLinkDesktopApps: [{ id:'pwa-docs', name:'Docs PWA', isPwa:true, url:'https://docs.example.com/' }]
});
vm.runInContext([canonical,duplicate,normalise,library,filter].join('\n'),context);

assert.equal(context.lifeLinkBrowserCanonicalSite('https://www.example.com/path?q=1'),'example.com');
assert.equal(context.lifeLinkBrowserCanonicalSite('file:///C:/secret'),'');
assert.equal(context.lifeLinkBrowserCanonicalSite('javascript:alert(1)'),'');
assert.equal(context.lifeLinkBrowserCanonicalSite('https://user:pass@example.com'),'');
assert.equal(context.lifeLinkBrowserIsDuplicateSite('https://www.example.com/a',['https://example.com/b']),true);
assert.equal(context.lifeLinkBrowserIsDuplicateSite('https://different.example/',['https://example.com/']),false);
assert.equal(context.lifeLinkBrowserNormaliseName('Example Web App'),'example');
assert.equal(context.lifeLinkBrowserNormaliseName('Example PWA'),'example');

const installed = [
  { id:'edge', name:'Microsoft Edge' },
  { id:'notepad', name:'Notepad' },
  { id:'pwa-mail', name:'Mail PWA', isPwa:true },
  { id:'calculator', name:'Calculator' }
];
const deviceTiles = [{ id:'device:edge', localAppId:'edge' }];
const selectedIds = ['device:edge'];
assert.deepEqual(
  Array.from(context.lifeLinkUnaddedDeviceApps(installed,deviceTiles,selectedIds),app=>app.id),
  ['calculator','notepad'],
  'On device should exclude PWAs and apps already added to My apps'
);

const entries=context.lifeLinkBrowserLibraryEntries();
assert.equal(entries.length,1,'same website from multiple browser profiles and an installed PWA should merge');
assert.equal(entries[0].siteKey,'docs.example.com');
assert.equal(entries[0].isPwa,true);
assert.equal(entries[0].sources.length,3,'retain source browser profiles and installed PWA identity');
assert.equal(entries[0].recordCount,3,'merge bookmark, history and installed PWA; do not expose cookie data as ordinary library data');

assert.match(html,/id="app-tab-mine" aria-label="My apps"/);
assert.match(html,/id="app-tab-discover" aria-label="Discover"/);
assert.match(html,/id="app-tab-browser" aria-label="Browser"/);
assert.match(html,/id="app-tab-device" aria-label="On device"/);
assert.ok(html.includes('Browser Data Library'));
assert.ok(html.includes('lifeLinkBrowserImportPasswordCsv'));
assert.ok(html.includes('lifeLinkBrowserImportCookiesFile'));
assert.ok(html.includes('lifeLinkOpenDesktopApps'));
assert.equal(html.includes('lifeLinkBrowserOpenInProfile'),false);
assert.equal(html.includes('lifelink-browser-runtime-extension'),false);
assert.equal(html.includes('lifeLinkBrowserSetRuntimeAssignment'),false);
assert.match(html,/function lifeLinkBrowserRuntimeCard\(/);
assert.match(html,/function lifeLinkBrowserSiteCard\(/);
assert.match(html,/\.ll-vault-dialog-form\{display:grid/);
assert.match(html,/data-ll-reveal/);
assert.doesNotMatch(html,/\.ll-app-drawer-nav\.is-browser\{justify-content:(?:center|space-between)\}/,'Browser must use the same nav layout as the other tabs');
assert.match(html,/\.ll-app-drawer-nav\{display:grid;grid-template-columns:repeat\(4,66px\) minmax\(0,1fr\) auto auto;/,'app drawer must reserve stable positions for the four circle tabs');
assert.match(html,/\.ll-app-drawer-nav\.is-browser #app-count,[\s\S]*?visibility:hidden!important/,'Browser must preserve the same desktop nav slots while hiding auxiliary controls');
assert.match(html,/\.ll-app-drawer-nav\.is-browser\{grid-template-columns:repeat\(4,60px\);justify-content:start/,'Browser tabs must remain left anchored at tablet widths');
assert.match(html,/#app-tabs \.ll-app-drawer-nav\.is-browser \.ll-app-drawer-spacer,[\s\S]*?display:none!important/,'mobile Browser nav must not insert a wrapping spacer row');
assert.match(html,/browser\.includes\('webview2'\)/,'LifeLink WebView2 pseudo-profiles must be hidden');
assert.match(html,/name==='current'/,'Microsoft Edge Current pseudo-profile must be hidden');
assert.doesNotMatch(html,/ensureSource\('LifeLink','Personal data'\)/,'Personal data must not become a separate browser profile');
assert.match(html,/profileId:primaryProfile\?\.id\|\|''/,'manual passwords must belong to a detected browser profile');
assert.match(html,/lifeLinkBrowserImportPasswordCsv\(file,\{browser:source\.browser,profile:source\.profile/,'manual password CSV imports must target the selected browser profile');
assert.match(html,/lifeLinkBrowserVaultMergeAndSave\(protectedItems,silent\)/,'silent background imports must suppress vault status DOM updates');
assert.match(html,/ll-browser-profile-enter/,'browser profile surfaces should animate smoothly');

console.log('LifeLink browser library regression tests passed.');
