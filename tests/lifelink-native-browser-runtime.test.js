const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const html = fs.readFileSync('index.html', 'utf8');
const desktop = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml.cs', 'utf8');
const desktopXaml = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml', 'utf8');
const inventory = fs.readFileSync('desktop/LifeLink.Desktop/DeviceInventory.cs', 'utf8');
const protocol = fs.readFileSync('desktop/LifeLink.Desktop/DesktopProtocolRouter.cs', 'utf8');
const vault = fs.readFileSync('lifelink-browser-vault.js', 'utf8');
const desktopBuildWorkflow = fs.readFileSync('.github/workflows/build-desktop.yml', 'utf8');
const macBuildWorkflow = fs.readFileSync('.github/workflows/build-macos.yml', 'utf8');

// Never repeat the destructive global activity cleanup.
assert.equal(html.includes('runGlobalActivityCleanup'), false);
assert.ok(html.includes("addEventListener('pagehide'"));
assert.ok(html.includes("addEventListener('visibilitychange'"));
assert.ok(html.includes('const save=(options={})=>'), 'workspace saves must support a display-silent background mode');
assert.ok(html.includes('!options.silent&&window.LifeLinkBubbleEngine'), 'silent background saves must not reconcile or mutate visible task bubbles');
assert.ok(html.includes('save({silent:true})'), 'cloud Browser Vault refreshes must use the display-silent save path');

// Exercise the real workspace save/persist functions with a small account fixture.
const persistStart = html.indexOf('function persistAccounts(){');
const persistEnd = html.indexOf('let T={len:', persistStart);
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
vm.runInContext(persistSource + '\nglobalThis.testSave=save;', saveContext);
assert.equal(saveContext.testSave(), true);
const persisted = JSON.parse(savedValues.get('lifelink.accounts'));
assert.equal(persisted['autosave@example.com'].data.tasks[0].title, 'Autosave check');
assert.equal(persisted['autosave@example.com'].data.notes[0].body, 'Persist this');
storageBlocked = true;
assert.equal(saveContext.persistAccounts(), false);

// Exercise the non-sensitive Browser Data Library store. Sensitive kinds must
// never be written to ordinary localStorage.
const canonicalStart = html.indexOf('function lifeLinkBrowserCanonicalSite(');
const canonicalEnd = html.indexOf('function lifeLinkBrowserIsDuplicateSite(', canonicalStart);
const publicStart = html.indexOf('const LIFELINK_BROWSER_PUBLIC_PREFIX=');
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
  URL, Map, Array, String, Number, JSON, Math, encodeURIComponent,
  currentEmail: 'test@example.com',
  S: { ownerEmail: 'test@example.com', loggedIn:false },
  localStorage, console: { warn() {} }
});
vm.runInContext(canonical + publicStore, context);
const count = context.lifeLinkBrowserPublicMerge([
  { id:'bookmark-1', kind:'bookmark', title:'Docs', url:'https://docs.example.com/', folder:'Favourites', updatedAt:1 },
  { id:'tab-1', kind:'tab', title:'News', url:'https://news.example.com/', folder:'Active WebView2', updatedAt:2 },
  { id:'secret-history', kind:'history', title:'Private history', url:'https://private.example.com/', updatedAt:3 },
  { id:'secret-cookie', kind:'cookie', title:'Session', url:'https://private.example.com/', value:'secret', updatedAt:4 }
]);
assert.equal(count, 2);
const ordinary = context.lifeLinkBrowserPublicRead();
assert.equal(ordinary.length, 2);
assert.ok(ordinary.every(item => ['bookmark','tab','download'].includes(item.kind)));
assert.equal(JSON.stringify(ordinary).includes('secret'), false);
assert.equal(context.lifeLinkBrowserPublicMerge([
  { id:'bookmark-2', kind:'bookmark', title:'Docs updated', url:'https://docs.example.com/', folder:'Favourites', updatedAt:9 }
]), 2);

