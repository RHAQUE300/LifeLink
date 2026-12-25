const assert = require('node:assert/strict');
const vm = require('node:vm');
const { webcrypto } = require('node:crypto');
const { TextEncoder, TextDecoder } = require('node:util');
const html = require('node:fs').readFileSync('index.html', 'utf8');

const vaultDialogSource = html.slice(html.indexOf('function lifeLinkBrowserVaultShowDialog('), html.indexOf('async function lifeLinkBrowserVaultUnlockPrompt('));
assert.ok(!vaultDialogSource.includes('Open your existing encrypted Browser Data Library.'),
  'the existing-library unlock prompt should not show the removed purpose line.');
assert.ok(!vaultDialogSource.includes('An existing encrypted library was found.'),
  'the existing-library reassurance paragraph should be removed.');
assert.ok(!vaultDialogSource.includes('Your saved records will be kept.'),
  'the existing-library reassurance copy should not be shown.');
assert.ok(!vaultDialogSource.includes('data-ll-reveal'),
  'the Browser Vault prompt should not show a passphrase reveal/hide control.');
(async () => {
  const scope = { crypto:webcrypto, TextEncoder, TextDecoder, URL, btoa, atob, Date, String, Number, Map, Math, Object, Array, JSON };
  scope.window = scope; scope.globalThis = scope;
  vm.runInNewContext(require('node:fs').readFileSync('lifelink-browser-vault.js', 'utf8'), scope);
  const vault = scope.LifeLinkBrowserVault;
  const records = [
    { id:'a', title:'School portal', url:'https://school.example/portal', folder:'School', kind:'bookmark' },
    { id:'b', title:'History entry', url:'https://school.example/portal', folder:'History · Edge', kind:'history', lastVisitedAt:500 },
    { id:'bad', title:'Unsafe', url:'javascript:alert(1)', folder:'Bad', kind:'bookmark' },
    { id:'creds', title:'Embedded credentials', url:'https://user:pass@example.com/', kind:'bookmark' },
    { id:'page-1', kind:'page', title:'LifeLink docs', url:'https://docs.example/guide#section', pageText:'A deliberately read page.', metadata:{siteName:'Docs',headings:['Guide']} }
  ];
  const created = await vault.create('correct horse battery staple', records);
  assert.equal(created.vault.recordCount, 3, 'only safe HTTP(S) records and supported page captures should be encrypted');
  const unlocked = await vault.unlock(created.vault, 'correct horse battery staple');
  assert.equal(unlocked.records.length, 3);
  assert.equal(unlocked.records[0].url, 'https://school.example/portal');
  const pageRecord = unlocked.records.find(item => item.kind === 'page');
  assert.ok(pageRecord, 'explicitly read page content must be supported by the encrypted vault');
  assert.equal(pageRecord.url, 'https://docs.example/guide#section', 'page captures must preserve their in-page fragment');
  assert.equal(pageRecord.pageText, 'A deliberately read page.');
  assert.equal(pageRecord.metadata.siteName, 'Docs');
  await assert.rejects(() => vault.unlock(created.vault, 'incorrect passphrase'), /did not unlock/);
  const merged = vault.mergeRecords(unlocked.records, [
    { id:'new', title:'School portal updated', url:'https://school.example/portal', folder:'School', kind:'bookmark', lastVisitedAt:1000 },
    { id:'c', title:'Calendar', url:'https://school.example/calendar', folder:'School', kind:'bookmark' }
  ]);
  assert.equal(merged.length, 4);
  assert.equal(merged.find(item => item.kind === 'bookmark' && item.folder === 'School').lastVisitedAt, 1000);
  const remoteUpdate = await vault.seal([
    { id:'remote', title:'Remote bookmark', url:'https://remote.example/', folder:'Remote', kind:'bookmark' }
  ], unlocked.key, created.vault);
  const openedWithExistingKey = await vault.open(remoteUpdate, unlocked.key);
  assert.equal(openedWithExistingKey.length, 1, 'an already unlocked device should decrypt a newer cloud snapshot without retaining the passphrase');
  const otherDevice = await vault.create('another secure passphrase for device two', []);
  await assert.rejects(() => vault.open(remoteUpdate, otherDevice.key), /did not unlock/,
    'a device with the wrong vault key must not read or replace the encrypted cloud snapshot');
  const multiDeviceMerge = vault.mergeRecords(merged, openedWithExistingKey);
  assert.equal(multiDeviceMerge.length, 5, 'two devices should be able to merge independent additions before re-encrypting');
  const updated = await vault.seal(multiDeviceMerge, unlocked.key, created.vault);
  const roundTrip = await vault.unlock(updated, 'correct horse battery staple');
  assert.equal(roundTrip.records.length, 5);
  const secrets = [
    {id:'login-1',kind:'credential',title:'Example login',url:'https://accounts.example/login',username:'ray@example.com',password:'vault-secret'},
    {id:'cookie-1',kind:'cookie',title:'Session cookie',url:'https://accounts.example/',name:'sid',value:'session-secret',domain:'accounts.example',path:'/',secure:true,httpOnly:true,sameSite:'lax'}
  ];
  const secretVault = await vault.create('another strong passphrase', secrets);
  const secretOpened = await vault.unlock(secretVault.vault, 'another strong passphrase');
  assert.equal(secretOpened.records.length, 2, 'credential and cookie records must survive encryption');
  assert.equal(secretOpened.records.find(item=>item.kind==='credential').password, 'vault-secret');
  assert.equal(secretOpened.records.find(item=>item.kind==='cookie').value, 'session-secret');
  assert.ok(!secretVault.vault.ciphertext.includes('vault-secret'), 'credential plaintext must not appear in ciphertext');
  assert.ok(!secretVault.vault.ciphertext.includes('session-secret'), 'cookie plaintext must not appear in ciphertext');
  const cookieMerge = vault.mergeRecords(secretOpened.records, [
    {id:'cookie-2',kind:'cookie',url:'https://accounts.example/',name:'sid',value:'new-session',domain:'accounts.example',path:'/',secure:true,httpOnly:true}
  ]);
  assert.equal(cookieMerge.length, 2, 'same site cookie identity must merge rather than duplicate');
  assert.equal(cookieMerge.find(item=>item.kind==='cookie').value, 'new-session');

  const importedPassword = {
    kind:'credential', title:'Example account', url:'https://accounts.example/login',
    folder:'Imported passwords · Edge Passwords.csv', sourceBrowser:'Password CSV',
    sourceProfile:'Edge Passwords.csv', username:'ray@example.com', password:'csv-secret'
  };
  const importedOnce = vault.mergeRecords([], [importedPassword]);
  const importedAgain = vault.mergeRecords(importedOnce, [importedPassword]);
  assert.equal(importedOnce.length, 1, 'a password CSV record without an explicit ID must still be accepted');
  assert.deepEqual(importedAgain, importedOnce, 're-reading the same password CSV must not churn IDs or timestamps');

  const payment = {
    kind:'payment', title:'Visa', url:'https://payments.example/',
    sourceBrowser:'Microsoft Edge', sourceProfile:'Default', holder:'Ray Example',
    lastFour:'4242', expiryMonth:'12', expiryYear:'2030', brand:'Visa'
  };
  const paymentOnce = vault.mergeRecords([], [payment]);
  const paymentAgain = vault.mergeRecords(paymentOnce, [payment]);
  assert.equal(paymentAgain.length, 1, 'native payment rows without IDs must deduplicate across repeated scans');
  assert.deepEqual(paymentAgain, paymentOnce, 'repeated payment scans must retain their original update timestamps');

  const unchangedCookieAgain = vault.mergeRecords(cookieMerge, [{
    kind:'cookie', title:'sid', url:'https://accounts.example/',
    folder:'Site sessions', name:'sid', value:'new-session', domain:'accounts.example',
    path:'/', secure:true, httpOnly:true
  }]);
  assert.deepEqual(unchangedCookieAgain, cookieMerge,
    'an identical sensitive browser snapshot must be idempotent even when the native importer omits updatedAt and id');
  const callbackUrl = 'https://accounts.example/callback?code=abc123#access_token=frag-token';
  const callbackVault = await vault.create('callback vault passphrase', [
    {id:'return',kind:'tab',title:'Sign-in return',url:callbackUrl,folder:'Session handoff',metadata:{returnUrl:callbackUrl}}
  ]);
  const callbackOpened = await vault.unlock(callbackVault.vault, 'callback vault passphrase');
  assert.equal(callbackOpened.records[0].url, callbackUrl, 'OAuth callback query and fragment must survive encrypted vault transfer');
  assert.equal(callbackOpened.records[0].metadata.returnUrl, callbackUrl, 'callback metadata must retain the exact return URL');
  const autofillVault = await vault.create('autofill profile secure passphrase', [
    {id:'profile-1-email',kind:'autofill',profileId:'profile-1',profileName:'Personal',title:'Personal',field:'email',value:'ray@example.test',url:'https://profile.lifelink.invalid/'},
    {id:'profile-1-given',kind:'autofill',profileId:'profile-1',profileName:'Personal',title:'Personal',field:'given-name',value:'Ray',url:'https://profile.lifelink.invalid/'},
    {id:'profile-1-bad',kind:'autofill',profileId:'profile-1',profileName:'Personal',title:'Personal',field:'credit-card-number',value:'4111111111111111',url:'https://profile.lifelink.invalid/'}
  ]);
  const autofillOpened = await vault.unlock(autofillVault.vault, 'autofill profile secure passphrase');
  assert.equal(autofillOpened.records.length, 2, 'only allowlisted non-payment personal autofill fields should be retained');
  assert.ok(autofillOpened.records.every(item => item.kind === 'autofill'));
  assert.equal(autofillOpened.records.find(item => item.field === 'email').value, 'ray@example.test');
  assert.ok(!autofillVault.vault.ciphertext.includes('ray@example.test'), 'personal autofill values must remain encrypted');

  
const browserImportStart = html.indexOf('async function lifeLinkBrowserVaultImportFiles(files){');
const browserImportEnd = html.indexOf('function lifeLinkEnableDeviceAutoImport(', browserImportStart);
assert.ok(browserImportStart >= 0 && browserImportEnd > browserImportStart, 'the Browser Vault file-import workflow must exist.');
const browserImportSource = html.slice(browserImportStart, browserImportEnd);
assert.ok(browserImportSource.includes("name.endsWith('.json')") && browserImportSource.includes('lifeLinkBrowserVaultImportSnapshotFile(file)'),
  'encrypted Browser Vault JSON snapshots must be importable.');
assert.ok(browserImportSource.includes("name.endsWith('.csv')") && browserImportSource.includes('lifeLinkBrowserImportPasswordCsv(file)'),
  'browser password CSV exports must use the dedicated parser.');
assert.ok(browserImportSource.includes("name.endsWith('.txt')") && browserImportSource.includes('lifeLinkBrowserImportCookiesFile(file)'),
  'Netscape cookie text exports must use the dedicated parser.');
assert.ok(browserImportSource.includes("lifeLinkBrowserVaultWithAccess('Import browser data files'") &&
  browserImportSource.includes('accepted') && browserImportSource.includes('skipped') && browserImportSource.includes('failed'),
  'file imports must require the unlocked Vault and report saved, skipped and failed files separately.');
assert.ok(browserImportSource.includes('unsupported browser import file') && browserImportSource.includes('continue'),
  'unsupported file types must be skipped safely rather than interpreted as browser data.');
assert.ok(html.includes('function lifeLinkBrowserRequestSingleProfileImport(profile)') && html.includes('profileIds:[profile.profileId]'),
  'native browser imports must be restricted to the exact selected profile.');
assert.ok(html.includes("lifeLinkBrowserAddProfileImportButton(row,'Bookmarks HTML'") &&
  html.includes("lifeLinkBrowserAddProfileImportButton(row,'History CSV'") &&
  html.includes("lifeLinkBrowserAddProfileImportButton(row,'Payment CSV'") &&
  html.includes('profileContent.appendChild(tools)') &&
  html.includes('profileContent.appendChild(row)'),
  'each detected browser profile must expose its profile-scoped import actions inside its browser accordion.');
assert.ok(html.includes('async function lifeLinkBrowserVaultStorePageSnapshot(model)') &&
  html.includes('Page deliberately read inside LifeLink'),
  'explicitly read WebView2 pages must be retained in the encrypted Vault and identified as page content.');
const autoImportStart = html.indexOf('function lifeLinkMaybeAutoImportBrowserData(){');
const autoImportEnd = html.indexOf('\n}', autoImportStart);
assert.ok(autoImportStart >= 0 && autoImportEnd > autoImportStart, 'automatic browser import gate must exist.');
const autoImportSource = html.slice(autoImportStart, autoImportEnd);
assert.ok(autoImportSource.includes('lifeLinkDesktopHostReady') && autoImportSource.includes('S?.loggedIn') && autoImportSource.includes('lifeLinkBrowserVaultIsUnlocked()'),
  'automatic profile imports must require Desktop, a signed-in account and an unlocked Browser Vault.');

console.log('LifeLink encrypted browser vault tests passed.');
})().catch(error => { console.error(error); process.exitCode = 1; });

