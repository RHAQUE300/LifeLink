$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$release = Get-Content (Join-Path $root ".github/workflows/release-windows-arm64.yml") -Raw
$bundle = Get-Content (Join-Path $root "desktop/installer/LifeLink.Bundle.wxs") -Raw
$thirdParty = Get-Content (Join-Path $root "desktop/installer/THIRD_PARTY_NOTICES.md") -Raw
$build = Get-Content (Join-Path $root ".github/workflows/build-desktop.yml") -Raw
$macBuild = Get-Content (Join-Path $root ".github/workflows/build-macos.yml") -Raw
$docs = Get-Content (Join-Path $root "desktop/INSTALLER.md") -Raw
$desktopDocs = Get-Content (Join-Path $root "desktop/README.md") -Raw
$macDocs = Get-Content (Join-Path $root "macos/README.md") -Raw
$desktopProject = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/LifeLink.Desktop.csproj") -Raw
$desktopApp = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/App.xaml.cs") -Raw
$wireGuardAcquire = Get-Content (Join-Path $root "desktop/installer/Acquire-WireGuardMsi.ps1") -Raw
$wireGuardInstaller = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/WireGuardDependencyInstaller.cs") -Raw
$wireGuardService = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/Vpn/WindowsWireGuardTunnelService.cs") -Raw
$mainWindow = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/MainWindow.xaml.cs") -Raw
$vpnEngine = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/Vpn/LifeLinkVpnEngine.cs") -Raw
$vpnCompatibility = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/Vpn/VpnProtocolCompatibility.cs") -Raw
$iconPath = Join-Path $root "desktop/LifeLink.Desktop/Assets/lifelink.ico"

function Assert-Contains([string]$Text, [string]$Pattern, [string]$Message) {
    if ($Text -notmatch $Pattern) { throw $Message }
}
function Assert-NotContains([string]$Text, [string]$Pattern, [string]$Message) {
    if ($Text -match $Pattern) { throw $Message }
}

$lifecycleStart = $vpnEngine.IndexOf("internal static void CleanupForInstallerLifecycle", [System.StringComparison]::Ordinal)
$lifecycleEnd = $vpnEngine.IndexOf("public event Action<string, string, bool>? StatusChanged", $lifecycleStart, [System.StringComparison]::Ordinal)
if ($lifecycleStart -lt 0 -or $lifecycleEnd -le $lifecycleStart) {
    throw "Could not isolate the installer VPN cleanup lifecycle method."
}
$lifecycle = $vpnEngine.Substring($lifecycleStart, $lifecycleEnd - $lifecycleStart)
Assert-Contains $lifecycle 'catch \(Exception ex\)' "Installer lifecycle must detect VPN cleanup failures."
Assert-Contains $lifecycle 'throw;' "Installer update/uninstall must abort when VPN teardown is not verified; silently continuing could orphan the SYSTEM tunnel or firewall lock."


foreach ($rid in @("win-x64", "win-x86", "win-arm64")) {
    Assert-Contains $build ([regex]::Escape($rid)) "Build matrix is missing $rid."
    Assert-Contains $release ([regex]::Escape($rid)) "Release workflow is missing $rid."
}
Assert-Contains $build 'rid: \[win-arm64, win-x64, win-x86\]' "PR packaging must cover all Windows architectures."
Assert-Contains $build 'tests/LifeLink\.Vpn\.Tests/LifeLink\.Vpn\.Tests\.csproj' "Desktop CI must execute the new native VPN tests."
Assert-Contains $release 'tests/LifeLink\.Vpn\.Tests/LifeLink\.Vpn\.Tests\.csproj' "Release CI must execute the new native VPN tests."
Assert-Contains $build '--msi' "Build validation must create real MSI installers."
Assert-Contains $build '--instLocation PerMachine' "Windows MSIs must install per machine."
Assert-Contains $build '--shortcuts StartMenuRoot' "Windows MSIs must create a Start menu shortcut."
Assert-Contains $build 'LifeLink-Portable-\$rid\.zip' "Each Windows build must create a separate portable ZIP."
Assert-Contains $build 'LifeLink-Setup-\$rid\.exe' "Every Windows architecture must build a bundled setup EXE."
Assert-Contains $build 'wix burn extract' "The Windows build must inspect the generated Burn bundle."
Assert-Contains $build 'LifeLink MSI is not embedded' "Build validation must fail if the LifeLink MSI payload is absent."
Assert-Contains $bundle 'Compressed="yes"' "The LifeLink MSI must be embedded in the setup executable."
Assert-Contains $bundle 'LifeLinkMsi' "The setup bundle must include LifeLink."
Assert-Contains $release 'LifeLink-Setup-\$rid\.exe' "Release must publish a bundled setup EXE for each architecture."
Assert-Contains $release 'LifeLink-Portable-\$rid\.zip' "Release must publish a separate portable ZIP for each architecture."
Assert-Contains $release 'wix burn extract' "Release must inspect bundled installer payloads before publication."
Assert-Contains $release 'LifeLink MSI is not embedded' "Release must verify the embedded LifeLink MSI."
Assert-Contains $vpnEngine 'WindowsRasVpnConnector' "LifeLink must implement its own native Windows RAS connector."
Assert-Contains $vpnEngine 'L2tp' "The native connector must support L2TP/IPsec."
Assert-Contains $vpnEngine 'Sstp' "The native connector must support SSTP."
Assert-Contains $vpnEngine 'rasdial\.exe' "The connector must use the Windows inbox RAS stack."
Assert-Contains $vpnCompatibility 'VpnConnectorRegistry' "Protocol compatibility must be handled by LifeLink's own connector registry."
Assert-Contains $vpnCompatibility 'WireGuard' "The protocol compatibility catalogue must include WireGuard."
Assert-Contains $build 'Acquire-WireGuardMsi\.ps1' "Desktop CI must acquire the official WireGuard MSI for each architecture."
Assert-Contains $release 'Acquire-WireGuardMsi\.ps1' "Release CI must acquire the official WireGuard MSI for each architecture."
Assert-Contains $wireGuardAcquire 'Get-AuthenticodeSignature' "The official WireGuard MSI must be Authenticode-verified before packaging."
Assert-Contains $build '\$wireGuardPayloadName' "The official WireGuard MSI must be staged into the installed LifeLink package."
Assert-Contains $release '\$wireGuardPayloadName' "The official WireGuard MSI must be staged into release packages."
Assert-Contains $thirdParty 'official WireGuard for Windows 1\.1\.1 MSI' "Third-party notices must identify the official WireGuard package."
Assert-Contains $thirdParty 'GNU General Public License version 2' "Third-party notices must identify the WireGuardNT GPL license."
Assert-Contains $thirdParty 'DO_NOT_LAUNCH=1' "Third-party notices must describe the vendor UI suppression."
Assert-Contains $thirdParty 'licenses/GPL-2\.0-WireGuardNT\.txt' "The GPL-2.0 license text must be included."

