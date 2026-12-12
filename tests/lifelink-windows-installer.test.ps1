$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$installer = Get-Content (Join-Path $root "desktop/installer/Install-LifeLink.ps1") -Raw
$launcher = Get-Content (Join-Path $root "desktop/installer/Install-LifeLink.cmd") -Raw
$readme = Get-Content (Join-Path $root "desktop/installer/README.txt") -Raw
$release = Get-Content (Join-Path $root ".github/workflows/release-windows-arm64.yml") -Raw
$build = Get-Content (Join-Path $root ".github/workflows/build-desktop.yml") -Raw
$docs = Get-Content (Join-Path $root "desktop/INSTALLER.md") -Raw
$desktopDocs = Get-Content (Join-Path $root "desktop/README.md") -Raw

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
Assert-Contains $launcher 'Install-LifeLink\.ps1' "CMD launcher must run the installer script."
Assert-Contains $readme 'automatically' "Installer README must explain automatic ZIP cleanup."
Assert-Contains $release '--msi' "Release must build an MSI."
Assert-Contains $release '--instLocation PerMachine' "Release MSI must be per-machine."
Assert-Contains $release '--noPortable' "Release must not ship the portable ZIP."
Assert-Contains $release '--shortcuts None' "Release must not create Desktop or Start menu shortcuts."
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

Write-Host "LifeLink Windows per-machine installer regression tests passed."
