$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$installer = Get-Content (Join-Path $root "desktop/installer/Install-LifeLink.ps1") -Raw
$launcher = Get-Content (Join-Path $root "desktop/installer/Install-LifeLink.cmd") -Raw
$readme = Get-Content (Join-Path $root "desktop/installer/README.txt") -Raw
$release = Get-Content (Join-Path $root ".github/workflows/release-windows-arm64.yml") -Raw
$build = Get-Content (Join-Path $root ".github/workflows/build-desktop.yml") -Raw
$docs = Get-Content (Join-Path $root "desktop/INSTALLER.md") -Raw
$desktopDocs = Get-Content (Join-Path $root "desktop/README.md") -Raw
$desktopProject = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/LifeLink.Desktop.csproj") -Raw
$desktopWindow = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/MainWindow.xaml") -Raw
$desktopApp = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/App.xaml.cs") -Raw
$iconPath = Join-Path $root "desktop/LifeLink.Desktop/Assets/lifelink.ico"

function Assert-Contains([string]$Text, [string]$Pattern, [string]$Message) {
    if ($Text -notmatch $Pattern) { throw $Message }
}
function Assert-NotContains([string]$Text, [string]$Pattern, [string]$Message) {
    if ($Text -match $Pattern) { throw $Message }
}

Assert-Contains $installer 'C:\\Program Files\\RHAQUE300\\LifeLink' "Installer must target C:\Program Files."
Assert-Contains $installer 'VELOPACK_INSTALLDIR=' "Installer must pass the exact installation directory to the MSI."
Assert-Contains $installer '-Verb RunAs' "MSI installation must request administrator approval."
Assert-Contains $installer 'ExitCode -notin @\(0, 3010\)' "Installer must stop on failed MSI exit codes."
Assert-Contains $installer 'current\\LifeLink\.exe' "Installer must verify the installed app files before cleanup."
Assert-Contains $installer 'Remove-Item -LiteralPath .*\$safeArchive' "Installer must delete the downloaded ZIP after installation succeeds."
Assert-Contains $installer 'Remove-Item -LiteralPath .*\$safeFolder' "Installer must clean the default extracted installer folder after success."
Assert-Contains $installer 'Find-LegacyLifeLinkInstallations' "Installer must detect recognised legacy installations."
Assert-Contains $installer 'Remove-LegacyLifeLinkInstallations' "Installer must retire recognised legacy copies after a successful install."
Assert-Contains $installer 'current\\LifeLink\.exe' "Legacy cleanup must require a real LifeLink executable."
Assert-Contains $installer 'sq\.version' "Legacy cleanup must require a Velopack installation marker."
Assert-Contains $installer 'Update\.exe' "Legacy cleanup must require the Velopack updater marker."
Assert-Contains $installer 'LOCALAPPDATA.*LifeLink' "Legacy cleanup must explicitly protect the user-data directory."
Assert-Contains $installer 'Get-Process -Name .LifeLink.' "Installer must not remove a legacy copy while LifeLink is running."
Assert-Contains $installer 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall' "Installer must detect a previous per-user MSI."
Assert-Contains $installer 'ProductCode' "Installer must retain the old per-user MSI product code for removal."
Assert-Contains $launcher 'Install-LifeLink\.ps1' "CMD launcher must run the installer script."
Assert-Contains $readme 'automatically' "Installer README must explain automatic ZIP cleanup."
Assert-Contains $release '--msi' "Release must build an MSI."
Assert-Contains $release '--instLocation PerMachine' "Release MSI must be per-machine."
Assert-Contains $release '--noPortable' "Release must not ship the portable ZIP."
Assert-Contains $release '--shortcuts StartMenuRoot' "Release must register LifeLink in the Windows Start menu."
Assert-Contains $release '--icon desktop/LifeLink.Desktop/Assets/lifelink\.ico' "Release packaging must apply the LifeLink icon to Velopack."
Assert-NotContains $release '--shortcuts None' "Release must not disable Windows shortcut registration."
Assert-Contains $build '--shortcuts StartMenuRoot' "Build preview must register LifeLink in the Windows Start menu."
Assert-Contains $build '--icon desktop/LifeLink.Desktop/Assets/lifelink\.ico' "Build preview packaging must include the LifeLink icon."
Assert-Contains $release 'LifeLink-Installer-win-arm64\.zip' "Release must upload the installer ZIP."
Assert-Contains $release 'gh release upload' "Release workflow must upload the installer ZIP to GitHub Releases."
Assert-Contains $release 'RelativeFileName.*\.nupkg' "Release must publish updater packages but not a second raw installer asset."
Assert-Contains $release 'WriteAllText.*assetJson' "Release must save the filtered Velopack asset manifest before upload."
Assert-Contains $build '--msi' "PR preview must build an MSI."
Assert-Contains $build '--instLocation PerMachine' "PR preview MSI must be per-machine."
Assert-Contains $build 'LifeLink-Installer-win-arm64\.zip' "PR preview must validate the installer ZIP."
Assert-NotContains $release 'RHAQUE300\.LifeLink-win-arm64-Portable\.zip' "Release must no longer publish the portable ZIP."
Assert-NotContains $docs 'Portable\.zip' "Installer documentation must not describe the portable distribution."
Assert-Contains $docs 'C:\\Program Files\\RHAQUE300\\LifeLink' "Documentation must show the Program Files destination."
Assert-Contains $docs 'removes the downloaded ZIP' "Documentation must explain archive cleanup."
Assert-Contains $desktopDocs 'C:\\Program Files\\RHAQUE300\\LifeLink' "Desktop README must document Program Files installation."
Assert-Contains $desktopProject '<ApplicationIcon>Assets.lifelink\.ico</ApplicationIcon>' "Windows executable must embed the LifeLink icon."
Assert-NotContains $desktopProject '<Resource Include="Assets/lifelink\.ico"' "The WPF window must not decode a separate ICO resource at startup."
Assert-NotContains $desktopWindow 'Icon="pack://application:,,,/Assets/lifelink\.ico"' "The native window must rely on the embedded executable icon rather than a separate WPF ICO resource."
Assert-Contains $desktopApp 'SetCurrentProcessExplicitAppUserModelID' "LifeLink must register a stable Windows AppUserModelID."
Assert-Contains $desktopApp 'BackgroundAgentBridge.EnsureAgentRunning' "The background runtime must launch before the main window is constructed."
Assert-Contains $desktopApp 'StartupDiagnostics.Write' "Desktop startup failures must be recorded in a persistent diagnostic log."
Assert-Contains $release 'Join-Path \$output "BackgroundAgent"' "The MSI package must include the background agent in its dedicated runtime folder."
Assert-Contains $build 'Join-Path \$desktopOutput "BackgroundAgent"' "Desktop build artifacts must include the background agent in its dedicated runtime folder."
if (-not (Test-Path -LiteralPath $iconPath)) { throw "The LifeLink Windows icon file is missing." }
$iconBytes = [System.IO.File]::ReadAllBytes($iconPath)
if ($iconBytes.Length -lt 30 -or $iconBytes[0] -ne 0 -or $iconBytes[1] -ne 0 -or $iconBytes[2] -ne 1 -or $iconBytes[3] -ne 0 -or $iconBytes[4] -ne 1 -or $iconBytes[5] -ne 0) { throw "The LifeLink .ico header is invalid." }
if ($iconBytes[6] -ne 192 -or $iconBytes[7] -ne 192) { throw "The LifeLink .ico must contain the 192x192 source logo." }
$imageLength = [BitConverter]::ToUInt32($iconBytes, 14)
$imageOffset = [BitConverter]::ToUInt32($iconBytes, 18)
if ($imageOffset -ne 22 -or $imageLength -ne ($iconBytes.Length - $imageOffset)) { throw "The LifeLink .ico image directory is inconsistent." }
$pngSignature = @(137, 80, 78, 71, 13, 10, 26, 10)
for ($i = 0; $i -lt $pngSignature.Count; $i++) { if ($iconBytes[$imageOffset + $i] -ne $pngSignature[$i]) { throw "The LifeLink .ico does not embed the original PNG logo." } }
Assert-Contains $readme 'LifeLink shortcut is registered in the Windows Start menu' "Installer README must explain Start menu registration."
Assert-Contains $docs 'Windows Start menu' "Installer documentation must explain Start menu registration."

Write-Host "LifeLink Windows per-machine installer regression tests passed."