// The eight requested categories are visible and split between normal and
// passphrase-protected storage.
for (const category of [
  'Bookmarks & favourites', 'Browsing history', 'Open tabs & sessions', 'Downloads',
  'Saved passwords', 'Cookies & website sessions', 'Autofill & personal information',
  'Payment information'
]) assert.ok(html.includes(category), 'missing library category: ' + category);
assert.ok(html.includes('lifeLinkBrowserImportPasswordCsv'));
assert.ok(html.includes('lifeLinkBrowserImportCookiesFile'));
assert.ok(html.includes('lifeLinkBrowserRecordActiveTab'));
assert.ok(html.includes('lifeLinkBrowserRecordDownload'));
assert.ok(html.includes('lifeLinkBrowserSaveBookmark'));
const historyStart = html.indexOf('function lifeLinkBrowserRecordHistory');
const historyEnd = html.indexOf('function lifeLinkBrowserSaveBookmark', historyStart);
const historySource = html.slice(historyStart, historyEnd);
assert.ok(historySource.includes('if(!lifeLinkBrowserCanonicalSite(url))return;'));
assert.ok(historySource.includes('lifeLinkBrowserPendingHistory.push(record)'), 'Every WebView2 visit is recorded even while the Vault is locked.');
assert.ok(historySource.includes('void lifeLinkBrowserFlushPendingHistory()'), 'Each recorded visit attempts an encrypted Vault flush.');
const pendingHistoryStart = html.indexOf('// Locked-session history stays in memory only.');
const pendingHistoryEnd = html.indexOf('function lifeLinkBrowserRecordHistory', pendingHistoryStart);
const pendingHistorySource = html.slice(pendingHistoryStart, pendingHistoryEnd);
assert.ok(pendingHistorySource.includes('lifeLinkBrowserVaultQueueMergeAndSave(batch)'), 'Pending history is saved through the encrypted Vault writer.');
assert.ok(pendingHistorySource.includes('lifeLinkBrowserPendingHistory=lifeLinkBrowserPendingHistory.slice(-500)'), 'Pending locked-session history is bounded.');
assert.ok(html.includes('void lifeLinkBrowserFlushPendingHistory().catch(error=>console.warn'), 'Unlocking and creating the Vault flush pending visits.');
assert.equal(pendingHistorySource.includes('localStorage.setItem('), false, 'Locked-session history must never be persisted as plaintext.');

// Browser Vault session policy: ten-minute access window, ten-second profile refresh,
// one shared prompt-and-resume gate, and no shutdown/clearing of WebView2 sessions.
assert.ok(html.includes('LIFELINK_BROWSER_VAULT_SESSION_MS=10*60*1000'));
assert.ok(html.includes('lifeLinkBrowserVaultUnlockedUntil'));
assert.ok(html.includes('lifeLinkBrowserVaultWithAccess'));
assert.ok(html.includes('function lifeLinkBrowserVaultHoldOperation()'), 'a running vault action must be able to hold its lease across a confirmation prompt');
assert.ok(html.includes('function lifeLinkBrowserVaultAskConfirmWithLease('));
assert.ok(html.includes('function askConfirm(title,msg,onYes,onNo)'), 'cancelling a pending import must release its operation lease');
assert.ok(html.includes('async()=>lifeLinkSendBrowserImport(true,{existingLease:true})'), 'confirming a profile import after timeout must reuse its started lease');
assert.ok(html.includes("'Import saved passwords'"));
assert.ok(html.includes("'Import website cookies'"));
assert.ok(html.includes('lifeLinkBrowserVaultAskConfirmWithLease('), 'password/cookie import confirmation must be covered by a lease');
assert.ok(html.includes('lifeLinkBrowserVaultEnsureUnlocked'));
assert.ok(html.includes('function lifeLinkBrowserVaultStartAutoRefresh(){'));
assert.equal(html.includes('lifeLinkBrowserVaultRefreshTimer=setInterval('),false,'browser profile discovery must not be polled every ten seconds');
assert.ok(html.includes('message?.silent===true||message?.refresh===true'), 'automatic refresh responses must be silent');
assert.equal(html.includes('if(changed&&U?.appTab===\'browser\'&&S?.loggedIn)'), false, 'background refresh must not rebuild the Browser UI');
assert.equal(html.includes('function lifeLinkBrowserVaultRefreshVisibleLibrary()'),false,
  'background updates must not rebuild the visible Browser profile DOM');
