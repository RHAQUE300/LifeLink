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
Assert-NotContains $bundle 'OpenVPN|Tunnelblick|MsiPackage Id="[^"]*VPN' "The setup bundle must not chain a third-party VPN product."
Assert-Contains $release 'LifeLink-Setup-\$rid\.exe' "Release must publish a bundled setup EXE for each architecture."
Assert-Contains $release 'LifeLink-Portable-\$rid\.zip' "Release must publish a separate portable ZIP for each architecture."
Assert-Contains $release 'wix burn extract' "Release must inspect bundled installer payloads before publication."
Assert-Contains $release 'LifeLink MSI is not embedded' "Release must verify the embedded LifeLink MSI."
Assert-NotContains $build 'OpenVPN|openvpn|Tunnelblick|Acquire-OpenVpn' "PR packaging must not fetch or package a third-party VPN client."
Assert-NotContains $release 'OpenVPN|openvpn|Tunnelblick|Acquire-OpenVpn' "Release packaging must not fetch or package a third-party VPN client."
Assert-NotContains $thirdParty 'OpenVPN|openvpn|Tunnelblick' "Third-party notices must not list a VPN client dependency."
Assert-NotContains $desktopApp 'OpenVPN|OpenVpn|openvpn' "LifeLink startup must not install or verify a third-party VPN runtime."
Assert-NotContains $mainWindow 'OpenVPN|OpenVpn|openvpn|Tunnelblick' "The desktop bridge must use LifeLink's own VPN engine."
Assert-Contains $vpnEngine 'WindowsRasSstpConnector' "LifeLink must implement its own Windows SSTP connector."
Assert-Contains $vpnEngine 'rasdial\.exe' "The connector must use the Windows inbox RAS stack."
Assert-Contains $vpnCompatibility 'VpnConnectorRegistry' "Protocol compatibility must be handled by LifeLink's own connector registry."
Assert-Contains $vpnCompatibility 'WireGuard' "The protocol compatibility catalogue must include WireGuard as a future independent connector."
Assert-Contains $vpnCompatibility 'SoftEther' "The protocol compatibility catalogue must include SoftEther as a future independent connector."
Assert-Contains $vpnCompatibility 'Sstp' "The protocol compatibility catalogue must include SSTP."
Assert-Contains $docs 'does not download, install or configure any third-party VPN application' "Windows installer docs must confirm there is no external VPN prerequisite."
Assert-Contains $desktopDocs 'No third-party VPN application' "Desktop docs must explain the native VPN boundary."
Assert-Contains $macDocs 'Network Extension' "macOS docs must identify the native implementation path."
Assert-Contains $macBuild 'LifeLink-macOS-Universal\.dmg' "macOS must build an installable DMG."
Assert-Contains $macBuild 'LifeLink-macOS-Universal-Portable\.zip' "macOS must create a portable app ZIP fallback."
Assert-Contains $desktopProject '<ApplicationIcon>Assets\\lifelink\.ico</ApplicationIcon>' "Windows executable must embed the LifeLink icon."
Assert-Contains $desktopApp 'BackgroundAgentBridge\.EnsureAgentRunning' "Desktop app must still launch its background agent."
if (-not (Test-Path -LiteralPath $iconPath)) { throw "The LifeLink Windows icon file is missing." }
$iconBytes = [System.IO.File]::ReadAllBytes($iconPath)
if ($iconBytes.Length -lt 30 -or $iconBytes[0] -ne 0 -or $iconBytes[1] -ne 0 -or $iconBytes[2] -ne 1 -or $iconBytes[3] -ne 0 -or $iconBytes[4] -ne 1 -or $iconBytes[5] -ne 0) { throw "The LifeLink .ico header is invalid." }

Write-Host "LifeLink independent VPN and cross-architecture installer regression tests passed."
