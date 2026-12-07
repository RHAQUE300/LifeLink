const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const html = fs.readFileSync('index.html', 'utf8');
const desktop = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml.cs', 'utf8');
const inventory = fs.readFileSync('desktop/LifeLink.Desktop/DeviceInventory.cs', 'utf8');
const protocol = fs.readFileSync('desktop/LifeLink.Desktop/DesktopProtocolRouter.cs', 'utf8');
const vault = fs.readFileSync('lifelink-browser-vault.js', 'utf8');

// The destructive global cleanup must not return: it previously cleared user
// notifications and recent activity on every account during its migration.
assert.equal(html.includes('runGlobalActivityCleanup'), false);
assert.match(html, /const save=\(\)=>\{[\s\S]*?persistAccounts\(\)/);
assert.match(html, /addEventListener\('pagehide'/);
assert.match(html, /visibilitychange'[\s\S]*?save\(\)/);

// Exercise the real save/persist functions with a small account fixture. This
// catches regressions where edits stop reaching the durable account record.
const persistStart = html.indexOf('function persistAccounts(){');
const persistEnd = html.indexOf('\n\nconst U=', persistStart);
assert.ok(persistStart >= 0 && persistEnd > persistStart);
const persistSource = html.slice(persistStart, persistEnd);
const savedValues = new Map();
let storageBlocked = false;
const saveContext = vm.createContext({
  JSON, String, Object,
  currentEmail: 'autosave@example.com',
  userAccounts: { 'autosave@example.com': { pass:'test', data:null } },
  S: { loggedIn:true, tasks:[{id:'task-1',title:'Autosave check'}], notes:[{id:'note-1',body:'Persist this'}] },
  cloneData: value => JSON.parse(JSON.stringify(value)),
  scheduleCloudWorkspaceSync() {},
  toast(message) { this.lastToast = message; },
  localStorage: {
    setItem(key,value) { if(storageBlocked)throw new Error('quota'); savedValues.set(key,String(value)); },
    getItem(key) { return savedValues.has(key)?savedValues.get(key):null; }
  },
  window: { addEventListener() {} },
  document: { addEventListener() {} }
});
vm.runInContext(persistSource + '\\nglobalThis.testSave=save;', saveContext);
assert.equal(saveContext.testSave(), true);
const persisted = JSON.parse(savedValues.get('lifelink.accounts'));
assert.equal(persisted['autosave@example.com'].data.tasks[0].title, 'Autosave check');
assert.equal(persisted['autosave@example.com'].data.notes[0].body, 'Persist this');
storageBlocked = true;
assert.equal(saveContext.persistAccounts(), false, 'storage errors must be reported, not claimed as saved');

// Exercise the non-sensitive browser library store. Sensitive kinds must never
// be written to the ordinary localStorage collection.
const canonicalStart = html.indexOf('function lifeLinkBrowserCanonicalSite(');
const canonicalEnd = html.indexOf('function lifeLinkBrowserIsDuplicateSite(', canonicalStart);
const publicStart = html.indexOf("const LIFELINK_BROWSER_PUBLIC_PREFIX=");
const publicEnd = html.indexOf('function lifeLinkBrowserLibraryRecords(', publicStart);
assert.ok(canonicalStart >= 0 && canonicalEnd > canonicalStart);
assert.ok(publicStart >= 0 && publicEnd > publicStart);
const canonical = html.slice(canonicalStart, canonicalEnd);
const publicStore = html.slice(publicStart, publicEnd);
const values = new Map();
const localStorage = {
  getItem: key => values.has(key) ? values.get(key) : null,
  setItem: (key, value) => values.set(key, String(value))
};
const context = vm.createContext({
  URL, Map, Array, String, Number, JSON, Math,
  currentEmail: 'test@example.com', S: { ownerEmail: 'test@example.com' },
  localStorage, console: { warn() {} }
});
vm.runInContext(canonical + publicStore, context);
const count = context.lifeLinkBrowserPublicMerge([
  { id:'bookmark-1', kind:'bookmark', title:'Docs', url:'https://docs.example.com/', folder:'Favourites', updatedAt:1 },
  { id:'tab-1', kind:'tab', title:'News', url:'https://news.example.com/', folder:'Active WebView2', updatedAt:2 },
  { id:'secret-history', kind:'history', title:'Private history', url:'https://private.example.com/', updatedAt:3 },
  { id:'secret-cookie', kind:'cookie', title:'Session', url:'https://private.example.com/', value:'secret', updatedAt:4 }
]);
assert.equal(count, 2, 'only bookmarks, tabs and download references belong in the ordinary library store');
const ordinary = context.lifeLinkBrowserPublicRead();
assert.equal(ordinary.length, 2);
assert.ok(ordinary.every(item => ['bookmark','tab','download'].includes(item.kind)));
assert.ok(!JSON.stringify(ordinary).includes('secret'));
assert.equal(context.lifeLinkBrowserPublicMerge([
  { id:'bookmark-2', kind:'bookmark', title:'Docs updated', url:'https://docs.example.com/', folder:'Favourites', updatedAt:9 }
]), 2, 'same-site bookmark updates should merge without duplicates');

// The visible library must expose the eight requested categories and the shared
// passphrase lock; the native importer must not write a second DPAPI vault.
for (const category of [
  'Bookmarks & favourites', 'Browsing history', 'Open tabs & sessions', 'Downloads',
  'Saved passwords', 'Cookies & website sessions', 'Autofill & personal information',
  'Payment information'
]) assert.ok(html.includes(category), 'missing library category: ' + category);
assert.match(html, /function lifeLinkBrowserRecordHistory[\s\S]*?if\(!lifeLinkBrowserVaultKey\|\|!/);
assert.ok(html.includes('lifeLinkBrowserRecordHistory'));
assert.ok(html.includes('lifeLinkBrowserRecordActiveTab'));
assert.ok(html.includes('lifeLinkBrowserRecordDownload'));
assert.ok(html.includes('lifeLinkBrowserSaveBookmark'));
assert.match(inventory, /ReadChromiumDownloads[\\s\\S]*?\"download\"/);
assert.ok(html.includes('lifeLinkOpenDesktopApps'));
assert.ok(html.includes('Website destinations always open inside LifeLink WebView2'));
assert.equal(html.includes('The browser renders its own window'), false);
const openBrowserStart=html.indexOf('async function openBrowser(');
const openBrowserEnd=html.indexOf('async function retryNativePagePreview(',openBrowserStart);
assert.ok(openBrowserStart>=0&&openBrowserEnd>openBrowserStart);
const openBrowserSource=html.slice(openBrowserStart,openBrowserEnd);
assert.ok(openBrowserSource.includes("type:'lifelink.openWebApp'"));
assert.equal(openBrowserSource.includes('lifeLinkBrowserOpenInProfile'),false,'website navigation must not launch external browser profiles');
assert.ok(html.includes('lifeLinkBrowserImportPasswordCsv'));
assert.ok(html.includes('lifeLinkBrowserImportCookiesFile'));

// The native browser must keep web links and popups in the existing WebView2
// surface, and the Apps handoff must be a registered per-user LifeLink URI.
assert.match(desktop, /private void HandlePopupRequest[\\s\\S]*?Dispatcher\\.BeginInvoke\\(\\(\\) => AppView\\.CoreWebView2\\?\\.Navigate\\(target\\.AbsoluteUri\\)/);
assert.match(desktop, /private void Back_Click[\\s\\S]*?ReturnToLifeLink\(\)/);\nassert.match(desktop, /private void Bookmark_Click/);
assert.match(desktop, /DesktopProtocolRouter\.IsSupportedLaunchUri/);
assert.equal(desktop.includes('BrowserVault.Store('), false);
assert.match(protocol, /lifelink:\/\/open\/apps/);
assert.match(protocol, /Registry\.CurrentUser\.CreateSubKey/);
assert.match(vault, /'autofill','payment'/);

console.log('LifeLink native browser runtime and data library regression tests passed.');