assert.equal(html.includes('oldStack.replaceWith(freshStack)'),false,
  'background updates must not replace profile lists or disturb the visible page');
assert.ok(html.includes('// Background refresh is data-only: never replace visible DOM or alter focus/scroll.'),
  'incoming background records must merge without changing focus or scroll');
const importHandlerStart=html.indexOf('async function lifeLinkHandleBrowserImport(message){');
const importHandlerEnd=html.indexOf('function lifeLinkDesktopSend(message){',importHandlerStart);
const importHandlerSource=html.slice(importHandlerStart,importHandlerEnd);
assert.equal(importHandlerSource.includes('lifeLinkBrowserVaultRefreshVisibleLibrary()'), false, 'background imports must never replace visible Browser DOM');
assert.equal(importHandlerSource.includes('render();'), false, 'a background import must not reset the page the user is navigating');
assert.equal(importHandlerSource.includes('al();'), false, 'a background import must not rebuild the Browser page');
const vaultMergeStart=html.indexOf('async function lifeLinkBrowserVaultMergeAndSave(items,silent=false){');
const vaultMergeEnd=html.indexOf('async function lifeLinkBrowserVaultSync()',vaultMergeStart);
const vaultMergeSource=html.slice(vaultMergeStart,vaultMergeEnd);
assert.ok(vaultMergeSource.includes('JSON.stringify(previous)===JSON.stringify(merged)'), 'unchanged encrypted records must not trigger a vault rewrite');
assert.ok(html.includes("type:'lifelink.refreshBrowserProfiles'"));
assert.ok(html.includes("message.type==='lifelink.browserProfilesRefreshed'"));
assert.ok(html.includes('lifeLinkBrowserVaultRefreshImportRequestId'));
assert.ok(html.includes('lifeLinkBrowserVaultRefreshLeaseHeld'));
assert.ok(html.includes('lifeLinkBrowserVaultStartProfileRefresh'));
assert.ok(html.includes('options.existingLease'));
assert.ok(html.includes('lifeLinkBrowserVaultReleaseRefreshLease'));
assert.ok(html.includes('existingLease:true'), 'a profile scan started before timeout must finish its subsequent import');
const refreshStart = html.indexOf('function lifeLinkBrowserVaultStartAutoRefresh(){');
const refreshEnd = html.indexOf('async function lifeLinkBrowserVaultUnlock(passphrase)', refreshStart);
assert.ok(refreshStart >= 0 && refreshEnd > refreshStart);
const refreshSource = html.slice(refreshStart, refreshEnd);
assert.equal(refreshSource.includes('setInterval('), false, 'Browser Vault must not poll every ten seconds');
assert.ok(refreshSource.includes('lifeLinkBrowserVaultStartProfileRefresh()'));
assert.ok(refreshSource.includes('lifeLinkBrowserVaultImportDownloadedExports()'));
assert.equal(refreshSource.includes("U?.appTab!=='browser'"), false, 'automatic refresh must continue across LifeLink tabs while the vault remains unlocked');
assert.ok(html.includes("if(U.appTab==='browser')lifeLinkBrowserVaultStopAutoRefresh")==false, 'switching away from Browser must not lock or stop an active vault');
assert.ok(html.includes('if(!lifeLinkBrowserVaultIsUnlocked())return;'), 'Browser tab must hide discovered content while locked');
assert.ok(html.includes('profileSection.open=false'), 'each per-browser accordion should start collapsed');
// Manual import, export and refresh controls are deliberately absent: the
// browser companion owns silent background import and the UI only exposes
// vault security actions and the imported data itself.
assert.equal(html.includes("syncStats.id='ll-browser-import-stats'"),false);
assert.equal(html.includes('function lifeLinkBrowserVaultRenderImportStats'),false);
assert.ok(html.includes('function lifeLinkBrowserVaultStartCloudPoll'));
assert.equal(html.includes("importBrowsers.textContent='Import from all browsers'"), false);
assert.equal(html.includes("importFiles.textContent='Import files'"), false);
assert.equal(html.includes("exportAll.textContent='Export all'"), false);
assert.equal(html.includes("refresh.textContent='Refresh now'"), false);
assert.ok(html.includes('function lifeLinkBrowserVaultImportFiles(files)'), 'file import parser remains available for existing supported import flows outside the automatic source importer');
assert.ok(html.includes("name.endsWith('.csv')"));
assert.ok(html.includes("name.endsWith('.txt')"));
assert.ok(html.includes("name.endsWith('.json')"));
assert.ok(html.includes("lifeLinkBrowserVaultWithAccess('Save login'"));
assert.ok(html.includes("lifeLinkBrowserVaultWithAccess('Save personal profile'"));
assert.ok(html.includes("lifeLinkBrowserVaultWithAccess('Fill personal details'"));
assert.ok(html.includes("lifeLinkBrowserVaultWithAccess('Reveal saved password'"));
assert.ok(html.includes('lifeLinkBrowserVaultClearUnlockedState'));
assert.ok(!html.includes('lifeLinkBrowserVaultClearUnlockedState(){lifeLinkBrowserVaultKey=null;lifeLinkBrowserVaultRecords=[];lifeLinkBrowserVaultUnlockedUntil=0;lifeLinkBrowserVaultPendingLock=false;AppView'));
assert.ok(!html.includes('AppView.CoreWebView2?.Close()'), 'vault lock must not close the WebView2 website session');
assert.ok(!html.includes('AppView.CoreWebView2?.CookieManager.DeleteAllCookies'), 'vault lock must not clear WebView2 cookies');

