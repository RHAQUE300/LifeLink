[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$WireGuardWindowsRoot,
    [Parameter(Mandatory = $true)][string]$OutputRoot
)
$ErrorActionPreference = "Stop"

# Build only the embeddable service and its kernel runtime. Do not invoke the
# upstream all-in-one client build: it also downloads ImageMagick, make,
# wireguard-tools and unrelated desktop-client resources that LifeLink never
# ships or launches. Every downloaded archive is pinned to the hash in the
# upstream build script at the exact source revision selected by CI.
$sourceRoot = (Resolve-Path -LiteralPath $WireGuardWindowsRoot).Path
$serviceDirectory = Join-Path $sourceRoot "embeddable-dll-service"
$overlayPath = Join-Path $sourceRoot ".overlay/overlay.json"
$goModPath = Join-Path $sourceRoot "go.mod"
$localizationDirectory = Join-Path $sourceRoot "l18n"
foreach ($required in @($serviceDirectory, $overlayPath, $goModPath, $localizationDirectory)) {
    if (-not (Test-Path -LiteralPath $required)) {
        throw "The sparse WireGuard checkout is missing required embeddable source: $required"
    }
}

$dependencyRoot = Join-Path $sourceRoot ".deps"
$goRoot = Join-Path $dependencyRoot "go"
$compilerRoot = Join-Path $dependencyRoot "bin"
$wireGuardNtRoot = Join-Path $dependencyRoot "wireguard-nt"
New-Item -ItemType Directory -Force -Path $goRoot, $compilerRoot, $wireGuardNtRoot | Out-Null

function Get-VerifiedArchive {
    param([string]$Uri, [string]$Destination, [string]$ExpectedSha256)
    for ($attempt = 1; $attempt -le 5; $attempt++) {
        try {
            Write-Host "Downloading pinned essential dependency: $Uri (attempt $attempt/5)"
            & curl.exe --location --fail --silent --show-error --retry 5 --retry-all-errors --retry-delay 2 --output $Destination $Uri
            if ($LASTEXITCODE -ne 0) {
                throw "curl.exe failed with exit code $LASTEXITCODE while downloading $Uri."
            }
            $actual = (Get-FileHash -LiteralPath $Destination -Algorithm SHA256).Hash
            if (-not [string]::Equals($actual, $ExpectedSha256, [StringComparison]::OrdinalIgnoreCase)) {
                throw "SHA-256 mismatch for $Uri. Expected $ExpectedSha256; received $actual."
            }
            return
        }
        catch {
            Write-Warning "Pinned dependency download failed: $Uri. $($_.Exception.Message)"
            Remove-Item -LiteralPath $Destination -Force -ErrorAction SilentlyContinue
            if ($attempt -eq 5) { throw }
            Start-Sleep -Seconds ([Math]::Min(2 * $attempt, 10))
        }
    }
}

function Expand-VerifiedArchive {
    param([string]$Uri, [string]$Sha256, [string]$Destination, [switch]$StripTopDirectory)
    $archive = Join-Path $dependencyRoot ([Guid]::NewGuid().ToString("N") + ".zip")
    try {
        Get-VerifiedArchive -Uri $Uri -Destination $archive -ExpectedSha256 $Sha256
        New-Item -ItemType Directory -Force -Path $Destination | Out-Null
        if ($StripTopDirectory) {
            & tar.exe -xf $archive --strip-components 1 -C $Destination
        } else {
            & tar.exe -xf $archive -C $Destination
        }
        if ($LASTEXITCODE -ne 0) { throw "Could not extract verified dependency archive $Uri." }
    }
    finally {
        Remove-Item -LiteralPath $archive -Force -ErrorAction SilentlyContinue
    }
}

$goExe = Join-Path $goRoot "bin/go.exe"
$gccExe = Join-Path $compilerRoot "x86_64-w64-mingw32-gcc.exe"
$wireGuardNtBin = Join-Path $wireGuardNtRoot "bin"
if (-not (Test-Path -LiteralPath $goExe -PathType Leaf)) {
    Expand-VerifiedArchive -Uri "https://go.dev/dl/go1.27.1.windows-amd64.zip" -Sha256 "a3911b5e0e1b1053f25ed0675f4c1c6aad1e2bfcf253df2b9be4caabd2edd95d" -Destination $goRoot -StripTopDirectory
}
if (-not (Test-Path -LiteralPath $gccExe -PathType Leaf)) {
    Expand-VerifiedArchive -Uri "https://github.com/mstorsjo/llvm-mingw/releases/download/20260311/llvm-mingw-20260311-ucrt-x86_64.zip" -Sha256 "dd4c67d98959479c7be2fb6709ba074475991590848cb9d0eb2620be06b182e1" -Destination $dependencyRoot -StripTopDirectory
}
if (-not (Test-Path -LiteralPath (Join-Path $wireGuardNtBin "amd64/wireguard.dll") -PathType Leaf)) {
    Expand-VerifiedArchive -Uri "https://download.wireguard.com/wireguard-nt/wireguard-nt-1.1.zip" -Sha256 "dceb30a9bc4be48cce0f74160fc88a585a2c2627366e8f846fc6658f9038dace" -Destination $dependencyRoot
}

