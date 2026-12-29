const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const read = relative => fs.readFileSync(path.join(__dirname, '..', relative), 'utf8');
const project = read('desktop/LifeLink.Desktop/LifeLink.Desktop.csproj');
const app = read('desktop/LifeLink.Desktop/App.xaml.cs');
const window = read('desktop/LifeLink.Desktop/MainWindow.xaml.cs');
const agentBridge = read('desktop/LifeLink.Desktop/BackgroundAgentBridge.cs');
const agentProgram = read('desktop/LifeLink.BackgroundAgent/Program.cs');
const startupDiagnostics = read('desktop/LifeLink.Desktop/StartupDiagnostics.cs');
const release = read('.github/workflows/release-windows-arm64.yml');
const desktopBuild = read('.github/workflows/build-desktop.yml');
const bundle = read('desktop/installer/LifeLink.Bundle.wxs');
const installerScript = read('desktop/installer/Install-LifeLink.ps1');
const installDocs = read('desktop/INSTALLER.md');
const desktopDocs = read('desktop/README.md');
const notices = read('desktop/installer/THIRD_PARTY_NOTICES.md');
const html = read('index.html');
const motion = read('lifelink-motion.css');

assert.match(project, /<PackageReference Include="Velopack" Version="1\.2\.161" \/>/);
assert.match(project, /<PackageReference Include="Microsoft\.Web\.WebView2"/);
assert.match(project, /<StartupObject>LifeLink\.Desktop\.App<\/StartupObject>/);
assert.match(project, /<ApplicationIcon>Assets\\lifelink\.ico<\/ApplicationIcon>/);

const velopackStartup = app.indexOf('VelopackApp.Build()');
const wpfInitialization = app.indexOf('app.InitializeComponent()');
assert.ok(velopackStartup >= 0 && wpfInitialization > velopackStartup,
  'Velopack startup hooks must run before WPF resource initialization');
const backgroundAgentStart = app.indexOf('BackgroundAgentBridge.EnsureAgentRunning');
assert.ok(backgroundAgentStart >= 0 && backgroundAgentStart < wpfInitialization,
  'background monitoring must start before WPF initialization so it survives a UI startup failure');
assert.ok(app.includes('DesktopProtocolRouter.GetSupportedLaunchUri(_startupArguments)'));
assert.ok(app.includes('StartupDiagnostics.Write("Velopack startup hooks completed.")'));

assert.ok(agentBridge.includes('"BackgroundAgent"'));
assert.ok(agentBridge.includes('"LifeLink.BackgroundAgent.exe"'));
assert.ok(agentBridge.includes('Process.GetProcessesByName("LifeLink.BackgroundAgent")'));
assert.ok(agentBridge.includes('Process.Start(start)'));
assert.ok(agentProgram.includes('static async Task Main(string[] args)'));
assert.ok(agentProgram.includes('Per-user browser and Downloads monitoring started.'));
assert.ok(startupDiagnostics.includes('"LifeLink", "Logs", "startup.log"'));

const updaterStart = window.indexOf('private async Task CheckForDesktopUpdatesAsync');
const updaterEnd = window.indexOf('private void SendDesktopUpdateStatus', updaterStart);
assert.ok(updaterStart >= 0 && updaterEnd > updaterStart, 'desktop updater method must remain discoverable');
const updater = window.slice(updaterStart, updaterEnd);
assert.ok(updater.includes('OperatingSystem.IsWindows()'));
assert.ok(updater.includes('manager.IsInstalled') && updater.includes('manager.IsPortable'));
assert.equal((updater.match(/manager\.CheckForUpdatesAsync\(\)/g) || []).length, 1,
  'one feed check must resolve the newest compatible release');
