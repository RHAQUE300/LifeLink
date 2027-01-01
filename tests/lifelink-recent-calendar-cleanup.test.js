const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const html = fs.readFileSync('index.html', 'utf8');
const desktop = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml.cs', 'utf8');

const runtimeMatch = html.match(/function lifeLinkIsNativeDesktopRuntime\(\)\s*\{[^}]*\}/);
const recentsMatch = html.match(/function lifeLinkRecentsAreAvailable\(\)\s*\{[^}]*\}/);
assert.ok(runtimeMatch && recentsMatch, 'Recents must share the native desktop runtime gate.');
const recentsAvailable = ({ hostReady = false, mac = false, webview = false, pwa = false, iosPwa = false } = {}) => {
  const context = {
    lifeLinkDesktopHostReady: hostReady,
    window: {
      __LIFELINK_NATIVE_MAC__: mac,
      chrome: webview ? { webview: { postMessage() {} } } : undefined,
      matchMedia: () => ({ matches: pwa }),
      navigator: { standalone: iosPwa }
    }
  };
  return vm.runInNewContext(runtimeMatch[0] + ';' + recentsMatch[0] + '; lifeLinkRecentsAreAvailable()', context);
};
assert.equal(recentsAvailable(), false, 'hosted website must not expose Recents.');
assert.equal(recentsAvailable({ pwa: true }), false, 'installed Chromium PWA must not expose Recents.');
assert.equal(recentsAvailable({ iosPwa: true }), false, 'installed iOS PWA must not expose Recents.');
assert.equal(recentsAvailable({ hostReady: true }), true, 'LifeLink Desktop must retain Recents.');
assert.equal(recentsAvailable({ webview: true }), true, 'WebView2 must retain Recents before the host handshake.');
assert.equal(recentsAvailable({ mac: true }), true, 'macOS desktop must retain Recents.');
assert.match(html, /function recentlyOpenedHtml\(expanded=false\)\{\s*if\(!lifeLinkRecentsAreAvailable\(\)\)return '';/,
  'the Recents card must not render outside LifeLink Desktop.');
assert.match(html, /function recordRecentlyOpened\(item\)\{\s*if\(!lifeLinkRecentsAreAvailable\(\)/,
  'recent-item tracking must be disabled outside LifeLink Desktop.');
assert.match(html, /function persistRecentWebsiteSnapshot\(message\)\{\s*if\(!lifeLinkRecentsAreAvailable\(\)/,
  'recent website snapshots must not be captured outside LifeLink Desktop.');
assert.match(html, /id="lifelink-recents-settings-card" class="glass card" style="\$\{lifeLinkRecentsAreAvailable\(\)\?'':'display:none'\}"/,
  'Recents snapshot settings must be hidden outside LifeLink Desktop.');

assert.doesNotMatch(html, /File handling &amp; privacy/, 'The composer privacy/file-handling collapsible must be gone.');
assert.match(html, /id="lifelink-recent-snapshots"/, 'Settings must expose the Recents snapshots switch.');
assert.match(html, /function recentSnapshotStorageKey\(\)/, 'Snapshots must have a device-local storage namespace.');
assert.match(html, /localStorage\.removeItem\(recentSnapshotStorageKey\(\)\)/, 'Turning snapshots off must delete the local preview cache.');
assert.match(desktop, /CapturePreviewAsync\(CoreWebView2CapturePreviewImageFormat\.Jpeg/, 'Desktop must capture the real WebView2 viewport.');
assert.match(html, /lifelink\.recentWebsiteSnapshot/, 'The captured viewport must be routed to Recents.');
assert.match(html, /const navigated=lpeSafePageUrl\(message\.url,location\.href\);[\s\S]*?lifeLinkBrowserRecordHistory\(navigated,message\.title\|\|''\)/, 'Every successful and safe WebView2 navigation must enter encrypted browser history when unlocked.');
assert.match(html, /let lifeLinkBrowserPendingHistory=\[\]/, 'Locked-session visits must be held in memory until the Vault can encrypt them.');
assert.match(html, /lifeLinkBrowserPendingHistory\.push\(record\)/, 'Every WebView2 navigation must create a history record even while the Vault is locked.');
assert.match(html, /async function lifeLinkBrowserFlushPendingHistory\(\)/, 'Pending visits must be flushed to the encrypted browser Vault.');
assert.match(html, /lifeLinkBrowserVaultQueueMergeAndSave\(batch\)/, 'Pending visits must use the encrypted Vault writer.');
assert.match(html, /void lifeLinkBrowserFlushPendingHistory\(\)\.catch/, 'Vault unlock and creation must automatically flush pending visits.');
assert.match(html, /lifeLinkBrowserPendingHistory\.length>500/, 'The in-memory pending history queue must be bounded.');
assert.doesNotMatch(html, /localStorage\.setItem\([^\n]*lifeLinkBrowserPendingHistory/, 'Locked-session history must not be persisted as plaintext.');
assert.match(html, /recent-open-preview[^}]*border-radius:/, 'Recents previews must use rounded thumbnail shapes.');
assert.match(html, /details\.recent-open-disclosure[^]*recent-open-item:is\(:hover,:active,:focus,:focus-visible\)[^]*\.recent-open-copy b[^]*color:var\(--tx\)!important/, 'First-row snapshot labels must stay neutral while their nested buttons are hovered, active, or focused.');
assert.match(html, /recent-open-item:is\(:hover,:active,:focus,:focus-visible\)[^]*-webkit-text-fill-color:var\(--tx\)!important[^]*text-shadow:none!important/, 'First-row snapshot text must override inherited button text-fill, filters, and text-shadow effects.');
assert.match(html, /const passiveCalendarFeedback=[\s\S]*?\.filter\(item=>item&&aiOrganiserSourceAllowed\(\{service:item\.service\|\|"LifeLink Calendar",kind:"event"\}\)&&item\.trackable===true&&item\.status===\"open\"/, 'Only permitted, still-open optional calendar activities may become passive ignored-after-exposure feedback.');
assert.match(html, /const explicitCalendarFeedback=[\s\S]*?\[\"completed\",\"dismissed\"\]/, 'Explicit calendar completion and dismissal must remain distinct AI feedback outcomes.');
assert.doesNotMatch(html, /Monthly task outcomes|Chart display controls|task-period-selector|taskchartseries|taskchartanimation|taskchartcollision/, 'Monthly outcomes and graph controls must be removed.');
const taskStatsStart = html.indexOf('function taskStatsHtml(){');
const taskStatsEnd = html.indexOf("document.addEventListener('toggle'", taskStatsStart);
assert.ok(taskStatsStart >= 0 && taskStatsEnd > taskStatsStart, 'Task Outcomes renderer must be present.');
const taskStatsSource = html.slice(taskStatsStart, taskStatsEnd);
assert.doesNotMatch(taskStatsSource, /taskOutcomeChart\('(daily|weekly|monthly)'\)|Daily task outcomes|Weekly task outcomes|task-outcomes-chart-section/, 'Daily and weekly graphs must be removed from Home.');
assert.doesNotMatch(taskStatsSource, /Overall stats · expand for today/, 'The overall-stats helper line must be removed.');
assert.match(taskStatsSource, /Open \/ on track/, 'The Open / on track metric must remain visible.');
assert.match(taskStatsSource, /taskCalendarActivitiesHtml\(\)/, 'Calendar activities must be inside the Task Outcomes disclosure.');
assert.match(html, /<details class="recent-open-disclosure"/, 'Recents must collapse to a single disclosure row.');
assert.match(html, /function refreshRecentlyOpenedDaily\(\)/, 'Recents must refresh its persisted list once daily.');
assert.match(html, /lifeLinkBrowserVaultRecords\)/, 'Daily Recents refresh must reconcile against encrypted WebView2 history.');
assert.match(html, /visit\.sourceBrowser!=='LifeLink WebView2'/, 'Recents must import only native LifeLink WebView2 history records.');
assert.match(html, /if\(vaultUnlocked\)\{try\{localStorage\.setItem\(key,today\)/, 'A locked vault must not suppress the later daily history reconciliation.');
assert.match(html, /S\?\.ownerEmail\|\|S\?\.email\|\|S\?\.user\?\.email/, 'Daily Recents refresh state must be isolated by account.');
assert.match(html, /function refreshRecentOpenCard\(\)/, 'Recents refresh must preserve the dropdown state.');
assert.match(desktop, /imageJpegBase64 = Convert\.ToBase64String\(stream\.ToArray\(\)\)/, 'Screenshots must be sent as actual captured JPEG pixels.');
assert.match(desktop, /snapshotId = Guid\.NewGuid\(\)\.ToString\("N"\)/, 'Each WebView2 screenshot needs a unique snapshot id.');
assert.match(html, /const scale=Math\.min\(1,640\/image\.naturalWidth,360\/image\.naturalHeight\)/, 'Saved screenshots must retain a useful thumbnail resolution.');
const autofillStart = desktop.indexOf('private async Task FillWebsiteAutofillAsync');
const autofillEnd = desktop.indexOf('private async void ImportBrowserData', autofillStart);
assert.ok(autofillStart >= 0 && autofillEnd > autofillStart, 'Native autofill method must remain present.');
const autofillSource = desktop.slice(autofillStart, autofillEnd);
assert.match(autofillSource, /candidates\.filter\(el => !changed\.has\(el\) && matches\(el,item\.field\)\)/, 'One Fill click must fill every matching field.');
assert.match(autofillSource, /dispatchEvent\(new Event\('input'/, 'Autofill must notify website frameworks that values changed.');
assert.match(autofillSource, /Deliberately do not submit, click, navigate, or synthesize Enter/, 'Autofill must leave submission to the user.');
assert.doesNotMatch(autofillSource, /requestSubmit\(|\.submit\(|KeyboardEvent\(['"]keydown|keyCode\s*[:=]\s*13/, 'Autofill must never submit a form or synthesize Enter.');
assert.match(html, /lifelink\.ai\.first-use\.v1\./, 'First-use AI approval must persist per signed-in account.');
assert.match(html, /localStorage\.getItem\(key\)==='true'/, 'Accepted AI notice must not reappear after reopening LifeLink.');

const reminderStart = html.indexOf('function checkTaskCalendarReminders(){');
const reminderEnd = html.indexOf('\nlet recoveryAlertTimer=', reminderStart);
assert.ok(reminderStart >= 0 && reminderEnd > reminderStart, 'Calendar reminder function must remain testable.');
const reminderSource = html.slice(reminderStart, reminderEnd);
const compilationKeyStart = html.indexOf('function calendarNotificationCompilationKey(');
const compilationKeyEnd = html.indexOf('\nfunction notificationCompilationKey', compilationKeyStart);
assert.ok(compilationKeyStart >= 0 && compilationKeyEnd > compilationKeyStart,
  'Calendar reminder compilation helper must remain independently testable.');
const compilationKeySource = html.slice(compilationKeyStart, compilationKeyEnd);

const nowMs = new Date(2026, 11, 19, 12, 30, 30).getTime();
class FixedDate extends Date {
  constructor(...args) { super(...(args.length ? args : [nowMs])); }
  static now() { return nowMs; }
}
const pad = value => String(value).padStart(2, '0');
const dateKey = new FixedDate().getFullYear() + '-' + pad(new FixedDate().getMonth() + 1) + '-' + pad(new FixedDate().getDate());
const timeAt = offsetMinutes => {
  const d = new FixedDate(nowMs + offsetMinutes * 60000);
  return pad(d.getHours()) + ':' + pad(d.getMinutes());
};
const dayKey = d => d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate());
const pastStart = new FixedDate(nowMs - 2 * 60000);
const oldStart = new FixedDate(nowMs - 25 * 60 * 60000);
const pushed = [];
const context = vm.createContext({
  Date: FixedDate, Math, Number, String, Array, Object, Map, Set, JSON, RegExp,
  S: {
    loggedIn: true,
    p: { nTasks: false, nCal: true },
    tasks: [],
    events: [
      { id:'local-started', title:'Local event just started', date:dateKey, time:timeAt(-2) },
      { id:'local-future', title:'Local future event', date:dateKey, time:timeAt(60) },
      { id:'local-old', title:'Old local event', date:dayKey(oldStart), time:timeAt(-25*60) }
    ],
    notifs: [],
    reminderLog: {}
  },
  googleCalendarEvents: [
    { id:'google-started', summary:'Google event just started', start:{dateTime:pastStart.toISOString()}, htmlLink:'https://calendar.google.com/' }
  ],
  googleEventDay(event) { return String(event.start?.dateTime || event.start?.date || '').slice(0,10); },
  googleEventTime(event) { return String(event.start?.dateTime || '').slice(11,16); },
  googleEventStart(event) { return String(event.start?.dateTime || ''); },
  googleCalendarEventKey(event) { return String(event?._lifeLinkGoogleAccountId || '') + ':' + String(event?.id || ''); },
  ymd(date) { return dayKey(date); },
  isDate(value) { return /^\d{4}-\d{2}-\d{2}$/.test(String(value)); },
  uid() { return 'notification-' + (pushed.length + 1); },
  pushLifeLinkNotification(notification) { pushed.push(notification); },
  console
});
vm.runInContext(compilationKeySource + '\n' + reminderSource + '\ncheckTaskCalendarReminders(); checkTaskCalendarReminders();', context);
assert.equal(pushed.length, 2, 'A reminder must fire for a local and Google event which has reached its scheduled time.');
assert.ok(pushed.some(item => item.content.includes('Local event just started')));
assert.ok(pushed.some(item => item.content.includes('Google event just started')));
assert.ok(!pushed.some(item => item.content.includes('Local future event')), 'Future events must not notify early.');
assert.ok(!pushed.some(item => item.content.includes('Old local event')), 'Reminders older than 24 hours must not replay.');
assert.equal(Object.keys(context.S.reminderLog).filter(key => key.startsWith('calendar:event:')).length, 2, 'Each due calendar reminder must be deduplicated.');


const storageMaintenance = fs.readFileSync('desktop/LifeLink.Desktop/WebView2StorageMaintenance.cs', 'utf8');
assert.match(storageMaintenance, /TimeSpan\.FromDays\(7\)/, 'WebView2 storage cleanup must be weekly');
assert.match(storageMaintenance, /TimeSpan\.FromDays\(90\)/, 'browser history must retain the most recent 90 days');
assert.match(storageMaintenance, /TimeSpan\.FromMinutes\(5\)/, 'maintenance must wait for five minutes of system inactivity');
assert.match(storageMaintenance, /CoreWebView2BrowsingDataKinds\.DiskCache/, 'maintenance must clear the disposable HTTP disk cache');
assert.match(storageMaintenance, /CoreWebView2BrowsingDataKinds\.BrowsingHistory/, 'maintenance must prune old browsing history');
assert.doesNotMatch(storageMaintenance, /CoreWebView2BrowsingDataKinds\.(?:AllProfile|AllSite|AllDomStorage|ServiceWorkers|CacheStorage|IndexedDb|LocalStorage|Cookies|PasswordAutosave)/,
  'maintenance must preserve service workers, CacheStorage, cookies, credentials, and persistent site databases');
assert.match(desktop, /pruneRecentWebsiteSnapshots\(\)/, 'native maintenance must also expire old Recents webpage screenshots');
assert.match(html, /function pruneRecentWebsiteSnapshots\(\)/, 'Recents must expose a safe local snapshot-retention routine');
assert.match(html, /90\*24\*60\*60\*1000/, 'Recents snapshots must expire after 90 days');

const snapshotStart = html.indexOf('function recentSnapshotStorageKey(){');
const snapshotEnd = html.indexOf('function recentSnapshotFor(item){', snapshotStart);
assert.ok(snapshotStart >= 0 && snapshotEnd > snapshotStart, 'Recents snapshot storage helpers must be independently testable.');
const snapshotHelpers = html.slice(snapshotStart, snapshotEnd);
const fixedNow = new Date('2026-12-26T00:00:00Z').getTime();
const snapshotKey = 'lifelink.recent-snapshots.v1.test%40example.com';
const snapshotStore = {
  'https://old.example/': { dataUrl: 'data:image/jpeg;base64,old', capturedAt: fixedNow - 91 * 86400000 },
  'https://fresh.example/': { dataUrl: 'data:image/jpeg;base64,fresh', capturedAt: fixedNow - 30 * 86400000 }
};
const localStore = new Map([[snapshotKey, JSON.stringify(snapshotStore)]]);
const snapshotContext = vm.createContext({
  currentEmail: 'test@example.com',
  S: { email: 'test@example.com' },
  Date: class extends Date { static now() { return fixedNow; } },
  localStorage: {
    getItem(key) { return localStore.get(key) ?? null; },
    setItem(key, value) { localStore.set(key, value); },
    removeItem(key) { localStore.delete(key); }
  },
  encodeURIComponent, String, Object, JSON, Number
});
vm.runInContext(snapshotHelpers + '; globalThis.pruneResult = pruneRecentWebsiteSnapshots();', snapshotContext);
const prunedSnapshots = JSON.parse(localStore.get(snapshotKey));
assert.equal(snapshotContext.pruneResult.removed, 1, 'Recents maintenance must remove snapshots older than 90 days.');
assert.ok(!prunedSnapshots['https://old.example/'], 'An expired webpage preview must be removed from local storage.');
assert.ok(prunedSnapshots['https://fresh.example/'], 'A recent webpage preview must remain available.');

console.log('LifeLink Recents snapshot retention, calendar visibility, and scheduled-reminder regressions passed.');
