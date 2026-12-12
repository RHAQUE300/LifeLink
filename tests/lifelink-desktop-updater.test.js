const assert = require('node:assert/strict');
const fs = require('node:fs');

const project = fs.readFileSync('desktop/LifeLink.Desktop/LifeLink.Desktop.csproj', 'utf8');
const app = fs.readFileSync('desktop/LifeLink.Desktop/App.xaml.cs', 'utf8');
const window = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml.cs', 'utf8');
const release = fs.readFileSync('.github/workflows/release-windows-arm64.yml', 'utf8');
const desktopBuild = fs.readFileSync('.github/workflows/build-desktop.yml', 'utf8');
const installDocs = fs.readFileSync('desktop/INSTALLER.md', 'utf8');
const desktopDocs = fs.readFileSync('desktop/README.md', 'utf8');
const html = fs.readFileSync('index.html', 'utf8');

assert.match(project, /<PackageReference Include="Velopack" Version="1\.2\.161" \/>/);
assert.match(project, /<ApplicationDefinition Remove="App\.xaml" \/>/);
assert.match(project, /<Page Include="App\.xaml" \/>/);
assert.match(project, /<StartupObject>LifeLink\.Desktop\.App<\/StartupObject>/);
assert.ok(app.indexOf('VelopackApp.Build().Run();') < app.indexOf('app.InitializeComponent();'),
  'Velopack hooks must execute before WPF initialization');
assert.ok(app.includes('DesktopProtocolRouter.GetSupportedLaunchUri(_startupArguments)'),
  'the custom entry point must preserve LifeLink protocol launch arguments');
assert.ok(window.includes('new GithubSource("https://github.com/RHAQUE300/LifeLink", null, false)'));
assert.ok(window.includes('RuntimeInformation.ProcessArchitecture != Architecture.Arm64'),
  'the first updater must be restricted to native Windows ARM64');
assert.ok(window.includes('manager.IsInstalled'),
  'updates must only run from a managed Velopack installation');
assert.ok(window.includes('manager.IsPortable'),
  'portable copies must be identified in the update path');
assert.ok(window.includes('await manager.DownloadUpdatesAsync(update'));
assert.ok(window.includes('_ = CheckForDesktopUpdatesAsync();'), 'check GitHub on every successful app startup');
assert.doesNotMatch(window, /DispatcherTimer _updateCheckTimer|TimeSpan\.FromHours\(6\)|_updateCheckTimer/,
  'do not run a six-hour periodic update timer');
assert.ok(window.includes('manager.UpdatePendingRestart'));
assert.ok(window.includes('manager.WaitExitThenApplyUpdates(pending, silent: true, restart: false)'));
assert.ok(window.includes('Closing += MainWindow_Closing'));
assert.match(release, /branches:\s*\n\s*- main/);
assert.match(release, /contents:\s*write/);
assert.match(release, /dotnet publish desktop\/LifeLink\.Desktop\/LifeLink\.Desktop\.csproj/);
assert.match(release, /--runtime win-arm64/);
assert.match(release, /--self-contained true/);
assert.match(release, /--channel win-arm64/);
assert.match(release, /--noInst/);
assert.match(release, /RHAQUE300\.LifeLink-win-arm64-Portable\.zip/);
assert.match(release, /releases\.win-arm64\.json/);
assert.match(release, /vpk upload github/);
assert.match(release, /--publish/);
assert.doesNotMatch(release, /--framework webview2|Setup\.exe/);
assert.match(release, /LifeLink-Windows-ARM64-Portable/);
assert.match(desktopBuild, /--noInst/);
assert.match(desktopBuild, /RHAQUE300\.LifeLink-win-arm64-Portable\.zip/);
assert.match(desktopBuild, /LifeLink-Windows-ARM64-Portable-Preview/);
assert.doesNotMatch(desktopBuild, /--framework webview2|Setup\.exe/);
assert.match(installDocs, /RHAQUE300\.LifeLink-win-arm64-Portable\.zip/);
assert.match(installDocs, /does not produce a Setup\.exe/);
assert.match(installDocs, /No setup wizard, desktop shortcut, Start-menu shortcut/);
assert.match(installDocs, /migrate once to the Velopack portable ZIP/);
assert.match(desktopDocs, /RHAQUE300\.LifeLink-win-arm64-Portable\.zip/);
assert.match(desktopDocs, /checks the public GitHub release feed every time the desktop app opens/);
assert.doesNotMatch(desktopDocs, /every six hours|six-hour/);
assert.match(desktopDocs, /not a raw publish folder or Setup\.exe/);
assert.doesNotMatch(html, /Your app shelf contains only apps you have added and accounts you have connected\./);
console.log('LifeLink Windows ARM64 portable GitHub updater regression tests passed.');