Assert-Contains $wireGuardInstaller 'DO_NOT_LAUNCH=1' "Installing WireGuard must suppress the separate vendor tray UI."
Assert-Contains $wireGuardService '/installtunnelservice' "LifeLink must use the official WireGuard tunnel installation command."
Assert-Contains $wireGuardService '/uninstalltunnelservice' "LifeLink must use the official WireGuard tunnel removal command."
Assert-NotContains $wireGuardService 'DllImport\("tunnel\.dll"' "LifeLink must not host the embeddable WireGuard tunnel DLL."
Assert-NotContains $wireGuardService 'DllImport\("wireguard\.dll"' "LifeLink must not load the WireGuardNT DLL directly."
Assert-NotContains $build 'build-wireguard-runtime' "Desktop CI must not build a LifeLink-hosted WireGuard runtime."
Assert-NotContains $release 'build-wireguard-runtime' "Release CI must not build a LifeLink-hosted WireGuard runtime."
Assert-Contains $vpnCompatibility 'SoftEther' "The protocol compatibility catalogue must include SoftEther as a future independent connector."
Assert-Contains $vpnCompatibility 'Sstp' "The protocol compatibility catalogue must include SSTP."
Assert-Contains $docs 'official WireGuard for Windows MSI' "Windows installer docs must describe the official WireGuard installation."
Assert-Contains $docs 'DO_NOT_LAUNCH=1' "Windows installer docs must explain that the vendor tray UI is suppressed."
Assert-Contains $docs 'wireguard\.exe /installtunnelservice' "Windows installer docs must describe the official WireGuard CLI."
Assert-Contains $docs 'Import WireGuard .conf' "Windows installer docs must explain the imported WireGuard profile path."
Assert-Contains $desktopDocs 'official WireGuard for Windows installation' "Desktop docs must describe the official WireGuard installation."
Assert-Contains $desktopDocs 'wireguard\.exe' "Desktop docs must describe the official WireGuard CLI integration."
Assert-Contains $macDocs 'Network Extension' "macOS docs must identify the native implementation path."
Assert-Contains $macBuild 'LifeLink-macOS-Universal\.dmg' "macOS must build an installable DMG."
Assert-Contains $macBuild 'LifeLink-macOS-Universal-Portable\.zip' "macOS must create a portable app ZIP fallback."
Assert-Contains $desktopProject '<ApplicationIcon>Assets\\lifelink\.ico</ApplicationIcon>' "Windows executable must embed the LifeLink icon."
Assert-Contains $desktopApp 'BackgroundAgentBridge\.EnsureAgentRunning' "Desktop app must still launch its background agent."
if (-not (Test-Path -LiteralPath $iconPath)) { throw "The LifeLink Windows icon file is missing." }
$iconBytes = [System.IO.File]::ReadAllBytes($iconPath)
if ($iconBytes.Length -lt 30 -or $iconBytes[0] -ne 0 -or $iconBytes[1] -ne 0 -or $iconBytes[2] -ne 1 -or $iconBytes[3] -ne 0 -or $iconBytes[4] -ne 1 -or $iconBytes[5] -ne 0) { throw "The LifeLink .ico header is invalid." }

Write-Host "LifeLink independent VPN and cross-architecture installer regression tests passed."