assert.equal((updater.match(/manager\.DownloadUpdatesAsync\(update/g) || []).length, 1,
  'only the newest compatible update target may be downloaded');
assert.ok(updater.includes('update.TargetFullRelease.Version'));
assert.ok(updater.includes('manager.UpdatePendingRestart'));
assert.match(updater, /SendDesktopUpdateStatus\(\s*"ready"/,
  'a successfully downloaded update must report its staged state');
assert.ok(updater.includes('SendDesktopUpdateStatus("error"'));
assert.ok(window.includes('new GithubSource("https://github.com/RHAQUE300/LifeLink", null, false)'));
assert.ok(window.includes('_ = CheckForDesktopUpdatesAsync();'));
assert.ok(window.includes('CheckForDesktopUpdatesAsync(manual: true)'));
assert.ok(window.includes('manager.WaitExitThenApplyUpdates(pending, silent: false, restart: false)'));
assert.ok(window.includes('Closing += MainWindow_Closing'));
assert.ok(!window.includes('CloseAfterVpnDisconnectAsync'));

assert.match(desktopBuild, /rid:\s*\[win-arm64,\s*win-x64,\s*win-x86\]/);
assert.match(release, /\$rids = @\("win-x64", "win-x86", "win-arm64"\)/);
for (const workflow of [desktopBuild, release]) {
  assert.match(workflow, /dotnet publish desktop\/LifeLink\.Desktop\/LifeLink\.Desktop\.csproj/);
  assert.match(workflow, /dotnet publish desktop\/LifeLink\.BackgroundAgent\/LifeLink\.BackgroundAgent\.csproj/);
  assert.match(workflow, /LifeLink\.BackgroundAgent\.runtimeconfig\.json/);
  assert.match(workflow, /--self-contained true/);
  assert.match(workflow, /--msi/);
  assert.match(workflow, /--instLocation PerMachine/);
  assert.match(workflow, /--shortcuts StartMenuRoot/);
  assert.match(workflow, /LifeLink-Portable-/);
  assert.match(workflow, /wix burn extract/);
  assert.match(workflow, /LifeLink MSI is not embedded/);
}
assert.match(release, /LifeLink-Setup-\$rid\.exe/);
assert.match(release, /LifeLink-Installer-\$rid\.msi/);
assert.match(release, /gh release upload/);
assert.match(release, /releases\.\$rid\.json/);
assert.match(desktopBuild, /LifeLink-Setup-\$rid\.exe/);
assert.match(desktopBuild, /LifeLink-Windows-\$\{\{ matrix\.rid \}\}-Packages/);

assert.match(bundle, /<Bundle[\s\S]*Compressed="yes"/);
assert.match(bundle, /<MsiPackage[\s\S]*ForcePerMachine="yes"/);
assert.match(bundle, /SourceFile="\$\(var\.LifeLinkMsi\)"/);
assert.match(installerScript, /Expected exactly one LifeLink MSI/);
assert.match(installerScript, /C:\\Program Files\\RHAQUE300\\LifeLink/);
assert.match(installDocs, /LifeLink-Setup-win-arm64\.exe/);
assert.match(installDocs, /LifeLink-Portable-win-arm64\.zip/);
assert.match(installDocs, /LifeLink-Installer-win-arm64\.msi/);
assert.match(installDocs, /C:\\Program Files\\RHAQUE300\\LifeLink/);
assert.match(installDocs, /does not move or delete this data/);
assert.match(desktopDocs, /Windows installation and updates/);
assert.match(desktopDocs, /architecture-specific offline Setup EXE/);
assert.match(desktopDocs, /All three Windows download formats contain only LifeLink/);
assert.match(desktopDocs, /persistent local profile at/);
assert.match(desktopDocs, /checks the public GitHub release feed every time the desktop app opens/);
assert.ok(notices.trim().length > 0);

const codePaths = [];
function walk(directory) {
  for (const entry of fs.readdirSync(directory, { withFileTypes: true })) {
    const full = path.join(directory, entry.name);
    if (entry.isDirectory()) walk(full);
    else if (/\.(?:cs|xaml|csproj|wxs|ps1|cmd)$/i.test(entry.name)) codePaths.push(full);
  }
}
walk(path.join(__dirname, '..', 'desktop'));
const desktopSource = codePaths.map(file => fs.readFileSync(file, 'utf8')).join('\n');
assert.doesNotMatch(desktopSource, /\b(?:LifeLinkVpn|WindowsWireGuard|WireGuardNT|WireGuard|VpnConnector|VPN)\b/i,
  'desktop application and installer source must not retain the removed VPN feature');
for (const [name, source] of [
  ['Windows release workflow', release],
  ['Windows build workflow', desktopBuild],
  ['LifeLink main UI', html],
  ['LifeLink motion styles', motion],
  ['Windows third-party notices', notices]
]) {
  assert.doesNotMatch(source, /\b(?:Acquire-WireGuardMsi|WireGuardNT|WireGuard|LifeLinkVpnEngine|VpnConnector|ll-vpn-)\b/i,
    name + ' must not retain old VPN packaging or runtime references');
}
console.log('LifeLink Windows installer, updater and VPN-removal regression tests passed.');