// Browser import reads supported bookmarks/history/downloads; it never launches
// source browsers or injects cookies into website sessions.
assert.ok(inventory.includes('ReadChromiumDownloads'));
assert.ok(inventory.includes('"download"'));
assert.equal(inventory.includes('LaunchBrowserProfile'), false);
assert.equal(desktop.includes('OpenBrowserProfile'), false);
assert.equal(desktop.includes('ApplyBrowserCookies'), false);
assert.equal(desktop.includes('ExportWebsiteCookies'), false);
assert.equal(desktop.includes('BrowserVault.Store('), false);

// Every website opens in the LifeLink-owned WebView2 surface. Popups are
// redirected into that surface, and Back returns to the workspace/search page.
const openBrowserStart = html.indexOf('async function openBrowser(');
const openBrowserEnd = html.indexOf('async function retryNativePagePreview(', openBrowserStart);
assert.ok(openBrowserStart >= 0 && openBrowserEnd > openBrowserStart);
const openBrowserSource = html.slice(openBrowserStart, openBrowserEnd);
assert.ok(openBrowserSource.includes("type:'lifelink.openWebApp'"));
assert.equal(openBrowserSource.includes('lifeLinkBrowserOpenInProfile'), false);
assert.ok(desktop.includes('private async void HandlePopupRequest'));
assert.ok(desktop.includes('args.NewWindow = popupCore'));
assert.ok(desktop.includes('case "lifelink.refreshBrowserProfiles"'));
assert.ok(desktop.includes('private async void SendBrowserProfilesRefreshed()'));
assert.ok(desktop.includes('type = "lifelink.browserProfilesRefreshed"'));
assert.ok(desktop.includes('var requestId = GetString(message, "requestId");'));
assert.ok(desktop.includes('type = "lifelink.browserImportResult", requestId'));
assert.ok(desktop.includes('private async void HandlePopupRequest(WorkspacePane pane'));
assert.ok(desktop.includes('var popupPane = await CreateWorkspacePaneAsync('));
assert.ok(desktop.includes('popupPane.View.CoreWebView2'));
assert.ok(desktop.includes('args.NewWindow = popupCore'));
assert.ok(desktop.includes('ActivateWorkspacePane(popupPane)'));
assert.ok(desktop.includes('case "lifelink.openExternalBrowser"'));
assert.ok(desktop.includes('UseShellExecute = true'));
assert.ok(desktop.includes('externalTarget.AbsoluteUri'),
  'an explicit external-link request must use the system-registered browser');
