[CmdletBinding()]
param(
    [string]$ArchivePath
)

$ErrorActionPreference = "Stop"

$installerFolder = [IO.Path]::GetFullPath($PSScriptRoot)
$installerFolderName = "LifeLink-Installer-win-arm64"
$installRoot = "C:\Program Files\RHAQUE300\LifeLink"
$logPath = Join-Path $env:TEMP "LifeLink-install.log"

Write-Host ""
Write-Host "LifeLink Windows ARM64 installer" -ForegroundColor Cyan
Write-Host "Target: $installRoot"
Write-Host ""

$msiFiles = @(Get-ChildItem -LiteralPath $installerFolder -Filter "*.msi" -File)
if ($msiFiles.Count -ne 1) {
    throw "Expected exactly one LifeLink MSI in '$installerFolder'; found $($msiFiles.Count)."
}
$msiPath = $msiFiles[0].FullName

# Explorer's Extract All command creates a folder with the ZIP's base name.
# Also check Downloads for users who chose a custom extraction directory.
$archiveCandidates = [System.Collections.Generic.List[string]]::new()
if (-not [string]::IsNullOrWhiteSpace($ArchivePath)) {
    $archiveCandidates.Add([IO.Path]::GetFullPath($ArchivePath))
} else {
    $parent = Split-Path -Parent $installerFolder
    $folderLeaf = Split-Path -Leaf $installerFolder
    if ($folderLeaf -eq $installerFolderName) {
        $archiveCandidates.Add((Join-Path $parent ($installerFolderName + ".zip")))
    }
    $archiveCandidates.Add((Join-Path $installerFolder ($installerFolderName + ".zip")))
    if (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE)) {
        $downloads = Join-Path $env:USERPROFILE "Downloads"
        $archiveCandidates.Add((Join-Path $downloads ($installerFolderName + ".zip")))
    }
}
$archiveToDelete = $archiveCandidates |
    Select-Object -Unique |
    Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
    Select-Object -First 1

Write-Host "Requesting administrator approval for the Program Files installation..."
$arguments = '/i "{0}" VELOPACK_INSTALLDIR="{1}" /passive /norestart /L*v "{2}"' -f $msiPath, $installRoot, $logPath
$process = Start-Process -FilePath (Join-Path $env:SystemRoot "System32\msiexec.exe") -ArgumentList $arguments -Verb RunAs -Wait -PassThru

if ($process.ExitCode -notin @(0, 3010)) {
    throw "Windows Installer failed with exit code $($process.ExitCode). The downloaded ZIP and extracted installer files have been kept. Log: $logPath"
}

$stableLauncher = Join-Path $installRoot "LifeLink.exe"
$versionedApp = Join-Path $installRoot "current\LifeLink.exe"
if (-not (Test-Path -LiteralPath $stableLauncher -PathType Leaf) -or
    -not (Test-Path -LiteralPath $versionedApp -PathType Leaf)) {
    throw "Windows Installer returned success, but the expected LifeLink files were not found under '$installRoot'. The installer files have been kept for recovery. Log: $logPath"
}

Write-Host ""
Write-Host "LifeLink was installed successfully." -ForegroundColor Green
Write-Host "The downloaded installer ZIP will now be removed when cleanup finishes."
if ($process.ExitCode -eq 3010) {
    Write-Host "Windows requested a restart to complete installation."
}

# A separate process removes the ZIP and extracted files after this script exits.
$cleanupLines = [System.Collections.Generic.List[string]]::new()
$cleanupLines.Add("Start-Sleep -Seconds 3")
if ((Split-Path -Leaf $installerFolder) -eq $installerFolderName) {
    $safeFolder = $installerFolder.Replace("'", "''")
    $cleanupLines.Add("try { Remove-Item -LiteralPath '$safeFolder' -Recurse -Force -ErrorAction Stop } catch {}")
}
if ($archiveToDelete) {
    $safeArchive = ([string]$archiveToDelete).Replace("'", "''")
    $cleanupLines.Add("try { Remove-Item -LiteralPath '$safeArchive' -Force -ErrorAction Stop } catch {}")
}
$cleanupScript = $cleanupLines -join "; "
$encodedCleanup = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($cleanupScript))
$powerShell = Join-Path $env:SystemRoot "System32\WindowsPowerShell\v1.0\powershell.exe"
Start-Process -FilePath $powerShell -WorkingDirectory $env:TEMP -WindowStyle Hidden -ArgumentList @("-NoProfile", "-ExecutionPolicy", "Bypass", "-EncodedCommand", $encodedCleanup) | Out-Null

Start-Process -FilePath $stableLauncher
exit 0
