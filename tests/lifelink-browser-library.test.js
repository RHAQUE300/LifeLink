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
assert.doesNotMatch(html,/data-ll-reveal/,'the Browser Vault prompt must not include passphrase Show/Hide controls');
assert.doesNotMatch(html,/Your app shelf contains only apps you have added and accounts you have connected\./,'the obsolete Apps page introduction must be removed');
assert.ok(html.includes('id="apps-page-description" class="sub" hidden'), 'the empty description slot must stay hidden and leave no gap');
assert.ok(html.includes('grid-template-columns:repeat(auto-fill,minmax(min(100%,280px),1fr))!important'), 'My apps cards must use a readable minimum width');
assert.ok(html.includes('inset:0!important;left:0!important;top:0!important;') &&
  html.includes('justify-content:center!important') && html.includes('padding:0 56px!important') &&
  html.includes('text-align:center!important'), 'app titles must be centred using a full-card overlay with symmetric clearance');
assert.doesNotMatch(html,/ll-app-tile-status/,'app cards must not render a status pill');
assert.doesNotMatch(html,/subtitle\.className='ll-app-tile-subtitle'|detail\.className='sub';const description=String\(app\.detail\|\|app\.url/,
  'Discover cards must not render app descriptions');
assert.ok(html.includes('#al .ll-app-tile>summary::after{grid-column:3;grid-row:1/span 2;'), 'the app tile chevron must have its own narrow column');
assert.match(html,/\.ll-app-drawer-nav\{display:flex;align-items:center;justify-content:flex-start/,'Apps navigation must use a stable left-anchored flex row');
assert.match(html,/\.ll-app-drawer-tabs\{display:grid;grid-template-columns:repeat\(5,66px\)/,'the five circle tabs must occupy their own fixed-width layout group');
assert.match(html,/\.ll-app-drawer-tools\{display:flex;align-items:center/,'count and desktop handoff must use a separate tools group');
assert.match(html,/\.ll-app-drawer-nav\.is-browser \.ll-app-drawer-tools\{display:none!important\}/,'Browser must hide the tools group without changing the tab group');
assert.match(html,/\.ll-app-drawer-tabs\{grid-template-columns:repeat\(5,minmax\(0,1fr\)\);gap:clamp\(4px,1\.6vw,9px\);width:100%;max-width:420px\}/,'tablet sizing must be applied to the tab group consistently');
assert.match(html,/\.ll-app-drawer-tabs\{grid-template-columns:repeat\(5,minmax\(0,1fr\)\);gap:5px;width:100%\}/,'phone sizing must be applied to the tab group consistently');
assert.match(html,/tabs\.innerHTML='<nav class="ll-app-drawer-nav" aria-label="App drawer"><div class="ll-app-drawer-tabs">/,'the DOM must isolate all five tabs in their own container');
assert.match(html,/\/div><div class="ll-app-drawer-tools"><span class="tag" id="app-count"><\/span>/,'the auxiliary controls must live outside the tab group');
assert.equal(html.includes('ll-app-drawer-spacer'),false,'no flex spacer may sit between the tabs and auxiliary controls');
assert.equal(html.includes('.ll-app-drawer-nav.is-browser #app-count'),false,'Browser must not hide individual controls inside the tab layout');
assert.equal(html.includes('.ll-app-drawer-nav.is-browser .ll-app-desktop-handoff'),false,'Browser must not manipulate individual controls inside the tab layout');
assert.equal(html.includes('.ll-app-drawer-nav.is-browser{grid-template-columns'),false,'Browser must not override the five-tab group sizing');
assert.match(html,/browser\.includes\('webview2'\)/,'LifeLink WebView2 pseudo-profiles must be hidden');
assert.match(html,/name==='current'/,'Microsoft Edge Current pseudo-profile must be hidden');
assert.doesNotMatch(html,/ensureSource\('LifeLink','Personal data'\)/,'Personal data must not become a separate browser profile');
assert.match(html,/profileId:primaryProfile\?\.id\|\|''/,'manual passwords must belong to a detected browser profile');
assert.match(html,/lifeLinkBrowserImportPasswordCsv\(file,\{browser:source\.browser,profile:source\.profile/,'manual password CSV imports must target the selected browser profile');
assert.match(html,/lifeLinkBrowserVaultMergeAndSave\(protectedItems,silent\)/,'silent background imports must suppress vault status DOM updates');
assert.match(html,/\.ll-browser-source-profile\{[^}]*transition:border-color var\(--ll-motion-fast\) var\(--ll-motion-ease\),box-shadow var\(--ll-motion-fast\) var\(--ll-motion-ease\),background var\(--ll-motion-fast\) var\(--ll-motion-ease\)/,'browser accordion surfaces should use shared restrained state transitions without sliding');
assert.ok(html.includes('lifelink-browser-profile-motion-v1'),'Browser profile content must use the dedicated smooth-motion stylesheet');
assert.match(html,/\.ll-browser-profiles-panel\.ll-browser-profiles-entered\{animation:llBrowserProfilesPanelEnter/,'the Browser panel must animate after it is mounted in the visible Browser view');
assert.match(html,/requestAnimationFrame\(\(\)=>\{if\(card\.isConnected\)card\.classList\.add\('ll-browser-profiles-entered'\)\}\)/,'the Browser panel entrance animation must be triggered after DOM insertion');
assert.match(html,/\.ll-browser-source-profile\[open\]>\.ll-browser-profile-content\{[^}]*animation:llBrowserProfileOpen/,'opening a browser accordion must animate its unified category content');
assert.match(html,/@media\(prefers-reduced-motion:reduce\)\{\.ll-browser-profiles-panel,\.ll-browser-source-profile\[open\]>\.ll-browser-profile-content\{animation:none!important/,'Browser accordion motion must respect reduced-motion preferences');
assert.ok(html.includes("removeProfile.innerHTML='<svg viewBox="),'each browser accordion must expose an icon-only remove-data action');
assert.ok(html.includes("removeProfile.className='btn ll-browser-profile-remove'"),'the browser removal control must retain its dedicated icon-button styling class');
assert.ok(html.includes("removeProfile.setAttribute('aria-label','Remove '+source.browser+' data from LifeLink')"),'the icon-only browser removal control must have an accessible browser-specific label');
assert.match(html,/\.ll-browser-profile-remove\{[^}]*width:36px!important[^}]*height:36px!important/,'the browser removal action must use a compact, consistently sized icon button');
assert.match(html,/\[data-theme=dark\] \.smart-break-panel\{background:rgba\(27,32,44,\.985\)!important/,'Smart Break must retain its dark appearance in dark mode');
assert.ok(html.includes('profileHead.appendChild(removeProfile)'),'browser removal must be visible directly in the collapsed browser header');
assert.match(html,/removeProfile\.addEventListener\('click',event=>\{\s*event\.preventDefault\(\);event\.stopPropagation\(\);/,'the remove control must not toggle the browser disclosure when clicked');
assert.ok(html.includes('id="island-expand" style="padding:3px 12px;font-size:12px">Show more</button>'),'the account Floating Island must retain its original header Show more button');
assert.equal(html.includes('id="island-profile-more"'),false,'the duplicate Show more button beside Save Profile must be removed');
assert.ok(html.includes('id="island-profile-save"'),'the account Floating Island must retain its Save Profile action');
assert.match(html,/#av\{[^}]*border-radius:50%!important[^}]*overflow:hidden!important/,'the top-bar profile avatar must be forced into a circular clipping frame');
assert.ok(html.includes('lifeLinkBrowserProfileDismissedIds'),'profiles belonging to a removed browser must stay hidden after a Browser page rerender');
assert.ok(html.includes('lifeLinkBrowserVaultSave(false,true)'),'browser removal must replace the encrypted snapshot so deleted records are not merged back from cloud');
assert.ok(html.includes('original browser and its profiles and data in '),'browser removal confirmation must clarify that source browser profiles and data are untouched');


const browserRenderer=extractFunction('lifeLinkBrowserRuntimeCard','lifeLinkUnaddedDeviceApps');
const visibleProfileFilterAt=browserRenderer.indexOf('const visibleProfiles=lifeLinkDesktopBrowserProfiles.filter(');
const profileCountAt=browserRenderer.indexOf('counts.textContent=visibleProfiles.length');
assert.ok(visibleProfileFilterAt>=0&&profileCountAt>visibleProfileFilterAt,
  'the Browser renderer must calculate detected profiles before using their count');
assert.ok(browserRenderer.includes("disclosure.className='ll-browser-vault-browser-disclosure'") &&
  browserRenderer.includes("title.textContent='Browser'"),
  'the Vault must expose one expandable top-level Browser section.');
assert.ok(browserRenderer.includes('sourceProfiles.set(browserKey') &&
  browserRenderer.includes('sourceProfiles.forEach(source=>{') &&
  browserRenderer.includes('profileName.textContent=source.browser'),
  'the Vault must render one browser accordion per browser instead of one accordion per profile.');
assert.ok(browserRenderer.includes("source.profiles.filter(item=>item.profileId)") &&
  browserRenderer.includes("lifeLinkBrowserAddProfileImportButton(row,'Bookmarks HTML'") &&
  browserRenderer.includes("lifeLinkBrowserAddProfileImportButton(row,'Payment CSV'"),
  'each detected profile must retain its own import controls within its browser accordion.');
assert.ok(browserRenderer.includes('categories.forEach(category=>{') &&
  browserRenderer.includes('section.appendChild(content);profileContent.appendChild(section)'),
  'each browser accordion must contain one unified set of browser data categories.');
assert.ok(browserRenderer.includes("if(browserName)return {browser:browserName,profile:profileName||'Imported data',id:''}"),
  'records from an unlisted browser must not be silently attributed to the primary browser.');
const browserLayoutStart=html.indexOf('<style id="lifelink-browser-page-profiles-redesign-v1">');
const browserLayoutEnd=html.indexOf('</style>',browserLayoutStart);
assert.ok(browserLayoutStart>=0&&browserLayoutEnd>browserLayoutStart,'the Browser page layout stylesheet must exist');
const browserLayoutCss=html.slice(browserLayoutStart,browserLayoutEnd);
assert.doesNotMatch(browserLayoutCss,/\.ll-app-drawer-nav\.is-browser\{padding:/,
  'Browser navigation must not receive tab-specific horizontal padding');
assert.match(html,/\.ll-app-drawer-nav\{[^}]*padding:12px 8px 18px/,
  'desktop Browser navigation must share the standard Apps tab gutter');
assert.match(html,/\.ll-app-drawer-nav\{padding:9px 2px 15px\}/,
  'mobile Browser navigation must share the standard Apps tab gutter');
assert.match(browserLayoutCss,/\.ll-browser-source-profile>summary::after\{content:"⌄"!important;display:flex!important/,
  'the per-browser disclosure chevron must override the app-wide disclosure reset');
assert.match(browserLayoutCss,/\.ll-browser-profiles-heading\{[^}]*padding:18px/,
  'the Browser heading must use the same inset as the panel body');
assert.match(browserLayoutCss,/\.ll-browser-runtime-body\{display:grid;gap:14px;padding:18px\}/,
  'the Browser accordion body must use the same card inset as its heading');

const pendingStart=html.indexOf('function lifeLinkPendingActionsHtml(');
const pendingEnd=html.indexOf('function applyAIActions(',pendingStart);
assert.ok(pendingStart>=0&&pendingEnd>pendingStart,'AI pending-action formatter must exist');
const pendingFormatter=html.slice(pendingStart,pendingEnd);
const pendingContext=vm.createContext({Map,esc:value=>String(value).replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;'),aiActionPreview:action=>'Delete calendar event '+action.id});
vm.runInContext(pendingFormatter,pendingContext);
const pendingHtml=pendingContext.lifeLinkPendingActionsHtml([{op:'delete_event',id:'evt-1'},{op:'delete_event',id:'evt-2'}]);
assert.match(pendingHtml,/2 calendar events awaiting your confirmation/,'multiple calendar deletions must be summarized clearly');
assert.match(pendingHtml,/Nothing has been deleted or changed yet/,'pending actions must explicitly state that nothing has changed');
assert.match(pendingHtml,/<details><summary>Review 2 pending actions/,'long pending-action lists must be expandable');
assert.ok(pendingHtml.includes('<li>Delete calendar event evt-1</li>'),'pending action details must be rendered as readable list items');
assert.match(html,/safeClean='I found the requested items\. They have not been changed yet; please review and confirm below\.'/,'misleading AI completion claims must be corrected while destructive actions await confirmation');
assert.match(html,/html\+=lifeLinkPendingActionsHtml\(pending\)/,'pending destructive actions must use the formatted confirmation component');

assert.match(html,/\.smart-break-backdrop\{position:fixed;inset:0;z-index:9998;background:rgba\(5,8,16,\.76\)/,'Smart Break must use a strong backdrop so the break panel stands out');
assert.match(html,/\.smart-break-panel\{position:fixed;z-index:9999;top:50%;left:50%;right:auto;width:min\(660px/,'Smart Break must sit above the app with a clear, centred panel');
assert.match(html,/\[data-theme=dark\] \.smart-break-panel\{background:rgba\(27,32,44,\.985\)/,'Smart Break must keep strong contrast in dark mode');
assert.match(html,/\.smart-break-panel\{position:fixed;z-index:9999;top:50%;left:50%;right:auto;width:min\(660px/,'Smart Break must open as a high-contrast centred modal');
assert.match(html,/\.smart-break-countdown\{font-size:clamp\(82px,13vw,120px\)/,'the Smart Break countdown must be substantially larger and legible');
assert.match(html,/id="smart-break-backdrop" class="smart-break-backdrop" hidden/,'Smart Break must have a dedicated dismissive visual backdrop');
assert.match(html,/function closeSmartBreakPanel\(\)\{[^}]*backdrop\.hidden=true/,'closing Smart Break must also remove its dimmed backdrop');
assert.match(html,/const backdrop=\$\('#smart-break-backdrop'\);if\(backdrop\)backdrop\.hidden=false/,'opening and rendering Smart Break must show the backdrop');
assert.ok(html.includes("swipe.shell.classList.add('is-revealing')"),'notification action icons must appear during the active swipe gesture');
assert.ok(html.includes("applyNotificationSwipeAction(deleteSwipe?'delete':'read',swipe.id)"),'releasing a swipe must immediately perform its action without another click');
assert.ok(!html.includes("swipe.shell.classList.add('is-swiped')"),'completed swipes must not leave action buttons exposed over neighbouring cards');
assert.ok(html.includes('ll-notif-swipe-delete'),'swiping right must show the dedicated delete action cue');
assert.ok(html.includes('ll-notif-swipe-read'),'swiping left must show the dedicated read/unread action cue');
assert.ok(html.includes("n.read?'Mark as unread':'Mark as read'"),'the swipe action label must reflect the notification current read state');
assert.ok(html.includes('data-notif-action="delete"'),'the delete action cue must retain its accessible action identity');
assert.ok(html.includes('data-notif-action="read"'),'the read/unread action cue must retain its accessible action identity');


assert.match(html,/\.recent-open-strip \.recent-open-item,\.recent-open-grid \.recent-open-item\{[^}]*aspect-ratio:1\.45\/1;min-height:88px/,'Recents tiles must have a consistent rectangular shape and minimum size');
assert.match(html,/\.recent-open-strip \.recent-open-copy b,\.recent-open-grid \.recent-open-copy b\{[^}]*font-size:12px/,'Recents tile titles must use a consistent readable size');
assert.match(html,/\.quick-links-grid\{display:grid;grid-template-columns:repeat\(7,minmax\(0,1fr\)\)/,'Quick Links must use a uniform tile grid aligned with Recents');
assert.match(html,/\.quick-link-item\{position:relative;min-width:0;aspect-ratio:1\.45\/1;min-height:88px\}/,'Quick Links tiles must share the rectangular proportions of Recents');
assert.match(html,/\.quick-link-tile\{[^}]*align-items:center;justify-content:center;width:100%;height:100%/,'Quick Link titles must be vertically and horizontally centred inside their tiles');
assert.match(html,/\.quick-link-tile\{[^}]*font-size:12px!important/,'Quick Link title text must match the desktop Recents title size');
assert.match(html,/\.recent-open-strip \.recent-open-copy b,\.recent-open-grid \.recent-open-copy b,\.quick-link-tile\{font-size:10px!important\}/,'Quick Link and Recents titles must share the same mobile text size');
assert.ok(html.includes('class="quick-link-delete"'),'Quick Link removal must remain available after the tile redesign');

console.log('LifeLink browser library regression tests passed.');

async function runGoogleComposioBridgeTests(){
  const worker=fs.readFileSync('cloudflare-worker.js','utf8');
  const microsoftAliasStart=worker.indexOf('function composioMicrosoftAccountAlias(');
  const microsoftAliasEnd=worker.indexOf('async function composioMicrosoftAuthConfig(',microsoftAliasStart);
  assert.ok(microsoftAliasStart>=0&&microsoftAliasEnd>microsoftAliasStart,'Microsoft account alias generator must exist');
  const microsoftAliasContext=vm.createContext({Date,crypto:{randomUUID:(()=>{let id=0;return ()=>String(++id).padStart(8,'0')+'-test-uuid'})()}});
  vm.runInContext(worker.slice(microsoftAliasStart,microsoftAliasEnd)+'\nthis.createMicrosoftAlias=composioMicrosoftAccountAlias;',microsoftAliasContext);
  const microsoftAliases=[
    microsoftAliasContext.createMicrosoftAlias('work'),
    microsoftAliasContext.createMicrosoftAlias('work'),
    microsoftAliasContext.createMicrosoftAlias('personal'),
    microsoftAliasContext.createMicrosoftAlias('personal')
  ];
  assert.equal(new Set(microsoftAliases).size,4,'each Microsoft connection must receive a unique Composio alias');
  assert.ok(microsoftAliases.slice(0,2).every(alias=>alias.startsWith('LifeLink Microsoft 365 ')),'work/school aliases must remain recognisable in the account manager');
  assert.ok(microsoftAliases.slice(2).every(alias=>alias.startsWith('LifeLink Personal Microsoft 365 ')),'personal Outlook aliases must remain recognisable in the account manager');
  assert.match(worker,/const alias = composioMicrosoftAccountAlias\(connectType\)/,'the selected Microsoft account type must determine its connection alias');
  assert.match(worker,/alias: selectedConnection\.alias/,'the Microsoft connect route must send the generated alias for each linked account');
  assert.ok(worker.includes('const COMPOSIO_GOOGLE_TOOLKIT = "googlesuper"'),'Google must use the unified Google Super toolkit');
  assert.ok(worker.includes('async function composioGoogleAuthConfig('),'Google OAuth config must use Composio managed auth');
  assert.ok(worker.includes('async function composioGoogleRoute('),'Google Composio API routes must exist');
  assert.ok(worker.includes('"/api/google/composio/connect"'),'the Worker must expose the Google Composio connect route');
  assert.ok(worker.includes('"/api/google/composio/status"'),'the Worker must expose the Google Composio status route');
  assert.ok(worker.includes('"/api/google/composio/execute"'),'the Worker must expose the Google Composio execution route');
  assert.ok(worker.includes('"/api/google/composio/disconnect"'),'the Worker must expose the Google Composio disconnect route');
  assert.ok(worker.includes('saved.tokens || saved.data || saved'),'legacy Google token wrappers must remain readable');
  assert.ok(worker.includes('COMPOSIO_GOOGLE_ALLOWED_TOOLS.has(toolSlug)'),'Google execution must use an explicit tool allow-list');
  assert.ok(worker.includes('env.GEMINI_API_KEY'),'the existing Gemini provider key path must remain available');

  const mapStart=worker.indexOf('async function composioGoogleMapOperation(');
  const mapEnd=worker.indexOf('\nasync function composioGoogleRoute(',mapStart);
  assert.ok(mapStart>=0&&mapEnd>mapStart,'Google operation mapping must be extractable for regression tests');
  const mapSource=worker.slice(mapStart,mapEnd);
  const mapContext=vm.createContext({decodeURIComponent});
  vm.runInContext(mapSource+'\nthis.googleMap=composioGoogleMapOperation;',mapContext);
  const map=mapContext.googleMap;
  const cases=[
    ['gmail.list',{query:'in:inbox',maxResults:20},'GOOGLESUPER_FETCH_EMAILS'],
    ['gmail.get',{messageId:'19b11732c1b578fd'},'GOOGLESUPER_FETCH_MESSAGE_BY_MESSAGE_ID'],
    ['gmail.send',{to:'test@example.com',subject:'Hello',message:'Hi'},'GOOGLESUPER_SEND_EMAIL'],
    ['gmail.modify',{messageId:'19b11732c1b578fd',addLabelIds:['STARRED'],removeLabelIds:['UNREAD']},'GOOGLESUPER_ADD_LABEL_TO_EMAIL'],
    ['gmail.trash',{messageId:'19b11732c1b578fd'},'GOOGLESUPER_MOVE_TO_TRASH'],
    ['calendar.list',{timeMin:'2026-12-01T00:00:00+11:00',timeMax:'2027-01-01T00:00:00+11:00',maxResults:50},'GOOGLESUPER_EVENTS_LIST'],
    ['calendar.create',{summary:'Test',start:'2026-12-22T10:00:00',end:'2026-12-22T11:00:00',timezone:'Australia/Sydney'},'GOOGLESUPER_CREATE_EVENT'],
    ['calendar.update',{eventId:'event123',summary:'Updated',start:'2026-12-22T10:00:00',end:'2026-12-22T11:00:00',timezone:'Australia/Sydney'},'GOOGLESUPER_PATCH_EVENT'],
    ['calendar.delete',{eventId:'event123'},'GOOGLESUPER_DELETE_EVENT'],
    ['drive.list',{view:'recent',pageSize:30},'GOOGLESUPER_FIND_FILE'],
    ['drive.createFolder',{name:'LifeLink test',parentId:'root'},'GOOGLESUPER_CREATE_FOLDER'],
    ['drive.rename',{fileId:'abc_123',name:'Renamed'},'GOOGLESUPER_UPDATE_FILE_METADATA_PATCH'],
    ['drive.trash',{fileId:'abc_123'},'GOOGLESUPER_TRASH_FILE'],
    ['drive.star',{fileId:'abc_123',starred:true},'GOOGLESUPER_UPDATE_FILE_METADATA_PATCH'],
    ['google.api',{serviceId:'tasks',path:'/tasks/v1/users/@me/lists',method:'GET'},'GOOGLESUPER_LIST_TASK_LISTS'],
    ['google.api',{serviceId:'tasks',path:'/tasks/v1/lists/list123/tasks',method:'GET'},'GOOGLESUPER_LIST_TASKS'],
    ['google.api',{serviceId:'tasks',path:'/tasks/v1/lists/list123/tasks',method:'POST',data:{title:'Task'}},'GOOGLESUPER_INSERT_TASK'],
    ['google.api',{serviceId:'tasks',path:'/tasks/v1/lists/list123/tasks/task123',method:'PATCH',data:{status:'completed'}},'GOOGLESUPER_PATCH_TASK'],
    ['google.api',{serviceId:'tasks',path:'/tasks/v1/lists/list123/tasks/task123',method:'DELETE'},'GOOGLESUPER_DELETE_TASK'],
    ['google.api',{serviceId:'contacts',path:'/v1/people/me/connections',method:'GET'},'GOOGLESUPER_GET_CONTACTS'],
    ['google.api',{serviceId:'contacts',path:'/v1/people:searchContacts',method:'GET',query:{query:'Jane'}},'GOOGLESUPER_SEARCH_PEOPLE']
  ];
  const allowMatch=worker.match(/const COMPOSIO_GOOGLE_ALLOWED_TOOLS = new Set\(\[([\s\S]*?)\]\);/);
  assert.ok(allowMatch,'Google tool allow-list must exist');
  const allowed=new Set([...allowMatch[1].matchAll(/"([^"]+)"/g)].map(match=>match[1]));
  for(const [operation,params,expectedTool] of cases){
    const result=await map(operation,params);
    assert.equal(result.toolSlug,expectedTool,operation+' must map to the correct Google Super action');
    assert.ok(allowed.has(result.toolSlug),operation+' must map only to an allowed Google Super action');
    assert.ok(result.arguments&&typeof result.arguments==='object',operation+' must produce structured action arguments');
  }
  const event=await map('calendar.create',{summary:'Test',start:'2026-12-22T10:00:00',end:'2026-12-22T11:00:00',timezone:'Australia/Sydney'});
  assert.equal(event.arguments.timezone,'Australia/Sydney','Calendar event creation must preserve the selected local timezone');
  const task=await map('google.api',{serviceId:'tasks',path:'/tasks/v1/lists/list123/tasks/task123',method:'PATCH',data:{status:'completed'}});
  assert.equal(task.arguments.tasklist_id,'list123');
  assert.equal(task.arguments.task_id,'task123');
  await assert.rejects(
    ()=>map('google.api',{serviceId:'contacts',path:'/v1/people:createContact',method:'POST',data:{}}),
    /separate Google Contacts write permission/
  );

  assert.ok(html.includes("googleApi('/api/google/composio/status')"),'the UI must load Composio account status');
  assert.ok(html.includes("googleApi('/api/google/composio/connect'"),'the UI must start Composio-managed OAuth');
  assert.ok(html.includes("googleApi('/api/google/composio/execute'"),'native Google screens must call the Composio action bridge');
  assert.ok(html.includes("'/api/google/composio/disconnect'"),'the UI must select the Composio disconnect route for new accounts');
  assert.ok(html.includes("account.provider==='legacy'"),'existing direct-Google accounts must keep their compatibility path');
  assert.ok(html.includes("account.provider==='composio'"),'Google Drive actions must recognize Composio-backed accounts');
  assert.ok(html.includes("timezone:Intl.DateTimeFormat().resolvedOptions().timeZone"),'Calendar UI writes must pass the browser local timezone');
  assert.ok(html.includes("split(/\\s+/)"),'legacy Google scope parsing must split on whitespace');

  console.log('LifeLink browser library and Google Composio regression tests passed.');
}
runGoogleComposioBridgeTests().catch(error=>{console.error(error);process.exitCode=1;});