assert.ok(html.includes('openExternal:!!(event.ctrlKey&&event.shiftKey)'),
  'Ctrl+Shift-click on ordinary links must bypass the LifeLink WebView2 pane');
assert.ok(html.includes('openExternal:!!(clickEvent?.ctrlKey&&clickEvent?.shiftKey)'),
  'Ctrl+Shift-click on saved and Bubble links must bypass the LifeLink WebView2 pane');
assert.ok(desktop.includes('ReturnToLifeLink()'));
assert.ok(desktop.includes('private void Bookmark_Click'));
assert.ok(desktop.includes('DesktopProtocolRouter.IsSupportedLaunchUri'));
assert.equal(html.includes('lifelink-browser-runtime-extension'), false);
assert.ok(html.includes('lifeLinkOpenDesktopApps'));
assert.ok(protocol.includes('lifelink://open/apps'));
assert.ok(protocol.includes('Registry.CurrentUser.CreateSubKey'));
assert.ok(vault.includes("'autofill','payment'"));
assert.ok(html.includes('ll-browser-autofill-form'));
assert.ok(html.includes("type:'lifelink.fillWebsiteAutofill'"));
assert.ok(html.includes("type==='lifelink.websiteAutofillFilled'"));
assert.ok(desktop.includes('case "lifelink.fillWebsiteAutofill"'));
assert.ok(desktop.includes('private async Task FillWebsiteAutofillAsync'));
assert.ok(desktop.includes("lifeLinkBrowserVaultFillWebsiteLogin(null,"), 'native Fill must invoke the vault fill workflow with the active WebView2 URL');
assert.ok(desktop.includes('EnsureBrowserVaultUnlockedForToolbarAsync'), 'the native toolbar Fill button must prompt visibly before invoking a locked vault');
assert.ok(desktop.includes('ShowBrowserVaultPassphraseDialog'), 'the native website viewer needs an on-top vault passphrase dialog');
const previewKeyStart=desktop.indexOf('private void Window_PreviewKeyDown(');
const previewKeyEnd=desktop.indexOf('private void AnimateAppPaneIn()',previewKeyStart);
assert.ok(previewKeyStart>=0&&previewKeyEnd>previewKeyStart,'the native desktop keyboard handler must exist');
const previewKeySource=desktop.slice(previewKeyStart,previewKeyEnd);
assert.ok(previewKeySource.includes('_ = OpenBrowserHistoryAsync();'),'Alt+Shift+H must open the actual native browsing-history window');
assert.equal(previewKeySource.includes('lifeLinkBrowserVaultUnlockPrompt'),false,'Alt+Shift+H is routed through the native history handler');
const nativeHistoryStart=desktop.indexOf('private async Task OpenBrowserHistoryAsync()');
const nativeHistoryEnd=desktop.indexOf('private async Task<bool> EnsureBrowserVaultUnlockedForToolbarAsync',nativeHistoryStart);
assert.ok(nativeHistoryStart>=0&&nativeHistoryEnd>nativeHistoryStart,'the native history workflow must exist');
const nativeHistorySource=desktop.slice(nativeHistoryStart,nativeHistoryEnd);
assert.ok(nativeHistorySource.includes('AwaitBrowserVaultUnlockAsync(shell)'),'native history must await the Vault unlock result before reading history records');
assert.equal(nativeHistorySource.includes('EnsureBrowserVaultUnlockedForToolbarAsync'),false,'history must not show the separate native WebView2 passphrase prompt');
const historyUnlockStart=desktop.indexOf('private async Task<bool> AwaitBrowserVaultUnlockAsync(');
const historyUnlockEnd=desktop.indexOf('private async Task OpenBrowserHistoryAsync()',historyUnlockStart);
assert.ok(historyUnlockStart>=0&&historyUnlockEnd>historyUnlockStart,'the asynchronous Vault unlock bridge must exist before the history workflow');
const historyUnlockSource=desktop.slice(historyUnlockStart,historyUnlockEnd);
assert.ok(historyUnlockSource.includes('lifeLinkBrowserVaultUnlockPrompt')&&historyUnlockSource.includes('lifelink.browserHistoryUnlockResult'),'history must use the LifeLink Vault prompt and await its explicit WebView2 message result');
assert.ok(html.includes('const llVaultShortcut=e.altKey&&e.shiftKey'),'the LifeLink web app must also route Alt+Shift+H to its built-in Vault prompt');
assert.ok(desktop.includes('Topmost = true'),'native Vault and history dialogs must remain above the active WebView2 window');

