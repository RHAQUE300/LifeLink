const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const html = fs.readFileSync('index.html', 'utf8');

// The Apps renderer must bind its controls from the newly-created drawer.
// Referencing bare mine/discover/connectors/browser/device/count identifiers
// throws before any app cards or tab content can render.
const appsRendererStart = html.indexOf('function al(){');
const appsRendererEnd = html.indexOf('\nfunction ', appsRendererStart + 12);
assert.ok(appsRendererStart >= 0 && appsRendererEnd > appsRendererStart,
  'the Apps shelf renderer must remain a separately inspectable function');
const appsRenderer = html.slice(appsRendererStart, appsRendererEnd);
assert.match(appsRenderer, /tabs\.querySelectorAll\('\.ll-app-drawer-tab\[data-i\]'\)/,
  'Apps tabs must be resolved from the drawer after its markup is rendered');
assert.doesNotMatch(appsRenderer, /data-i="resources"|app-tab-resources/,
  'the Apps drawer must not expose a Resources tab');
assert.match(appsRenderer, /\['mine','discover','connectors','browser','device'\]\.includes\(U\.appTab\)/,
  'stale Resources tab state must safely fall back to My apps');
assert.ok(html.includes('grid-template-columns:repeat(5,66px)') &&
  html.includes('grid-template-columns:repeat(5,minmax(0,1fr))'),
  'the five remaining Apps tabs must fit desktop and responsive layouts');
assert.ok(html.includes('function lifeLinkSyncResourceIndexSources(') &&
  html.includes('window.LifeLinkResourceIndex'),
  'removing the Apps tab must preserve the shared Resource Index used by Bubble linking');
assert.match(appsRenderer, /const count=tabs\.querySelector\('#app-count'\)/,
  'the My Apps count must be resolved from the current drawer');
for (const staleReference of [
  /if\(mine\)/, /if\(discover\)/, /if\(connectors\)/,
  /if\(browser\)/, /if\(device\)/
]) assert.doesNotMatch(appsRenderer, staleReference,
  'the Apps renderer must not depend on undeclared tab/count globals');
const bubbleHeaderStyle = html.match(/<style id="lifelink-bubble-header-layout-v1">([\s\S]*?)<\/style>/);
assert.ok(bubbleHeaderStyle, 'Bubble headers must have an explicit resilient layout');
assert.match(bubbleHeaderStyle[1], /grid-template-columns:30px minmax\(0,1fr\) 24px/,
  'Bubble titles must retain a flexible readable column instead of collapsing to one character');
assert.match(bubbleHeaderStyle[1], /\.bub-group-count[\s\S]*?white-space:normal/,
  'Bubble counts must wrap without stealing the title column');
const match = html.match(/function lifeLinkUnaddedDeviceApps\([\s\S]*?\n\}/);
assert.ok(match, 'the shared installed-app filter must exist');
const filter = vm.runInNewContext('(()=>{' + match[0] + ';return lifeLinkUnaddedDeviceApps})()');

const localApps = [
  { id:'edge', name:'Microsoft Edge' },
  { id:'notepad', name:'Notepad' },
  { id:'calculator', name:'Calculator' },
  { id:'paint', name:'Paint' }
];
const deviceTiles = [
  { id:'device:edge', localAppId:'edge' },
  { id:'device:calculator', localAppId:'calculator' },
  { id:'device:paint', localAppId:'paint' }
];
const selectedIds = ['device:edge', 'device:paint'];
const result = filter(localApps, deviceTiles, selectedIds);
assert.deepEqual(Array.from(result, app => app.id), ['calculator', 'notepad'],
  'On this device must show only apps not explicitly added to My Apps');
assert.deepEqual(Array.from(filter(localApps, deviceTiles, []), app => app.id),
  ['calculator', 'edge', 'notepad', 'paint'],
  'unselected device tiles must remain available to add');
assert.deepEqual(Array.from(filter([], deviceTiles, selectedIds), app => app.id), [],
  'an empty inventory should stay empty');

const disclosureStyleStart = html.indexOf('<style id="lifelink-unified-disclosure-plus-minus-v1">');
assert.ok(disclosureStyleStart >= 0, 'the shared plus/minus disclosure stylesheet must exist');
const disclosureStyleEnd = html.indexOf('</style>', disclosureStyleStart);
assert.ok(disclosureStyleEnd > disclosureStyleStart, 'the disclosure stylesheet must be closed');
const disclosureCss = html.slice(disclosureStyleStart, disclosureStyleEnd);
for (const selector of [
  '#al .ll-app-tile>summary::before',
  '#al .ll-browser-site-tile>summary::before',
  '.ll-browser-source-profile>summary::before',
  '.ll-browser-library-category>summary::before'
]) {
  assert.ok(disclosureCss.includes(selector), 'plus/minus indicator must cover ' + selector);
}
assert.ok(disclosureCss.includes("content:'+'!important"), 'closed disclosures must show a plus');
assert.ok(disclosureCss.includes("content:'−'!important"), 'open disclosures must show a minus');
assert.ok(disclosureCss.includes('summary::after{content:none!important;display:none!important}'),
  'the old rotating chevron must be hidden on the updated disclosure controls');
