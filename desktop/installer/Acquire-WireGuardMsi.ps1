[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet("win-x64", "win-x86", "win-arm64")]
    [string]$Rid,
    [Parameter(Mandatory)]
    [string]$DestinationDirectory
)
$ErrorActionPreference = "Stop"

# Pin the official vendor release and verify Windows Authenticode before use.
$version = "1.1.1"
$architecture = switch ($Rid) {
    "win-x64"   { "amd64" }
    "win-x86"   { "x86" }
    "win-arm64" { "arm64" }
}
$null = New-Item -ItemType Directory -Force -Path $DestinationDirectory
$msiName = "wireguard-$architecture-$version.msi"
$msiPath = Join-Path $DestinationDirectory $msiName
$downloadUrl = "https://download.wireguard.com/windows-client/$msiName"

Invoke-WebRequest -Uri $downloadUrl -OutFile $msiPath
if (-not (Test-Path -LiteralPath $msiPath -PathType Leaf) -or (Get-Item -LiteralPath $msiPath).Length -lt 1MB) {
    throw "The official WireGuard MSI is missing or unexpectedly small: $msiName"
}

$signature = Get-AuthenticodeSignature -FilePath $msiPath
if ($signature.Status -ne [System.Management.Automation.SignatureStatus]::Valid) {
    throw "WireGuard MSI Authenticode verification failed for $msiName. Status: $($signature.Status). Refusing to bundle it."
}
$signer = [string]$signature.SignerCertificate.Subject
if ($signer -notmatch "WireGuard LLC") {
    throw "WireGuard MSI signer did not identify the official WireGuard LLC publisher. Signer: $signer. Refusing to bundle it."
}
$sha256 = (Get-FileHash -LiteralPath $msiPath -Algorithm SHA256).Hash
Write-Host "Verified official WireGuard for Windows MSI: $msiName"
Write-Host "Authenticode signer: $signer"
Write-Host "SHA-256: $sha256"
Write-Output $msiPath