const stableImportIdSource = html.slice(html.indexOf('function lifeLinkBrowserStableImportId('), html.indexOf('async function lifeLinkBrowserImportPasswordCsv('));
assert.ok(stableImportIdSource.includes('Math.imul(hash,16777619)'), 'import identity hashing must be deterministic');
assert.ok(html.includes("id:'credential-import-'+lifeLinkBrowserStableImportId('credential',url,username)"), 'password imports must reuse a stable identity');
assert.ok(html.includes("id:'cookie-import-'+lifeLinkBrowserStableImportId('cookie',domain,rawPath||'/',name,flag)"), 'cookie imports must reuse a stable identity');
assert.ok(!html.includes("id:'credential-import-'+Date.now()")&&!html.includes("id:'cookie-import-'+Date.now()"), 're-imports must not create new IDs each run');

// WebView2 Fill must keep the live website surface open and lift LifeLink's
// existing in-page passphrase modal above the native workspace.
const desktopShell = require('node:fs').readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml.cs', 'utf8');
const fillHandler = desktopShell.slice(desktopShell.indexOf('private async void FillLogin_Click'), desktopShell.indexOf('private async Task OpenBrowserHistoryAsync'));
assert.ok(fillHandler.includes('lifeLinkBrowserVaultFillWebsiteLogin'), 'WebView2 Fill must invoke LifeLink\'s built-in Vault login-fill workflow.');
assert.ok(fillHandler.includes('UnlockBrowserVaultAboveWorkspaceAsync'), 'Fill must unlock through LifeLink\'s built-in passphrase modal above the workspace.');
assert.ok(fillHandler.includes('Activate()') && fillHandler.includes('Topmost = true'), 'Fill must foreground the LifeLink window before prompting.');
assert.equal(fillHandler.includes('AppView.Visibility = Visibility.Collapsed'), false, 'Fill must not hide or close the active website WebView2 surface.');
assert.equal(fillHandler.includes('CollapseAppPaneImmediately()'), false, 'Fill must not switch away from the website composition surface.');
assert.equal(fillHandler.includes('iframe'), false, 'Fill must not use an iframe fallback.');
assert.ok(desktopShell.includes('private async Task<bool> AwaitBrowserVaultUnlockAsync(CoreWebView2 shell)'), 'history must await the Vault prompt result through the WebView2 message bridge, not the Promise return value.');
assert.ok(desktopShell.includes('lifelink.browserHistoryUnlockResult'), 'the Vault prompt must explicitly report unlock/cancel to the native history launcher.');
assert.ok(desktopShell.includes('private async Task OpenBrowserHistoryAsync()'), 'the native browsing-history window must exist.');
const historyHandler = desktopShell.slice(desktopShell.indexOf('private async Task OpenBrowserHistoryAsync()'), desktopShell.indexOf('private async Task<bool> EnsureBrowserVaultUnlockedForToolbarAsync'));
assert.ok(historyHandler.includes('Topmost = true') && historyHandler.includes('ShowDialog()'), 'History must open as a foreground owned window.');
const shortcutHandler = desktopShell.slice(desktopShell.indexOf('private void Window_PreviewKeyDown('), desktopShell.indexOf('private void AnimateAppPaneIn()'));
assert.ok(shortcutHandler.includes('_ = OpenBrowserHistoryAsync();'), 'Alt+Shift+H must open the actual browsing-history window.');
assert.equal(shortcutHandler.includes('lifeLinkBrowserVaultUnlockPrompt'), false, 'Alt+Shift+H must not open only the Vault prompt.');
assert.ok(desktopShell.includes('UnlockBrowserVaultAboveWorkspaceAsync(shell)'), 'the native host must lift LifeLink\'s in-page Vault modal without hiding the active website pane.');
