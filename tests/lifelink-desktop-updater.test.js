const assert = require('node:assert/strict');
const fs = require('node:fs');

const project = fs.readFileSync('desktop/LifeLink.Desktop/LifeLink.Desktop.csproj', 'utf8');
const app = fs.readFileSync('desktop/LifeLink.Desktop/App.xaml.cs', 'utf8');
const window = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml.cs', 'utf8');
const closeStart = window.indexOf('private async Task CloseAfterVpnDisconnectAsync');
const closeEnd = window.indexOf('private void MainWindow_Closed', closeStart);
const closeVpnMethod = window.slice(closeStart, closeEnd);
const windowXaml = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml', 'utf8');
const agentBridge = fs.readFileSync('desktop/LifeLink.Desktop/BackgroundAgentBridge.cs', 'utf8');
const agentProgram = fs.readFileSync('desktop/LifeLink.BackgroundAgent/Program.cs', 'utf8');
const startupDiagnostics = fs.readFileSync('desktop/LifeLink.Desktop/StartupDiagnostics.cs', 'utf8');
const openVpnInstaller = fs.readFileSync('desktop/LifeLink.Desktop/OpenVpnDependencyInstaller.cs', 'utf8');
const wireGuardInstaller = fs.readFileSync('desktop/LifeLink.Desktop/WireGuardDependencyInstaller.cs', 'utf8');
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
assert.ok(!app.includes('OpenVpnDependencyInstaller.EnsureInstalled()') && !app.includes('WireGuardDependencyInstaller.EnsureInstalled()'),
  'the workspace must open without installing or prompting for unused VPN engines');
assert.equal((window.match(/Task\.Run\(OpenVpnDependencyInstaller\.EnsureInstalled\)/g) || []).length, 2,
  'OpenVPN must be installed on demand for VPN Gate and imported OpenVPN provider profiles');
assert.equal((window.match(/Task\.Run\(WireGuardDependencyInstaller\.EnsureInstalled\)/g) || []).length, 1,
  'WireGuard must be installed on demand only for imported WireGuard provider profiles');
assert.ok(closeVpnMethod.includes('await _openVpnEngine.DisconnectAsync()') &&
  closeVpnMethod.includes('await _wireGuardEngine.DisconnectAsync()'), 'closing LifeLink must explicitly stop both native VPN engines');
assert.ok(closeVpnMethod.includes('shutdownErrors.Add') && closeVpnMethod.includes('new AggregateException'),
  'a failure in one VPN engine must not skip cleanup of the other, and LifeLink must remain open if either tunnel shutdown is unconfirmed');