assert.ok(desktop.includes('lifeLinkBrowserVaultCreate') && desktop.includes('lifeLinkBrowserVaultUnlock'), 'native toolbar gate must support initial setup and existing-vault unlock');
assert.ok(html.includes("currentWebsiteUrl||lifeLinkDesktopWebsiteUrl"), 'login fill must not depend only on a delayed navigation cache');
assert.ok(desktop.includes('given-name') && desktop.includes('address-line1'));
assert.ok(html.includes("const disclosure=document.createElement('details');disclosure.className='ll-browser-vault-browser-disclosure'") &&
  html.includes("title.textContent='Browser'"),
  'the Vault must expose its browser library through one expandable Browser section.');
assert.ok(html.includes("const section=document.createElement('details');section.className='ll-browser-library-category'"),
  'the eight individual library categories must remain collapsible');
assert.ok(html.includes("className='ll-browser-source-profile'") && html.includes('profileName.textContent=source.browser'), 'each browser accordion must be labelled with its browser name and retain profile metadata internally');
assert.ok(html.includes('sourceProfiles.set(browserKey') && html.includes("sourceProfiles.forEach(source=>"), 'the renderer must aggregate profiles into one accordion per browser');
assert.ok(html.includes("categories.forEach(category=>") && html.includes('section.appendChild(content);profileContent.appendChild(section)'), 'every browser accordion must render one unified set of eight independent categories');
assert.ok(html.includes("if(isDetected)source.detected=true"), 'detected profiles must be distinguished from record-only source groups');
assert.ok(html.includes('const primaryProfile=visibleProfiles.find'), 'manual data must be assigned to a real detected browser profile');
assert.ok(html.includes("browser.includes('webview2')") && html.includes("name==='current'"), 'LifeLink WebView2 and Edge Current pseudo-profiles must be excluded');
assert.equal(html.includes('Refreshes automatically every 10 seconds'), false, 'the Browser UI must not describe polling that no longer exists');
assert.ok(html.includes('monitored in the background, with periodic checks to recover missed file events'), 'the Browser UI must describe the actual monitoring model');
assert.ok(html.includes("title.textContent='Browser'"), 'the top-level Vault accordion must be labelled Browser');
assert.ok(html.includes('id="apps-page-title"') && html.includes("pageTitle.textContent='Apps'") && !html.includes('Apps · Browser'), 'Browser tab must keep the Apps heading without a Browser suffix');
assert.ok(html.includes('id="apps-page-description" class="sub" hidden') && html.includes("if(pageDescription)pageDescription.hidden=true"), 'the generic Apps introduction must remain absent from every Apps subtab');
const desktopBuildTriggers = [
  '  pull_request:\n    paths:',
  '  push:\n    branches:\n      - main\n    paths:'
];
const desktopBuildInputs = [
  "'desktop/**'", "'assets/sounds/**'", "'lifelink-icon-192.png'", "'global.json'",
  "'NuGet.config'", "'Directory.Build.*'", "'Directory.Packages.props'",
  "'.github/workflows/build-desktop.yml'"
];
assert.ok(desktopBuildTriggers.every(trigger => desktopBuildWorkflow.includes(trigger)) &&
  desktopBuildInputs.every(input => desktopBuildWorkflow.includes(input)),
  'Windows packaging must run for PRs and main pushes whenever desktop or packaging inputs change');
