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


# A Velopack MSI upgrade replaces an earlier MSI with the same PackId/UpgradeCode.
# Releases before the MSI transition were portable ZIPs, so Windows Installer cannot
# see those folders as products. Discover only verifiable LifeLink Velopack roots;
# never treat the separate %LOCALAPPDATA%\LifeLink user-data directory as an install.
$script:LegacyLifeLinkRoots = [System.Collections.Generic.List[string]]::new()
$script:LegacyPerUserMsiProducts = [System.Collections.Generic.List[object]]::new()
$script:LegacyShortcutDirectories = @(
    [Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory),
    [Environment]::GetFolderPath([Environment+SpecialFolder]::StartMenu),
    [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory),
    [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonStartMenu),
    (Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar')
) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path -LiteralPath $_ -PathType Container) } |
    Select-Object -Unique

function Get-NormalizedLifeLinkPath([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return $null }
    try {
        return [IO.Path]::GetFullPath($Path).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
    } catch {
        return $null
    }
}

function Test-LifeLinkVelopackRoot([string]$Path) {
    $root = Get-NormalizedLifeLinkPath $Path
    if ([string]::IsNullOrWhiteSpace($root)) { return $false }

    $currentExe = Join-Path $root 'current\LifeLink.exe'
    $updater = Join-Path $root 'Update.exe'
    $versionMarker = Join-Path $root 'current\sq.version'
    return (Test-Path -LiteralPath $currentExe -PathType Leaf) -and
        (Test-Path -LiteralPath $updater -PathType Leaf) -and
        (Test-Path -LiteralPath $versionMarker -PathType Leaf)
}

function Add-LegacyLifeLinkRoot([string]$Path) {
    $candidate = Get-NormalizedLifeLinkPath $Path
    if ([string]::IsNullOrWhiteSpace($candidate)) { return }

    $target = Get-NormalizedLifeLinkPath $installRoot
    $userData = Get-NormalizedLifeLinkPath (Join-Path $env:LOCALAPPDATA 'LifeLink')
    if ($candidate.Equals($target, [StringComparison]::OrdinalIgnoreCase)) { return }
    if ($candidate.Equals($userData, [StringComparison]::OrdinalIgnoreCase) -or
        $candidate.StartsWith($userData + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        return
    }
    if (-not (Test-LifeLinkVelopackRoot $candidate)) { return }

    foreach ($existing in $script:LegacyLifeLinkRoots) {
        if ($existing.Equals($candidate, [StringComparison]::OrdinalIgnoreCase)) { return }
    }
    $script:LegacyLifeLinkRoots.Add($candidate)
    Write-Host "Recognised an older LifeLink installation: $candidate" -ForegroundColor Yellow
}

function Get-LegacyShortcutTargets {
    $shell = $null
    try { $shell = New-Object -ComObject WScript.Shell } catch { return }
    foreach ($directory in $script:LegacyShortcutDirectories) {
        $links = Get-ChildItem -LiteralPath $directory -Filter '*.lnk' -File -Recurse -ErrorAction SilentlyContinue
        foreach ($link in $links) {
            try {
                $shortcut = $shell.CreateShortcut($link.FullName)
                $targetPath = [string]$shortcut.TargetPath
                $targetName = [IO.Path]::GetFileName($targetPath)
                $isLifeLinkLauncher = $targetName.Equals('LifeLink.exe', [StringComparison]::OrdinalIgnoreCase)
                $isVelopackLauncher = $targetName.Equals('Update.exe', [StringComparison]::OrdinalIgnoreCase) -and
                    ([string]$shortcut.Arguments -match '(?i)LifeLink\.exe')
                if (-not $isLifeLinkLauncher -and -not $isVelopackLauncher) { continue }

                $targetDirectory = [IO.Path]::GetDirectoryName($targetPath)
                if ([IO.Path]::GetFileName($targetDirectory).Equals('current', [StringComparison]::OrdinalIgnoreCase)) {
                    $targetDirectory = [IO.Path]::GetDirectoryName($targetDirectory)
                }
                Add-LegacyLifeLinkRoot $targetDirectory
            } catch {
                # Ignore broken or unrelated shortcuts; they are not proof of an installation.
            }
        }
    }
    if ([Runtime.InteropServices.Marshal]::IsComObject($shell)) {
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell)
    }
}