assert.ok(disclosureCss.includes('max-width:420px') && disclosureCss.includes('max-width:620px'),
  'the disclosure indicator layout must remain defined at mobile breakpoints');


const shelfFunctionStart = html.indexOf('function appShelfRecords(){');
const shelfFunctionEnd = html.indexOf('function lifeLinkBrowserCanonicalSite', shelfFunctionStart);
assert.ok(shelfFunctionStart >= 0 && shelfFunctionEnd > shelfFunctionStart,
  'the My apps shelf record function must exist');
const shelfFunctionSource = html.slice(shelfFunctionStart, shelfFunctionEnd);
assert.ok(shelfFunctionSource.includes("return String(a.name||'').localeCompare(String(b.name||''),undefined,{sensitivity:'base',numeric:true});"),
  'My apps records must retain alphabetical, case-insensitive natural ordering when no approved layout order exists');
assert.ok(shelfFunctionSource.includes("const ai=order.indexOf(String(a.id)),bi=order.indexOf(String(b.id));"),
  'approved app-shelf ordering must override the default alphabetical order without changing app identities');
const shelfMotionStart = html.indexOf('<style id="lifelink-app-shelf-motion-v1">');
assert.ok(shelfMotionStart >= 0, 'smooth app shelf disclosure motion styles must exist');
const shelfMotionEnd = html.indexOf('</style>', shelfMotionStart);
assert.ok(shelfMotionEnd > shelfMotionStart, 'the app shelf motion stylesheet must close');
const shelfMotionCss = html.slice(shelfMotionStart, shelfMotionEnd);
assert.ok(shelfMotionCss.includes('background-color var(--ll-motion-normal) var(--ll-motion-ease)'),
  'app shelf disclosure summaries must retain smooth interactive feedback');
assert.match(html, /lifelink-disclosure-stability-v1[\s\S]*?details::details-content[\s\S]*?block-size:auto!important[\s\S]*?transition:none!important/,
  'app shelf disclosures must use the same stable native open/close behaviour as every other menu');
assert.doesNotMatch(shelfMotionCss, /block-size|::details-content/,
  'app shelf-specific styles must not override native disclosure body sizing');
assert.ok(shelfMotionCss.includes('prefers-reduced-motion:reduce'),
  'app shelf motion must respect reduced-motion preferences');

assert.ok(!html.includes('</style>\\n</head>'), 'the page must not render a stray literal \\n before the document body');

assert.ok(html.includes('function lifeLinkAppIconNode('),
  'all app and website cards must use the shared icon resolver');
assert.ok(html.includes("lifeLinkAppIconNode(app,'ll-app-tile-icon')") &&
  html.includes("lifeLinkAppIconNode(localApp,'ll-app-tile-icon')"),
  'discovery, My apps and on-device app cards must render resolved images');
assert.ok(html.includes("lifeLinkAppIconNode({localAppId:entry.localAppId,url:entry.url"),
  'browser website cards must reuse app identity and website favicon resolution');
assert.ok(html.includes('lifeLinkBrowserSourceIconNode(source.browser)'),
  'browser profile headings must use browser app icons instead of letter badges');
assert.ok(!html.includes('.slice(0,1).toUpperCase()'),
  'app and website identities must not fall back to generated initials');
assert.ok(html.includes("'/favicon.ico'") && html.includes("'/favicon.svg'"),
  'website icons must be resolved from the website origin when no supplied favicon exists');
assert.ok(html.includes("fallback.textContent='◈'"),
  'failed icon retrieval must use a neutral fallback instead of a letter');

const desktopLauncher = fs.readFileSync('desktop/LifeLink.Desktop/LocalAppLauncher.cs', 'utf8');
const deviceInventory = fs.readFileSync('desktop/LifeLink.Desktop/DeviceInventory.cs', 'utf8');
const iconExtractor = fs.readFileSync('desktop/LifeLink.Desktop/AppIconExtractor.cs', 'utf8');
const desktopWindow = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml.cs', 'utf8');
assert.ok(desktopLauncher.includes('AppIconExtractor.FromPath('),
  'configured Windows apps must export their native executable icons');
