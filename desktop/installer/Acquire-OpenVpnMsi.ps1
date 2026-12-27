[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet("win-x64", "win-x86", "win-arm64")]
    [string]$Rid,
    [Parameter(Mandatory)]
    [string]$DestinationDirectory
)
$ErrorActionPreference = "Stop"

# Pin upstream version and signer. Updating OpenVPN requires deliberate review.
$openVpnVersion = "2.7.10-I001"
$signingFingerprint = "F554A3687412CFFEBDEFE0A312F5F7B42F2B01E7"
$signingKeyUrl = "https://keys.openpgp.org/vks/v1/by-fingerprint/$signingFingerprint"
$architecture = switch ($Rid) {
    "win-x64"   { "amd64" }
    "win-x86"   { "x86" }
    "win-arm64" { "arm64" }
}

$null = New-Item -ItemType Directory -Force -Path $DestinationDirectory
$msiName = "OpenVPN-$openVpnVersion-$architecture.msi"
$msiPath = Join-Path $DestinationDirectory $msiName
$signaturePath = "$msiPath.asc"
$keyPath = Join-Path $DestinationDirectory "openvpn-security-key.asc"
$baseUrl = "https://swupdate.openvpn.org/community/releases"

Invoke-WebRequest -Uri "$baseUrl/$msiName" -OutFile $msiPath
Invoke-WebRequest -Uri "$baseUrl/$msiName.asc" -OutFile $signaturePath
Invoke-WebRequest -Uri $signingKeyUrl -OutFile $keyPath

if (-not (Test-Path -LiteralPath $msiPath -PathType Leaf) -or (Get-Item -LiteralPath $msiPath).Length -lt 1MB) {
    throw "The official OpenVPN MSI download is missing or unexpectedly small: $msiName"
}

if (-not (Get-Command gpg -ErrorAction SilentlyContinue)) {
    if (-not (Get-Command choco -ErrorAction SilentlyContinue)) {
        throw "GnuPG is required for signature verification, but Chocolatey is unavailable on this runner."
    }
    choco install gnupg --no-progress -y
    if ($LASTEXITCODE -ne 0) { throw "Could not install GnuPG for OpenVPN package verification." }
    $programFilesX86 = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFilesX86)
    $gpgDirectories = @(
        (Join-Path $env:ProgramFiles "GnuPG\bin"),
        (Join-Path $programFilesX86 "GnuPG\bin")
    ) | Where-Object { Test-Path (Join-Path $_ "gpg.exe") }
    if ($gpgDirectories.Count -gt 0) { $env:PATH = ($gpgDirectories -join ";") + ";" + $env:PATH }
}
if (-not (Get-Command gpg -ErrorAction SilentlyContinue)) {
    throw "GnuPG was not available; refusing to bundle an unverified OpenVPN MSI."
}

$gpgHome = Join-Path $DestinationDirectory ".gnupg"
$null = New-Item -ItemType Directory -Force -Path $gpgHome
$env:GNUPGHOME = $gpgHome
& gpg --batch --quiet --import $keyPath 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Could not import the pinned OpenVPN signing key." }

$verificationOutput = & gpg --batch --status-fd 1 --verify $signaturePath $msiPath 2>&1
$verificationExitCode = $LASTEXITCODE
$verificationText = $verificationOutput -join [Environment]::NewLine
$validSignature = $false
foreach ($statusLine in ($verificationText -split "[`r`n]+")) {
    $statusTokens = $statusLine.Split([char[]]@(' '), [StringSplitOptions]::RemoveEmptyEntries)
    if ($statusLine.StartsWith("[GNUPG:] VALIDSIG ", [StringComparison]::Ordinal) -and $statusTokens -contains $signingFingerprint) {
        $validSignature = $true
        break
    }
}
if ($verificationExitCode -ne 0 -or -not $validSignature) {
    throw "OpenVPN MSI signature verification failed for $msiName. Refusing to bundle it. $verificationText"
}

$sha256 = (Get-FileHash -LiteralPath $msiPath -Algorithm SHA256).Hash
Write-Host "Verified official OpenVPN Community MSI: $msiName"
Write-Host "Pinned signing fingerprint: $signingFingerprint"
Write-Host "SHA-256: $sha256"
Write-Output $msiPath