assert.ok(desktopBuildWorkflow.includes('rid: [win-arm64, win-x64, win-x86]'), 'Windows builds must include ARM64, x64 and x86');
assert.ok(desktopBuildWorkflow.includes('LifeLink-Desktop-${{ matrix.rid }}'), 'each Windows architecture must publish a separate runtime artifact');
assert.ok(macBuildWorkflow.includes('  workflow_dispatch:') && !macBuildWorkflow.includes('  pull_request:'), 'macOS DMG packaging must be manually dispatched so hosted Mac queue delays cannot block PRs');
assert.ok(macBuildWorkflow.includes('runs-on: macos-15'), 'macOS package must use a macOS runner');
assert.ok(macBuildWorkflow.includes('arm64-apple-macos13.0') && macBuildWorkflow.includes('x86_64-apple-macos13.0'), 'DMG must contain Apple silicon and Intel slices');
assert.ok(macBuildWorkflow.includes('lipo -create') && macBuildWorkflow.includes('hdiutil create'), 'macOS workflow must assemble a universal app and package a DMG');
assert.ok(macBuildWorkflow.includes('LifeLink-macOS-Universal.dmg'), 'macOS DMG artifact name must be stable');
assert.ok(macBuildWorkflow.includes('inputs.release_tag') && macBuildWorkflow.includes('gh release upload'), 'manual macOS builds must be able to publish both packages to an existing GitHub release');

assert.ok(html.includes("ll-browser-runtime-card ll-browser-profiles-panel"), 'browser accordions must live in one full-width outer Browser panel');
assert.ok(html.includes("className='ll-browser-vault-toolbar'"), 'universal vault actions must sit above the per-browser list');
assert.ok(html.includes('profileSection.open=false'), 'each per-browser accordion should start collapsed');
assert.ok(html.includes('lifelink-browser-page-profiles-redesign-v1'), 'Browser page must load the full-width browser accordion layout styles');
assert.ok(
  html.includes('.ll-app-drawer-nav{display:flex;align-items:center;justify-content:flex-start') &&
  html.includes('.ll-app-drawer-tabs{display:grid;grid-template-columns:repeat(5,66px)') &&
  html.includes('.ll-app-drawer-nav.is-browser .ll-app-drawer-tools{display:none!important}') &&
  html.includes('<div class="ll-app-drawer-tabs">') &&
  html.includes('<div class="ll-app-drawer-tools">'),
  'Browser must hide its separate tools container without changing the fixed five-tab group'
);

