const assert = require('node:assert/strict');
const fs = require('node:fs');

const project = fs.readFileSync('desktop/LifeLink.Desktop/LifeLink.Desktop.csproj', 'utf8');
const app = fs.readFileSync('desktop/LifeLink.Desktop/App.xaml.cs', 'utf8');
const vpnEngine = fs.readFileSync('desktop/LifeLink.Desktop/Vpn/LifeLinkVpnEngine.cs', 'utf8');
const window = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml.cs', 'utf8');
const windowXaml = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml', 'utf8');
const agentBridge = fs.readFileSync('desktop/LifeLink.Desktop/BackgroundAgentBridge.cs', 'utf8');
const agentProgram = fs.readFileSync('desktop/LifeLink.BackgroundAgent/Program.cs', 'utf8');
const startupDiagnostics = fs.readFileSync('desktop/LifeLink.Desktop/StartupDiagnostics.cs', 'utf8');
const release = fs.readFileSync('.github/workflows/release-windows-arm64.yml', 'utf8');
const desktopBuild = fs.readFileSync('.github/workflows/build-desktop.yml', 'utf8');
const installDocs = fs.readFileSync('desktop/INSTALLER.md', 'utf8');
const desktopDocs = fs.readFileSync('desktop/README.md', 'utf8');
const html = fs.readFileSync('index.html', 'utf8');

assert.match(project, /<PackageReference Include="Velopack" Version="1\.2\.161" \/>/);
assert.match(project, /<ApplicationDefinition Remove="App\.xaml" \/>/);
assert.match(project, /<Page Include="App\.xaml" \/>/);
assert.match(project, /<StartupObject>LifeLink\.Desktop\.App<\/StartupObject>/);
assert.ok(app.indexOf('VelopackApp.Build()') < app.indexOf('app.InitializeComponent();'),
  'Velopack hooks must execute before WPF initialization');
assert.ok(app.includes('.OnBeforeUninstallFastCallback(_ => LifeLinkVpnEngine.CleanupForInstallerLifecycle("uninstall"))'),
  'uninstall must invoke LifeLink’s verified VPN disconnect path before application files are removed');
assert.ok(app.includes('.OnBeforeUpdateFastCallback(_ => LifeLinkVpnEngine.CleanupForInstallerLifecycle("update"))'),
  'updates must disconnect the privileged tunnel before replacing the executable');
assert.ok(app.includes('CleanupForInstallerLifecycle'),
  'installer lifecycle cleanup must be implemented by the native VPN engine');
assert.match(vpnEngine, /DisconnectAsync\(CancellationToken cancellationToken\)/,
  'installer lifecycle teardown must support a bounded cancellation token');
assert.match(vpnEngine, /TimeSpan\.FromSeconds\(24\)/,
  'installer lifecycle cleanup must finish within Velopack’s 30-second hook limit');
assert.ok(app.includes('DesktopProtocolRouter.GetSupportedLaunchUri(_startupArguments)'),
  'the custom entry point must preserve LifeLink protocol launch arguments');
assert.ok(window.includes('new GithubSource("https://github.com/RHAQUE300/LifeLink", null, false)'));
assert.doesNotMatch(windowXaml, /\bIcon="pack:\/\/application:/,
  'window startup must not decode a separate ICO resource; use the executable application icon');
assert.ok(project.includes('<ApplicationIcon>Assets\\lifelink.ico</ApplicationIcon>'),
  'the native executable must retain the LifeLink icon for Windows shell integration');
assert.doesNotMatch(project, /<Resource Include="Assets\/lifelink\.ico"/,
  'do not load the single-image ICO as a WPF resource during window construction');
const backgroundAgentStart = app.indexOf('BackgroundAgentBridge.EnsureAgentRunning');
assert.ok(backgroundAgentStart >= 0 && backgroundAgentStart < app.indexOf('app.InitializeComponent()'),
  'background monitoring must start before WPF resource initialization so it survives a UI startup failure');