$env:PATH = (Join-Path $goRoot "bin") + ";" + $compilerRoot + ";" + $env:PATH
$env:GOROOT = $goRoot
$env:GOPATH = Join-Path $dependencyRoot "gopath"
$env:GOTOOLCHAIN = "local"
$env:GOOS = "windows"
$env:GOARM = "7"
$env:CGO_ENABLED = "1"
$env:CGO_CFLAGS = "-O3 -Wall -Wno-unused-function -Wno-switch -std=gnu11 -DWINVER=0x0A00"

$architectures = @(
    @{ Rid = "win-x86"; Source = "x86"; GoArch = "386"; Compiler = "i686" },
    @{ Rid = "win-x64"; Source = "amd64"; GoArch = "amd64"; Compiler = "x86_64" },
    @{ Rid = "win-arm64"; Source = "arm64"; GoArch = "arm64"; Compiler = "aarch64" }
)
New-Item -ItemType Directory -Force -Path $OutputRoot | Out-Null
$manifest = [System.Collections.Generic.List[object]]::new()

function Get-PeMachine {
    param([Parameter(Mandatory = $true)][string]$Path)
    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $reader = [System.IO.BinaryReader]::new($stream)
        $stream.Position = 0x3C
        $peOffset = $reader.ReadInt32()
        if ($peOffset -lt 64 -or $peOffset -gt ($stream.Length - 6)) {
            throw "Invalid PE header offset in $Path."
        }
        $stream.Position = $peOffset
        if ($reader.ReadUInt32() -ne 0x00004550) {
            throw "Invalid PE signature in $Path."
        }
        return [int]$reader.ReadUInt16()
    }
    finally { $stream.Dispose() }
}

foreach ($architecture in $architectures) {
    $env:GOARCH = $architecture.GoArch
    $env:CC = $architecture.Compiler + "-w64-mingw32-gcc"
    $sourceTunnel = Join-Path (Join-Path $serviceDirectory $architecture.Source) "tunnel.dll"
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $sourceTunnel) | Out-Null
    Push-Location $serviceDirectory
    try {
        & $goExe -C .. build -overlay .overlay/overlay.json -buildmode c-shared -ldflags="-w -s" -trimpath -buildvcs=false -v -o $sourceTunnel ./embeddable-dll-service
        if ($LASTEXITCODE -ne 0) { throw "The official WireGuard embeddable service build failed for $($architecture.Rid)." }
    }
    finally { Pop-Location }

    $ridDirectory = Join-Path $OutputRoot $architecture.Rid
    New-Item -ItemType Directory -Force -Path $ridDirectory | Out-Null
    $wireGuardSource = Join-Path (Join-Path $wireGuardNtBin $architecture.Source) "wireguard.dll"
    foreach ($source in @($sourceTunnel, $wireGuardSource)) {
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
            throw "The official WireGuard runtime build is missing required binary: $source"
        }
    }
    Copy-Item -LiteralPath $sourceTunnel -Destination (Join-Path $ridDirectory "tunnel.dll") -Force
    Copy-Item -LiteralPath $wireGuardSource -Destination (Join-Path $ridDirectory "wireguard.dll") -Force

    $expectedMachine = switch ($architecture.GoArch) {
        "386" { 0x014c }
        "amd64" { 0x8664 }
        "arm64" { 0xAA64 }
        default { throw "Unsupported WireGuard runtime architecture: $($architecture.GoArch)" }
    }
    foreach ($runtimeFile in @("tunnel.dll", "wireguard.dll")) {
        $runtimePath = Join-Path $ridDirectory $runtimeFile
        $machine = Get-PeMachine -Path $runtimePath
        if ($machine -ne $expectedMachine) {
            throw "$runtimeFile for $($architecture.Rid) has PE machine 0x$('{0:X4}' -f $machine), expected 0x$('{0:X4}' -f $expectedMachine)."
        }
    }

    foreach ($file in @("tunnel.dll", "wireguard.dll")) {
        $destination = Join-Path $ridDirectory $file
        $manifest.Add([pscustomobject]@{
            Runtime = $architecture.Rid
            File = $file
            Sha256 = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash.ToLowerInvariant()
        })
    }
}

$manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $OutputRoot "sha256-manifest.json") -Encoding UTF8
Write-Host "Built and staged only the official WireGuard embeddable service and its architecture-matched kernel runtime for x86, x64 and ARM64."