assert.ok(html.includes("Fill login on current website"), 'each saved password must expose an explicit fill action');
assert.ok(html.includes("lifeLinkBrowserVaultFillWebsiteLogin(record)"), 'the saved-login action must pass the selected credential to the fill handler');
assert.ok(html.includes("Save encrypted login"), 'users must be able to create a saved login without a CSV export');
assert.ok(html.includes("sourceBrowser:source.browser,sourceProfile:source.profile"), 'manual passwords must be stored under a real browser profile');
assert.ok(desktop.includes("The password field is not visible yet"), 'multi-step logins must explain how to continue when only the username field is present');
assert.ok(desktop.includes("autocomplete") && desktop.includes("data-testid"), 'login fill must use semantic username-field matching');
assert.ok(desktop.includes("new Event('input',{bubbles:true,composed:true})"), 'login fill must notify controlled web forms of value changes');
assert.ok(inventory.includes('ReadChromiumPasswords'), 'native import must read Chromium saved-login databases');
assert.ok(inventory.includes('ReadChromiumCookies'), 'native import must read Chromium cookie databases');
assert.ok(inventory.includes('ReadChromiumAutofill'), 'native import must read Chromium autofill and address profiles');
assert.ok(inventory.includes('ReadChromiumPayments'), 'native import must read Chromium saved payment metadata');
assert.ok(inventory.includes('ReadPasswordCsvExports'), 'native imports must automatically scan Downloads for browser password-export CSVs');
assert.ok(inventory.includes('ReadNetscapeCookieExports'), 'native imports must automatically scan Downloads for Netscape cookie exports');
assert.ok(inventory.includes('Directory.EnumerateFiles(downloads, "*.csv"'), 'password CSV discovery must run from the Windows Downloads folder');
assert.ok(inventory.includes('The plaintext export remains in Downloads'), 'the app must disclose that source exports remain plaintext');
assert.ok(desktop.includes('id = item.Id') && desktop.includes('updatedAt = item.UpdatedAt'), 'native import must pass stable IDs and export timestamps into the vault');
assert.ok(inventory.includes('CryptUnprotectData') && inventory.includes('AesGcm'), 'native import must use Windows DPAPI and supported Chromium AES-GCM decryption');
assert.ok(inventory.includes('App-Bound Encryption'), 'unsupported App-Bound encrypted records must be reported rather than silently skipped');
assert.ok(inventory.includes('appBoundLocked'), 'cookie import must distinguish App-Bound Encryption values in its warning');
assert.ok(inventory.includes('v10/v11 AES-GCM values') && inventory.includes('legacy DPAPI-protected values'), 'cookie diagnostics must state the supported Chromium decryption formats');
assert.ok(inventory.includes('trusted, user-initiated exporter'), 'v20 cookie guidance must not imply LifeLink can bypass browser protection');
assert.ok(inventory.includes('last_visit_time DESC LIMIT 4000'), 'history import must read a larger recent history window');
assert.ok(html.includes('lifeLinkBrowserVaultProfileInventoryChanged'), 'refresh must reflect browser profile additions and removals');
assert.ok(desktop.includes('cardNumber = item.CardNumber'), 'decrypted card data must cross into the encrypted vault pipeline');
assert.ok(vault.includes('cardNumber ? { cardNumber }'), 'payment card numbers must be retained only in encrypted vault records');
assert.ok(html.includes('Reveal cookie value') && html.includes('Reveal card number'), 'sensitive cookie and card values must require explicit reveal actions');
assert.ok(html.includes('Imported \'+received.length+\' browser records'), 'browser imports must report imported category counts');




assert.ok(desktop.includes('var panes = _workspacePanes.OrderByDescending(item => item.LastActivatedUtc).ToArray();'), 'Open Windows must list live WebView2 panes without capturing a screenshot from each surface');
assert.ok(desktop.includes('GroupBy(pane => pane.BubbleId, StringComparer.Ordinal)'), 'Open Windows must group Task Bubble pages under their owning Bubble');
assert.ok(desktop.includes('CreateAppRailPaneButton(pane)'), 'each open pane must have a selectable live-pane entry');
assert.ok(!desktop.includes('CaptureWorkspacePaneSnapshotAsync'), 'Open Windows must not trigger expensive WebView2 thumbnail captures');
assert.ok(desktop.includes('ActivateWorkspacePane(pane)'), 'selecting an Open Windows entry must switch to that live pane');
assert.ok(desktop.includes('new DataObject(WorkspacePaneDragFormat, paneId)'), 'dragging an Open Windows entry must move/arrange an existing pane');
assert.equal(desktop.includes('foreach (var app in _workspaceApps.Values.OrderByDescending(GetWorkspaceAppPriority)'), false, 'the Open Windows rail must not display the Apps launcher catalogue');
assert.ok(desktopXaml.includes('Text="Open Windows"'), 'the side rail must be labelled Open Windows');
assert.ok(desktopXaml.includes('Open links · select to switch · drag to arrange'), 'the side rail must describe its live link list and pane-switching actions');

console.log('LifeLink native browser runtime and data library regression tests passed.');