assert.ok(agentBridge.includes('"BackgroundAgent"'));
assert.ok(agentBridge.includes('"LifeLink.BackgroundAgent.exe"'));
assert.ok(agentBridge.includes('"host.log"'));
assert.ok(agentBridge.includes('Process.GetProcessesByName("LifeLink.BackgroundAgent")'));
assert.ok(agentBridge.includes('Process.Start(start)'));
assert.ok(agentProgram.includes('static async Task Main(string[] args)'));
assert.ok(agentProgram.includes('Per-user browser and Downloads monitoring started.'));
assert.ok(startupDiagnostics.includes('"LifeLink", "Logs", "startup.log"'));
assert.ok(app.includes('StartupDiagnostics.Write("Velopack startup hooks completed.")'));
assert.ok(window.includes('StartupDiagnostics.Write("Main window initialization failed.", ex)'));
assert.ok(release.includes('LifeLink-BackgroundAgent-$rid'));
assert.ok(release.includes('LifeLink-BackgroundAgent-win-x64') || release.includes('$rid'));
assert.ok(release.includes('Join-Path $output "BackgroundAgent"'));
assert.ok(release.includes('LifeLink.BackgroundAgent.runtimeconfig.json'));
assert.ok(desktopBuild.includes('LifeLink-BackgroundAgent-$rid'));
assert.ok(desktopBuild.includes('Join-Path $desktopOutput "BackgroundAgent"'));
assert.ok(desktopBuild.includes('LifeLink.BackgroundAgent.runtimeconfig.json'));
assert.ok(window.includes('if (!OperatingSystem.IsWindows())'),
  'the updater must remain Windows-only without excluding x64, x86 or ARM64');
assert.doesNotMatch(window, /Architecture\.Arm64|ARM64 only/,
  'the updater must not be hard-coded to one Windows architecture');
assert.ok(window.includes('manager.IsInstalled'),
  'updates must only run from a managed Velopack installation');
assert.ok(window.includes('manager.IsPortable'),
  'managed portable copies must remain supported alongside MSI installations');
assert.ok(window.includes('await manager.DownloadUpdatesAsync(update'));
const updaterStart = window.indexOf('private async Task CheckForDesktopUpdatesAsync');
const updaterEnd = window.indexOf('private void SendDesktopUpdateStatus', updaterStart);
const updater = window.slice(updaterStart, updaterEnd);
assert.equal((updater.match(/manager\.CheckForUpdatesAsync\(\)/g) || []).length, 1,
  'one GitHub feed scan must resolve the latest compatible release');