function Find-LegacyLifeLinkInstallations {
    # Previous portable releases were distributed with this Velopack archive name.
    $knownRoots = @(
        (Join-Path $env:LOCALAPPDATA 'RHAQUE300.LifeLink'),
        (Join-Path $env:LOCALAPPDATA 'Programs\LifeLink'),
        (Join-Path $env:LOCALAPPDATA 'Programs\RHAQUE300.LifeLink'),
        (Join-Path $env:USERPROFILE 'Downloads\RHAQUE300.LifeLink-win-arm64-Portable'),
        (Join-Path $env:USERPROFILE 'Desktop\RHAQUE300.LifeLink-win-arm64-Portable'),
        (Join-Path $env:USERPROFILE 'Documents\RHAQUE300.LifeLink-win-arm64-Portable')
    )
    foreach ($candidate in $knownRoots) { Add-LegacyLifeLinkRoot $candidate }

    # Also inspect immediate LifeLink-named folders in the usual extraction locations.
    $searchDirectories = @(
        (Join-Path $env:USERPROFILE 'Downloads'),
        (Join-Path $env:USERPROFILE 'Desktop'),
        (Join-Path $env:USERPROFILE 'Documents'),
        (Join-Path $env:LOCALAPPDATA 'Programs')
    ) | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -Unique
    foreach ($directory in $searchDirectories) {
        Get-ChildItem -LiteralPath $directory -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -like '*LifeLink*' } |
            ForEach-Object { Add-LegacyLifeLinkRoot $_.FullName }
    }

    # Older per-user MSI installs cannot be upgraded in place by a per-machine MSI.
    # Read only LifeLink's own uninstall entries and retain their product codes for
    # post-install cleanup. Same-scope per-machine MSI upgrades remain Windows Installer's job.
    $uninstallHives = @(
        @{ Path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall'; Scope = 'PerUser' },
        @{ Path = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall'; Scope = 'PerMachine' },
        @{ Path = 'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall'; Scope = 'PerMachine' }
    )
    foreach ($hive in $uninstallHives) {
        if (-not (Test-Path -LiteralPath $hive.Path)) { continue }
        foreach ($key in (Get-ChildItem -LiteralPath $hive.Path -ErrorAction SilentlyContinue)) {
            try {
                $entry = Get-ItemProperty -LiteralPath $key.PSPath -ErrorAction Stop
                $isLifeLink = $key.PSChildName -in @('MSI:RHAQUE300.LifeLink', 'RHAQUE300.LifeLink') -or
                    ([string]$entry.DisplayName).Equals('LifeLink', [StringComparison]::OrdinalIgnoreCase)
                if (-not $isLifeLink) { continue }

                $location = [string]$entry.InstallLocation
                if (-not [string]::IsNullOrWhiteSpace($location)) { Add-LegacyLifeLinkRoot $location }

                if ($hive.Scope -eq 'PerUser') {
                    $uninstallCommand = [string]$entry.QuietUninstallString
                    if ([string]::IsNullOrWhiteSpace($uninstallCommand)) { $uninstallCommand = [string]$entry.UninstallString }
                    $productCodeMatch = [regex]::Match($uninstallCommand, '\{[0-9A-Fa-f-]{36}\}')
                    if ($productCodeMatch.Success -and
                        -not ($script:LegacyPerUserMsiProducts | Where-Object { $_.ProductCode -eq $productCodeMatch.Value })) {
                        $script:LegacyPerUserMsiProducts.Add([pscustomobject]@{
                            ProductCode = $productCodeMatch.Value
                            InstallLocation = $location
                            RegistryKey = $key.Name
                        })
                    }
                }
            } catch {
                # A stale or unreadable uninstall entry must not block a valid installation.
            }
        }
    }

    Get-LegacyShortcutTargets
}

function Remove-LegacyLifeLinkInstallations {
    $roots = @($script:LegacyLifeLinkRoots.ToArray())
    if ($roots.Count -eq 0 -and $script:LegacyPerUserMsiProducts.Count -eq 0) {
        Write-Host 'No older LifeLink installation was found in the recognised locations.'
        return
    }

    # Retire a previous per-user MSI only after the Program Files copy is verified.
    # A per-machine MSI in the same product family is upgraded automatically by MSI.
    foreach ($legacyProduct in $script:LegacyPerUserMsiProducts) {
        $legacyLog = Join-Path $env:TEMP ('LifeLink-legacy-uninstall-' + ([guid]::NewGuid().ToString('N')) + '.log')
        $uninstallArguments = '/x "{0}" /qn /norestart /L*v "{1}"' -f $legacyProduct.ProductCode, $legacyLog
        $uninstallProcess = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\msiexec.exe') -ArgumentList $uninstallArguments -Wait -PassThru
        if ($uninstallProcess.ExitCode -notin @(0, 1605, 1614, 3010)) {
            Write-Warning "The new LifeLink installation is ready, but an older per-user MSI could not be removed. Product: $($legacyProduct.ProductCode). Log: $legacyLog"
        } else {
            Write-Host 'Retired the older per-user LifeLink MSI installation.'
        }
    }

    # Remove only shortcuts that still point inside a recognised old Velopack folder.
    $shell = $null
    try { $shell = New-Object -ComObject WScript.Shell } catch { $shell = $null }
    if ($shell) {
        foreach ($directory in $script:LegacyShortcutDirectories) {
            $links = Get-ChildItem -LiteralPath $directory -Filter '*.lnk' -File -Recurse -ErrorAction SilentlyContinue
            foreach ($link in $links) {
                try {
                    $shortcut = $shell.CreateShortcut($link.FullName)
                    $targetPath = Get-NormalizedLifeLinkPath $shortcut.TargetPath
                    if ([string]::IsNullOrWhiteSpace($targetPath)) { continue }
                    foreach ($root in $roots) {
                        $prefix = $root + [IO.Path]::DirectorySeparatorChar
                        if ($targetPath.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
                            Remove-Item -LiteralPath $link.FullName -Force -ErrorAction Stop
                            break
                        }
                    }
                } catch {
                    Write-Warning "Could not remove an old LifeLink shortcut: $($link.FullName)"
                }
            }
        }
    }

    # Velopack keeps the actual LifeLink user data outside the app root, at
    # %LOCALAPPDATA%\LifeLink. Only delete an old folder after verifying its
    # Update.exe + current\sq.version + current\LifeLink.exe installation markers.
    foreach ($root in $roots) {
        if (-not (Test-LifeLinkVelopackRoot $root)) { continue }
        try {
            Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction Stop
            Write-Host "Removed the superseded LifeLink application folder: $root" -ForegroundColor Green
        } catch {
            Write-Warning "LifeLink is installed in Program Files, but the older application folder could not be removed: $root. It is safe to remove after confirming the new copy opens."
        }
    }

    if ($shell -and [Runtime.InteropServices.Marshal]::IsComObject($shell)) {
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell)
    }
}

# Do not remove a legacy folder while LifeLink is still using files from it.
$runningLifeLink = @(Get-Process -Name 'LifeLink' -ErrorAction SilentlyContinue)
if ($runningLifeLink.Count -gt 0) {
    throw 'Close every LifeLink window before installing the update. The installer will then replace the existing version instead of leaving a second copy.'
}

Find-LegacyLifeLinkInstallations
$legacyInstallRoots = @($script:LegacyLifeLinkRoots.ToArray())
if ($legacyInstallRoots.Count -gt 0) {
    Write-Host 'The new installation will replace these older portable/per-user copies after it is verified:'
    foreach ($legacyRoot in $legacyInstallRoots) { Write-Host "  $legacyRoot" }
}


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

Remove-LegacyLifeLinkInstallations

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
