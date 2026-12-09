const assert = require('node:assert/strict');
const fs = require('node:fs');

const chromium = JSON.parse(fs.readFileSync('browser-extension/manifest.json', 'utf8'));
const firefox = JSON.parse(fs.readFileSync('browser-extension/manifest.firefox.json', 'utf8'));
const index = fs.readFileSync('index.html', 'utf8');
const deviceInventory = fs.readFileSync('desktop/LifeLink.Desktop/DeviceInventory.cs', 'utf8');
const mainWindow = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml.cs', 'utf8');
const protocol = fs.readFileSync('desktop/LifeLink.Desktop/DesktopProtocolRouter.cs', 'utf8');

assert.equal(chromium.manifest_version, 3);
assert.equal(firefox.manifest_version, 3);
assert.equal(firefox.background.service_worker, 'service-worker.js');

// The former companion is no longer part of LifeLink's runtime. Browser data
// comes from native profile imports and explicit user-exported sensitive files.
for (const obsolete of [
  'LifeLinkBrowserRuntime',
  'lifelink-browser-runtime-extension',
  'lifeLinkBrowserOpenInProfile',
  'lifeLinkBrowserProfilesForRuntime',
  'lifeLinkBrowserCaptureEntryData',
  'lifeLinkBrowserRestoreEntryData',
  'lifeLinkBrowserVaultMigrateFromExtension'
]) assert.equal(index.includes(obsolete), false, 'obsolete companion integration remains: ' + obsolete);

assert.ok(index.includes('lifeLinkBrowserImportPasswordCsv'));
assert.ok(index.includes('lifeLinkBrowserImportCookiesFile'));
assert.ok(index.includes('lifeLinkOpenDesktopApps'));
assert.ok(index.includes('lifelink://open/apps'));
assert.ok(index.includes('Website destinations always open inside LifeLink WebView2'));

assert.ok(deviceInventory.includes('ReadFirefoxProfileName'));
assert.ok(deviceInventory.includes('ReadChromiumDownloads'));
assert.ok(deviceInventory.includes('ReadHistory'));
assert.equal(deviceInventory.includes('LaunchBrowserProfile'), false);
assert.equal(deviceInventory.includes('FindBrowserExecutable'), false);

assert.ok(mainWindow.includes('private void HandlePopupRequest'));
assert.ok(mainWindow.includes('AppView.CoreWebView2?.Navigate(target.AbsoluteUri)'));
assert.ok(mainWindow.includes('private void Bookmark_Click'));
assert.equal(mainWindow.includes('lifelink.openBrowserProfile'), false);
assert.equal(mainWindow.includes('ApplyBrowserCookies'), false);
assert.equal(mainWindow.includes('ExportWebsiteCookies'), false);
assert.equal(mainWindow.includes('BrowserVault.Store('), false);

assert.ok(protocol.includes('Registry.CurrentUser.CreateSubKey'));
assert.ok(protocol.includes('lifelink://open/apps'));
assert.ok(protocol.includes('NamedPipeServerStream'));
console.log('LifeLink native browser integration and legacy companion isolation tests passed.');