assert.ok(openVpnInstaller.includes('UseShellExecute = true') && openVpnInstaller.includes('Verb = "runas"'), 'OpenVPN updates must use an explicit Windows elevation prompt');
assert.ok(openVpnInstaller.includes('process.ExitCode is not (0 or 3010)'), 'OpenVPN MSI failures must be detected and reported');
assert.ok(openVpnInstaller.includes('ADDLOCAL={features}'), 'OpenVPN repair must install the engine without depending on its separate GUI');
assert.ok(openVpnInstaller.includes('GetInstalledVersion') && openVpnInstaller.includes('RequiredOpenVpnVersion'), 'OpenVPN must be version-checked before and after installation');
assert.ok(window.includes('Task.Run(WireGuardDependencyInstaller.EnsureInstalled)'), 'the WireGuard MSI must be installed only when a WireGuard profile is used');
assert.ok(wireGuardInstaller.includes('RequiredVersion = "1.1.1"'), 'WireGuard updates must be pinned to the verified Windows runtime');
assert.ok(wireGuardInstaller.includes('DO_NOT_LAUNCH=1'), 'WireGuard MSI installs must not open its separate manager UI');
assert.ok(wireGuardInstaller.includes('UseShellExecute = true') && wireGuardInstaller.includes('Verb = "runas"'), 'WireGuard driver installation must request an explicit Windows elevation prompt');
assert.ok(openVpnInstaller.includes('Architecture.Arm64') && openVpnInstaller.includes('Architecture.X64') && openVpnInstaller.includes('Architecture.X86'), 'OpenVPN dependency updates must support ARM64, x64 and x86');
assert.ok(window.includes('StartupDiagnostics.Write("Main window initialization failed.", ex)'));
assert.ok(release.includes('LifeLink-BackgroundAgent-$rid'));
assert.ok(release.includes('LifeLink-BackgroundAgent-win-x64') || release.includes('$rid'));
assert.ok(release.includes('Join-Path $output "BackgroundAgent"'));
assert.ok(release.includes('LifeLink.BackgroundAgent.runtimeconfig.json'));
assert.ok(desktopBuild.includes('LifeLink-BackgroundAgent-$rid'));
assert.ok(desktopBuild.includes('Acquire-WireGuardMsi.ps1'));
assert.ok(desktopBuild.includes('Verify-App-Msi-$rid'));
assert.ok(desktopBuild.includes('WireGuard MSI is missing from the full Velopack update package'));
assert.ok(desktopBuild.includes('The LifeLink MSI does not contain exactly one WireGuard runtime payload'));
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
assert.ok(release.includes('Copy-Item -LiteralPath $openVpnMsi -Destination $openVpnPayloadDirectory'));
assert.ok(release.includes('OpenVPN MSI is missing from the full Velopack update package'), 'release CI must inspect the actual .nupkg and fail if the OpenVPN dependency is absent');
assert.ok(release.includes('WireGuard MSI is missing from the full Velopack update package'), 'release CI must inspect the actual .nupkg and fail if the WireGuard dependency is absent');
assert.ok(release.includes('Acquire-WireGuardMsi.ps1') && release.includes('Verify-App-Msi-$rid'), 'the release must verify signed WireGuard runtime payloads are inside the app MSI for each architecture');
assert.ok(release.indexOf('Copy-Item -LiteralPath $openVpnMsi -Destination $openVpnPayloadDirectory') < release.indexOf('vpk pack --packId'), 'the OpenVPN MSI must be copied into the app payload before Velopack packages it');
assert.ok(release.indexOf('Compress-Archive -Path "$output/*"') < release.indexOf('Copy-Item -LiteralPath $openVpnMsi -Destination $openVpnPayloadDirectory') &&
  release.indexOf('Compress-Archive -Path "$output/*"') < release.indexOf('Copy-Item -LiteralPath $wireGuardMsi -Destination $wireGuardPayloadDirectory'), 'the portable ZIP must remain app-only');
assert.match(release, /--instLocation PerMachine/);
assert.match(release, /--shortcuts StartMenuRoot/);
assert.ok(release.includes('--icon desktop/LifeLink.Desktop/Assets/lifelink.ico'));
assert.ok(project.includes('<ApplicationIcon>Assets\\lifelink.ico</ApplicationIcon>'));
assert.ok(app.includes('SetCurrentProcessExplicitAppUserModelID'));
assert.match(installDocs, /Windows Start menu/);
assert.match(installDocs, /full update package contains the LifeLink app update plus the matching OpenVPN Community and WireGuard MSIs/);
assert.match(installDocs, /first connection attempt/);
assert.doesNotMatch(installDocs, /in-app updater updates the app payload only/);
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
assert.match(installDocs, /does not self-update/i);
assert.match(desktopDocs, /LifeLink-Installer-win-arm64\.msi/);
assert.match(desktopDocs, /LifeLink-Portable-win-arm64\.zip/);
assert.match(desktopDocs, /checks the public GitHub release feed every time the desktop app opens/);
assert.match(desktopDocs, /Each full Windows Velopack update includes the architecture-matched OpenVPN Community and WireGuard MSIs/);
assert.match(desktopDocs, /first connection attempt/);
assert.doesNotMatch(desktopDocs, /every six hours|six-hour/);
assert.match(desktopDocs, /C:\\Program Files\\RHAQUE300\\LifeLink/);
assert.doesNotMatch(html, /Your app shelf contains only apps you have added and accounts you have connected\./);
console.log('LifeLink Windows x64, x86 and ARM64 GitHub updater regression tests passed.');