assert.ok(deviceInventory.includes('AppIconExtractor.FromAppId(') &&
  deviceInventory.includes('AppIconExtractor.FromPath('),
  'Start menu apps, installed PWAs and registered apps must export native shell icons');
assert.ok(iconExtractor.includes('SHGetFileInfo') && iconExtractor.includes('SHParseDisplayName'),
  'native app icons must be read through the Windows shell');
assert.ok(desktopWindow.includes('iconDataUri = app.IconDataUri'),
  'the desktop bridge must provide native app icons to the shared UI');




console.log('LifeLink app shelf, Resource Index and shared icon tests passed.');

assert.ok(html.includes("ll-app-tile-mode-'+(mode==='discover'?'discover':'compact')"), 'app tiles must distinguish Discover from compact shelf tiles');
assert.ok(html.includes('id="lifelink-app-title-left-align-v1"') &&
  html.includes('position:static!important') && html.includes('grid-column:2!important') &&
  html.includes('justify-items:start!important') && html.includes('text-align:left!important'),
  'app titles must sit in the text column and align to its left edge');
assert.doesNotMatch(html, /ll-app-tile-status|status\.textContent=stateText\|\|'Available'|status\.textContent='On device'/, 'app cards must not render the small status pill');
assert.doesNotMatch(html,/subtitle\.className='ll-app-tile-subtitle'|detail\.className='sub';const description=String\(app\.detail\|\|app\.url/,
  'app cards must not render app descriptions or category/description subtitles in Discover');
assert.ok(html.includes('copy.append(title);'),
  'app card headings must append the app title without a description subtitle');
assert.ok(html.includes('.ll-app-tile-mode-compact .ll-app-tile-subtitle{display:none!important}'), 'compact app tiles must hide legacy description text');


// Apps is a native desktop feature. Hosted websites and installed PWAs do not
// expose the Apps dock, route or actions.
const runtimeMatch = html.match(/function lifeLinkIsNativeDesktopRuntime\(\)\s*\{[^}]*\}/);
assert.ok(runtimeMatch, 'the shared UI must expose one native desktop runtime check');
const appsMatch = html.match(/function lifeLinkAppsAreAvailable\(\)\s*\{[^}]*\}/);
assert.ok(appsMatch, 'the shared UI must expose the Apps availability check');
const appsAvailable = ({ hostReady = false, mac = false, webview = false, pwa = false, iosPwa = false } = {}) => {
  const context = {
    lifeLinkDesktopHostReady: hostReady,
    window: {
      __LIFELINK_NATIVE_MAC__: mac,
      chrome: webview ? { webview: { postMessage() {} } } : undefined,
      matchMedia: () => ({ matches: pwa }),
      navigator: { standalone: iosPwa }
    }
  };
  return vm.runInNewContext(runtimeMatch[0] + ';' + appsMatch[0] + '; lifeLinkAppsAreAvailable()', context);
};
assert.equal(appsAvailable(), false, 'ordinary hosted website must not expose Apps');
assert.equal(appsAvailable({ pwa: true }), false, 'installed Chromium PWA must not expose Apps');
assert.equal(appsAvailable({ iosPwa: true }), false, 'installed iOS PWA must not expose Apps');
assert.equal(appsAvailable({ hostReady: true }), true, 'Windows desktop must retain Apps after its host handshake');
assert.equal(appsAvailable({ webview: true }), true, 'Windows WebView2 must be detected before its host handshake');
assert.equal(appsAvailable({ mac: true }), true, 'the packaged macOS desktop shell must retain Apps');
assert.ok(!html.includes('data-r="apps" href="#/apps"'),
  'the Apps dock link must not be present in the shared web markup');
assert.ok(html.includes("link.dataset.r='apps'") && html.includes('lifeLinkUpdateAppsNavigation()'),
  'the Apps dock link must be added dynamically only where Apps are available');
const enterAppStart = html.indexOf('function enterApp(msg){');
const enterAppBlock = enterAppStart >= 0 ? html.slice(enterAppStart, enterAppStart + 1200) : '';
assert.ok(enterAppBlock.includes('lifeLinkUpdateAppsNavigation();'),
  'the Apps dock entry must be restored after login and session entry');
assert.ok((html.split('lifeLinkUpdateAppsNavigation();').length - 1) >= 3,
  'the Apps dock entry must be reconciled at host-ready, login and authenticated render');
assert.ok(html.includes("const appsRouteBlocked=r==='apps'&&!lifeLinkAppsAreAvailable()"),
  'the Apps route must redirect only where Apps are unavailable');