assert.equal((updater.match(/manager\.DownloadUpdatesAsync\(update/g) || []).length, 1,
  'multiple skipped releases must be staged as one latest-target update session');
assert.doesNotMatch(updater, /foreach\s*\(/,
  'the updater must not walk and install historical releases one by one');
assert.match(updater, /Download that single target once/,
  'the updater must explicitly stage only the newest compatible release');

assert.ok(window.includes('_ = CheckForDesktopUpdatesAsync();'), 'check GitHub on every successful app startup');
assert.doesNotMatch(window, /DispatcherTimer _updateCheckTimer|TimeSpan\.FromHours\(6\)|_updateCheckTimer/,
  'do not run a six-hour periodic update timer');
assert.ok(window.includes('manager.UpdatePendingRestart'));
assert.ok(window.includes('manager.WaitExitThenApplyUpdates(pending, silent: false, restart: false)'),
  'per-machine installs must allow the updater to display the required elevation prompt');
assert.match(window, /SendDesktopUpdateStatus\(\s*"ready"/,
  'a successfully staged update must be reported back to Settings');
assert.ok(window.includes('CheckForDesktopUpdatesAsync(manual: true)'));
assert.ok(html.includes("message.type==='lifelink.desktopUpdateStatus'"),
  'the Settings page must display native updater results');
assert.match(release, /push:\s*\n\s*branches:\s*\n\s*- main/);
assert.doesNotMatch(release, /workflow_run:/,
  'desktop releases must run on every main push rather than depend on another workflow');
assert.ok(window.includes('Closing += MainWindow_Closing'));
const vpnCloseStart = window.indexOf('private void MainWindow_Closing');
const vpnCloseEnd = window.indexOf('private async Task CloseAfterVpnDisconnectAsync', vpnCloseStart);
const vpnCloseHandler = window.slice(vpnCloseStart, vpnCloseEnd);
const vpnDisconnectStart = vpnCloseEnd;
const vpnDisconnectEnd = window.indexOf('private void MainWindow_Closed', vpnDisconnectStart);
const vpnDisconnectHandler = window.slice(vpnDisconnectStart, vpnDisconnectEnd);
assert.ok(vpnCloseHandler.includes('e.Cancel = true') &&
          vpnCloseHandler.includes('_ = CloseAfterVpnDisconnectAsync()'),
  'an active or uncertain VPN state must cancel normal window closing until verified disconnect finishes');
assert.ok(vpnDisconnectHandler.includes('await _lifeLinkVpnEngine.DisconnectAsync()') &&
          vpnDisconnectHandler.indexOf('await _lifeLinkVpnEngine.DisconnectAsync()') <
            vpnDisconnectHandler.indexOf('Dispatcher.BeginInvoke(new Action(Close))') &&
          vpnDisconnectHandler.includes('VPN still active'),
  'LifeLink must close only after verified VPN disconnect and remain open if teardown fails');
assert.ok(window.includes('manager.WaitExitThenApplyUpdates(pending, silent: false, restart: false)'),
  'the in-app update is applied from the post-disconnect normal closing path');
assert.match(installDocs, /Disconnect before uninstalling/i);
assert.match(desktopDocs, /before-uninstall and before-update hooks/);
assert.match(desktopDocs, /administrator approval/);
assert.match(release, /branches:\s*\n\s*- main/);
assert.match(release, /Calculate the next three-part LifeLink release version/);
assert.match(release, /\$patch -ge 100/);
assert.match(release, /\$minor -ge 100/);
assert.doesNotMatch(release, /macos-release:|needs\.windows-release\.outputs\.version/, 'Windows release must not depend on a macOS job or macOS release outputs');
assert.doesNotMatch(release, /LIFELINK_VERSION: 1\.0\.\$\{\{ github\.run_number \}\}/);
assert.match(release, /contents:\s*write/);
assert.match(release, /dotnet publish desktop\/LifeLink\.Desktop\/LifeLink\.Desktop\.csproj/);
assert.match(release, /\$rids = @\("win-x64", "win-x86", "win-arm64"\)/);
assert.match(release, /--self-contained true/);
assert.match(release, /--channel", \$rid/);
assert.match(release, /--noPortable/);
assert.match(release, /--msi/);
assert.match(release, /--instLocation PerMachine/);
assert.match(release, /--shortcuts StartMenuRoot/);
assert.ok(release.includes('--icon desktop/LifeLink.Desktop/Assets/lifelink.ico'));
assert.ok(project.includes('<ApplicationIcon>Assets\\lifelink.ico</ApplicationIcon>'));
assert.ok(app.includes('SetCurrentProcessExplicitAppUserModelID'));
assert.match(installDocs, /Windows Start menu/);
assert.match(installDocs, /official WireGuard for Windows MSI/);
assert.match(installDocs, /DO_NOT_LAUNCH=1/);
assert.ok(installDocs.includes('wireguard.exe /installtunnelservice'));
assert.match(installDocs, /does not host a replacement service/);
assert.match(installDocs, /Import WireGuard \.conf/);
assert.match(release, /LifeLink-Installer-\$rid\.msi/);
assert.match(release, /LifeLink-Portable-\$rid\.zip/);
assert.match(release, /\$packVersion = "\$\(\$env\:LIFELINK_VERSION\)-\$rid"/);
assert.match(release, /\$msiBuild = \(\[long\]\$env\:GITHUB_RUN_NUMBER \* 10\) \+ \$architectureCode/);
assert.match(release, /releases\.\$rid\.json/);
assert.match(release, /"upload", "github"/);
assert.match(release, /& vpk @uploadArgs/);
assert.match(release, /--publish/);
assert.doesNotMatch(release, /--framework webview2|--noInst/);
assert.match(release, /gh release upload/);
assert.match(release, /LifeLink-Windows-Installers-and-Portable-Fallbacks/);
assert.match(release, /--merge/);
assert.match(desktopBuild, /--msi/);
assert.match(desktopBuild, /--instLocation PerMachine/);
assert.match(desktopBuild, /--noPortable/);
assert.match(desktopBuild, /Acquire-WireGuardMsi\.ps1/);
assert.match(release, /Acquire-WireGuardMsi\.ps1/);
assert.match(desktopBuild, /wireguard-\$wireGuardArchitecture-1\.1\.1\.msi/);
assert.match(release, /wireguard-\$wireGuardArchitecture-1\.1\.1\.msi/);
const releaseWireGuardCopy = release.indexOf('Copy-Item -LiteralPath $wireGuardMsi');
const releasePortableZip = release.indexOf('Compress-Archive -Path "$output/*"');
assert.ok(releaseWireGuardCopy >= 0 && releasePortableZip > releaseWireGuardCopy,
  'the published portable download must be assembled after the signed WireGuard MSI is staged');
const desktopBuildWireGuardCopy = desktopBuild.indexOf('Copy-Item -LiteralPath $wireGuardMsi');
const desktopBuildPortableZip = desktopBuild.indexOf('Compress-Archive -Path "$desktopOutput/*"');
assert.ok(desktopBuildWireGuardCopy >= 0 && desktopBuildPortableZip > desktopBuildWireGuardCopy,
  'the CI portable artifact must include the staged WireGuard MSI');
assert.match(release, /\$updateArchive\.Entries/);
assert.match(desktopBuild, /\$updateArchive\.Entries/);
assert.match(release, /gh release upload[^\n]*\$installerPath/);
assert.doesNotMatch(desktopBuild, /third_party\/wireguard-windows|build-wireguard-runtime/,
  'desktop CI must package the official WireGuard MSI instead of building embedded runtime DLLs');
assert.doesNotMatch(release, /third_party\/wireguard-windows|build-wireguard-runtime/,
  'the release pipeline must package the official WireGuard MSI instead of building embedded runtime DLLs');
assert.match(desktopBuild, /LifeLink-Portable-\$rid\.zip/);
assert.match(desktopBuild, /LifeLink-Windows-\$\{\{ matrix\.rid \}\}-Packages/);
assert.match(desktopBuild, /rid: \[win-arm64, win-x64, win-x86\]/);
assert.doesNotMatch(desktopBuild, /--framework webview2|Setup\.exe/);
assert.match(installDocs, /LifeLink-Installer-win-x64\.msi/);
assert.match(installDocs, /LifeLink-Installer-win-x86\.msi/);
assert.match(installDocs, /LifeLink-Installer-win-arm64\.msi/);
assert.match(installDocs, /C:\\Program Files\\RHAQUE300\\LifeLink/);
assert.doesNotMatch(installDocs, /No Desktop or Start menu shortcut/);
assert.match(installDocs, /portable ZIP/i);
assert.match(installDocs, /portable ZIP contains the self-contained app, BackgroundAgent files and the architecture-matched, Authenticode-verified official WireGuard MSI/i);
assert.match(installDocs, /user-writable/);
assert.match(installDocs, /DO_NOT_LAUNCH=1/);
assert.match(desktopDocs, /LifeLink-Installer-win-arm64\.msi/);
assert.match(desktopDocs, /LifeLink-Portable-win-arm64\.zip/);
assert.match(desktopDocs, /checks the public GitHub release feed every time the desktop app opens/);
assert.match(desktopDocs, /All three Windows download formats carry the architecture-matched official WireGuard MSI/);
assert.match(desktopDocs, /portable users must manually install the bundled vendor MSI with/);
assert.match(desktopDocs, /Each full Windows Velopack update includes the architecture-matched/);
assert.doesNotMatch(desktopDocs, /every six hours|six-hour/);
assert.match(desktopDocs, /C:\\Program Files\\RHAQUE300\\LifeLink/);
assert.doesNotMatch(html, /Your app shelf contains only apps you have added and accounts you have connected\./);
console.log('LifeLink Windows x64, x86 and ARM64 GitHub updater regression tests passed.');
