$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$release = Get-Content (Join-Path $root ".github/workflows/release-windows-arm64.yml") -Raw
$build = Get-Content (Join-Path $root ".github/workflows/build-desktop.yml") -Raw
$macBuild = Get-Content (Join-Path $root ".github/workflows/build-macos.yml") -Raw
$docs = Get-Content (Join-Path $root "desktop/INSTALLER.md") -Raw
$desktopDocs = Get-Content (Join-Path $root "desktop/README.md") -Raw
$macDocs = Get-Content (Join-Path $root "macos/README.md") -Raw
$desktopProject = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/LifeLink.Desktop.csproj") -Raw
$desktopApp = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/App.xaml.cs") -Raw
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
Assert-Contains $build '--msi' "Build validation must create real MSI installers."
Assert-Contains $build '--instLocation PerMachine' "Windows MSIs must install per machine."
Assert-Contains $build '--shortcuts StartMenuRoot' "Windows MSIs must create a Start menu shortcut."
Assert-Contains $build 'LifeLink-Portable-\$rid\.zip' "Each Windows build must create a separate portable ZIP."
Assert-NotContains $build 'LifeLink-Installer-win-arm64\.zip' "Do not wrap the MSI in an installer ZIP."

Assert-Contains $release '\$rids = @\("win-x64", "win-x86", "win-arm64"\)' "Release must build every Windows architecture."
Assert-Contains $release 'LifeLink-Installer-\$rid\.msi' "Release must publish a direct MSI for each architecture."
Assert-Contains $release 'LifeLink-Portable-\$rid\.zip' "Release must publish a separate portable ZIP for each architecture."
Assert-Contains $release '\$packVersion = "\$\(\$env:LIFELINK_VERSION\)-\$rid"' "Update package versions must be unique by architecture."
Assert-Contains $release '\$msiBuild = \(\[long\]\$env:GITHUB_RUN_NUMBER \* 10\) \+ \$architectureCode' "MSI product versions must be unique and increase across releases."
Assert-Contains $release '--channel", \$rid' "Each architecture must use its own Velopack update channel."
Assert-Contains $release '--noPortable' "The MSI packaging step must not produce a second Velopack portable installer."
Assert-Contains $release '--msi' "Release must create Windows Installer packages."
Assert-Contains $release '--instLocation PerMachine' "Windows MSI installs must target the machine."
Assert-Contains $release '--shortcuts StartMenuRoot' "The MSI must register the LifeLink Start menu shortcut."
Assert-Contains $release '--merge' "All Windows channels must share one versioned GitHub release."
Assert-Contains $release '"upload", "github"' "Velopack update feeds must use the GitHub upload command."
Assert-Contains $release '& vpk @uploadArgs' "Velopack must receive the conditional architecture-channel upload arguments."
Assert-Contains $release 'RelativeFileName -match' "Only updater packages should be uploaded by Velopack."
Assert-Contains $release 'gh release upload' "MSIs and portable ZIPs must be uploaded as visible release assets."
Assert-Contains $release 'LifeLink-Installer-\*\.msi' "All Windows MSI files must be retained as build artifacts."
Assert-Contains $release 'LifeLink-Portable-\*\.zip' "All Windows portable ZIP files must be retained as build artifacts."
Assert-NotContains $release 'LifeLink-Installer-win-arm64\.zip' "The new release must not disguise an MSI as a ZIP."

Assert-Contains $macBuild 'LifeLink-macOS-Universal\.dmg' "macOS must build an installable DMG."
Assert-Contains $macBuild 'LifeLink-macOS-Universal-Portable\.zip' "macOS must create a portable app ZIP fallback."
Assert-Contains $macBuild 'ditto -c -k --sequesterRsrc --keepParent' "macOS portable ZIP must preserve app-bundle metadata."
Assert-Contains $release 'macos-release:' "The desktop release must include the macOS packages."
Assert-Contains $release 'gh release upload' "macOS packages must be published to the same release."

Assert-Contains $docs 'LifeLink-Installer-win-x64\.msi' "Windows install instructions must identify x64 MSI."
Assert-Contains $docs 'LifeLink-Installer-win-x86\.msi' "Windows install instructions must identify x86 MSI."
Assert-Contains $docs 'LifeLink-Installer-win-arm64\.msi' "Windows install instructions must identify ARM64 MSI."
Assert-Contains $docs 'portable ZIP' "Windows docs must retain the portable fallback."
Assert-Contains $docs 'does not self-update' "Windows docs must state the portable fallback update limitation."
Assert-Contains $desktopDocs 'LifeLink-Portable-win-arm64\.zip' "Desktop README must document portable ZIP fallback."
Assert-Contains $desktopDocs 'LifeLink-Installer-win-arm64\.msi' "Desktop README must document direct MSI installation."
Assert-Contains $macDocs 'LifeLink-macOS-Universal\.dmg' "macOS docs must document the DMG installer."
Assert-Contains $macDocs 'LifeLink-macOS-Universal-Portable\.zip' "macOS docs must document the portable ZIP."

Assert-Contains $desktopProject '<ApplicationIcon>Assets\\lifelink\.ico</ApplicationIcon>' "Windows executable must embed the LifeLink icon."
Assert-Contains $desktopApp 'BackgroundAgentBridge\.EnsureAgentRunning' "Desktop app must still launch its background agent."
if (-not (Test-Path -LiteralPath $iconPath)) { throw "The LifeLink Windows icon file is missing." }
$iconBytes = [System.IO.File]::ReadAllBytes($iconPath)
if ($iconBytes.Length -lt 30 -or $iconBytes[0] -ne 0 -or $iconBytes[1] -ne 0 -or $iconBytes[2] -ne 1 -or $iconBytes[3] -ne 0 -or $iconBytes[4] -ne 1 -or $iconBytes[5] -ne 0) { throw "The LifeLink .ico header is invalid." }

Write-Host "LifeLink cross-architecture installer and portable packaging regression tests passed."