assert.ok(/function al\(\)\s*\{\s*if\(!lifeLinkAppsAreAvailable\(\)\)return;/.test(html),
  'the app shelf renderer must be disabled only where Apps are unavailable');
assert.ok(html.includes("llShortcut('Digit4','4')"),
  'Alt+4 must open Apps on native desktop and Recovery on hosted website and installed PWA');
assert.ok(html.includes("lifeLinkAppsAreAvailable()&&llShortcut('Digit5','5')"),
  'Alt+5 must remain a Recovery shortcut only on native desktop where Apps uses Alt+4');
assert.ok(html.includes("shortcut=lifeLinkAppsAreAvailable()?'Alt+5':'Alt+4'"),
  'the Recovery dock tooltip and accessibility shortcut must match the active runtime');
assert.ok(html.includes("!lifeLinkAppsAreAvailable()&&/^(?:apptab|appadd|appremove|appopen|appweb|appcustom|apporganise|apporganiseundo|apporganisehistory|deviceappadd|deviceimportall|devicerescan|desktopopen|resourcefilter|resourceopen|resourceadd|resourcelink|resourceunlink|resourcerename|resourcesuggestionaccept|resourcesuggestiondismiss|resourcerelationadd|resourcerelationremove|resourcerelationaccept|resourcerelationdismiss)$/"),
  'app shelf actions must be rejected outside the native desktop runtime');
const macShell = fs.readFileSync('macos/LifeLinkMac/LifeLinkMac.swift', 'utf8');
assert.ok(macShell.includes('window.__LIFELINK_NATIVE_MAC__ = true;'),
  'the native macOS shell must identify itself to the shared UI');


// Browser shelf entry motion must remain scoped to its rendered sections and
// preserve the user's reduced-motion preference.
assert.ok(html.includes('id="lifelink-smooth-disclosure-motion-v2"'),
  'the shared smooth disclosure motion stylesheet must be present.');
assert.ok(html.includes('.ll-browser-profiles-panel.ll-browser-profiles-entered .ll-browser-profiles-heading') &&
  html.includes('.ll-browser-profiles-panel.ll-browser-profiles-entered .ll-browser-profile-stack'),
  'the Browser tab heading and profile/library tile must enter smoothly.');
assert.ok(html.includes('prefers-reduced-motion:reduce') &&
  html.includes('ll-browser-profiles-panel.ll-browser-profiles-entered .ll-browser-profile-stack'),
  'the Browser shelf animation must respect reduced motion.');


// Installed Chromium PWAs must expose their verified manifest start URL so
// LifeLink can open the exact installed web app in its native WebView2 surface.
const pwaInventorySource = fs.readFileSync('desktop/LifeLink.Desktop/DeviceInventory.cs','utf8');
const pwaLauncherSource = fs.readFileSync('desktop/LifeLink.Desktop/LocalAppLauncher.cs','utf8');
assert.ok(pwaInventorySource.includes('ResolveInstalledPwaStartUrl'),
  'installed PWA discovery must resolve a verified web launch URL');
assert.ok(pwaInventorySource.includes('Web Applications') && pwaInventorySource.includes('start_url'),
  'PWA resolution must read the installed browser manifest, not guess from an app name');
assert.ok(pwaInventorySource.includes('IsSafeHttpUrl(resolved.AbsoluteUri)'),
  'resolved PWA destinations must be restricted to safe HTTP(S) URLs');
assert.ok(pwaInventorySource.includes('GetString(entry, "AppId")') && pwaInventorySource.includes('GetString(entry, "StartUrl")'),
  'PWA shortcut identity and explicit app URL must be retained');
assert.ok(pwaLauncherSource.includes('JsonPropertyName("startUrl")'),
  'the native app catalogue must expose the resolved URL to the web app');
assert.ok(html.includes("startUrl:String(app.startUrl||app.StartUrl||'')"),
  'the LifeLink app catalogue must retain the native PWA start URL');
assert.ok(html.includes("url:local.startUrl||(local.isPwa?'':(web?.url||'')),startUrl:local.startUrl||''"),
  'a PWA tile must retain its installed start URL as its web destination');
assert.ok(html.includes("setAppLaunchPreference(tile.id,{mode:tile.url?'web':'desktop'"),
  'a PWA with a verified web destination must default to its embedded web launch mode');

assert.ok(html.includes('async function lifeLinkAppShelfOrganise()'),'My Apps must provide a user-triggered AI organiser');
assert.ok(html.includes("webSearch:false,timeout:45000"),'App organisation must use the existing free-only LifeLink AI route without web search');
assert.ok(html.includes("askConfirm('Smart Organise My Apps'"),'app metadata must be permission-gated before AI analysis');
assert.ok(html.includes("askConfirm('Review app layout'"),'AI layout changes must be previewed and approved before applying');
assert.ok(html.includes('function lifeLinkAppShelfParsePlan(raw,apps)') && html.includes('The AI layout did not include every app exactly once.'),'AI plans must be validated against the exact existing app IDs before applying');
assert.ok(html.includes('S.appShelfAudit.push(') && html.includes('function lifeLinkAppShelfUndo()'),'app layout changes must be auditable and undoable');
assert.ok(html.includes('S.appShelfOverrides=JSON.parse(JSON.stringify(entry.before?.overrides||{}))'),'undo must restore the exact prior category overrides');
assert.ok(html.includes('S.appShelfOrder=Array.isArray(entry.before?.order)?entry.before.order.map(String):[]'),'undo must restore the exact prior app order');
assert.ok(html.includes('function lifeLinkAppShelfHistoryPanel(grid)') && html.includes('data-a="apporganisehistory"'),'My Apps must expose a reviewable app-layout history');
assert.ok(html.includes('override=S.appShelfOverrides?.[String(id)]||{}'),'the app shelf must apply only approved category overrides');


// Execute the actual AI layout validator, not just a source-level presence check.
const organiserStart = html.indexOf('const LIFE_LINK_APP_SHELF_CATEGORIES=');
const organiserEnd = html.indexOf('async function lifeLinkAppShelfOrganise()', organiserStart);
assert.ok(organiserStart >= 0 && organiserEnd > organiserStart, 'the app-shelf plan validator must be extractable');
const organiserContext = {};
vm.runInNewContext(html.slice(organiserStart, organiserEnd) + '\nglobalThis.parseAppShelfPlan=lifeLinkAppShelfParsePlan;', organiserContext);
const organiserApps = [{id:'mail'},{id:'calendar'}];
const validOrganiserPlan = organiserContext.parseAppShelfPlan(JSON.stringify({apps:[
  {id:'mail',category:'Communication',order:0},
  {id:'calendar',category:'Productivity',order:1}
]}), organiserApps);
assert.deepEqual(Array.from(validOrganiserPlan).map(item=>[item.id,item.category,item.order]),[
  ['mail','Communication',0],['calendar','Productivity',1]
]);
assert.throws(()=>organiserContext.parseAppShelfPlan(JSON.stringify({apps:[
  {id:'mail',category:'Communication',order:0},
  {id:'calendar',category:'Productivity',order:0}
]}),organiserApps),/invalid app, category or order|duplicated app position/,'duplicate positions must be rejected');
assert.throws(()=>organiserContext.parseAppShelfPlan(JSON.stringify({apps:[
  {id:'mail',category:'Communication',order:0},
  {id:'calendar',category:'Productivity',order:2}
]}),organiserApps),/contiguous/,'non-contiguous positions must be rejected');
assert.throws(()=>organiserContext.parseAppShelfPlan(JSON.stringify({apps:[
  {id:'mail',category:'Paid subscription',order:0},
  {id:'calendar',category:'Productivity',order:1}
]}),organiserApps),/invalid app, category or order/,'unknown categories must be rejected');
assert.ok(html.includes("const safeApps=apps.map((app,index)=>({id:String(app.id),name:String(app.name||'App').slice(0,100),category:String(app.category||'Other').slice(0,80),description:String(app.detail||app.description||'').slice(0,160),currentOrder:index}))"),
  'the AI organiser must send only app identity and short descriptive metadata, never URLs or account content');

assert.doesNotMatch(html,/AI suggestions are previewed before applying|Only app names, categories and short descriptions are shared; app URLs, credentials and connected account contents are excluded|Protect sensitive browser data with a private passphrase|Connected Gmail, Outlook and task lists are checked every 10 seconds while LifeLink is open|Calm, understated interaction sounds designed to stay out of the way/,
  'the Apps shelf and Settings must not render muted explanatory paragraphs');
assert.ok(html.includes("description:String(app.detail||app.description||'').slice(0,160)"),
  'short app descriptions must remain available to AI organisation');

assert.doesNotMatch(html,/AI suggestions are previewed before applying|Only app names, categories and short descriptions are shared; app URLs, credentials and connected account contents are excluded|Protect sensitive browser data with a private passphrase|Connected Gmail, Outlook and task lists are checked every 10 seconds while LifeLink is open|Calm, understated interaction sounds designed to stay out of the way/,
  'the Apps shelf and Settings must not render muted explanatory paragraphs');
assert.ok(html.includes("description:String(app.detail||app.description||'').slice(0,160)"),
  'short app descriptions must remain available to AI organisation');
