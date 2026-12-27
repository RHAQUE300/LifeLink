[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$WireGuardWindowsRoot,
    [Parameter(Mandatory = $true)][string]$OutputRoot
)
$ErrorActionPreference = "Stop"
$sourceRoot = (Resolve-Path -LiteralPath $WireGuardWindowsRoot).Path
$serviceDirectory = Join-Path $sourceRoot "embeddable-dll-service"
$buildScript = Join-Path $serviceDirectory "build.bat"
$parentBuildScript = Join-Path $sourceRoot "build.bat"
if (-not (Test-Path -LiteralPath $buildScript -PathType Leaf) -or
    -not (Test-Path -LiteralPath $parentBuildScript -PathType Leaf)) {
    throw "The pinned WireGuard Windows source checkout is missing its official build scripts."
}

# The pinned upstream build uses curl without retries for its official
# git.zx2c4.com wireguard-tools snapshot. Transient 5xx responses (observed in
# hosted CI) should be retried; the upstream SHA-256 check remains unchanged.
$parentBuildContents = [System.IO.File]::ReadAllText($parentBuildScript)
$curlCommand = "curl -#fLo %1 %2 || exit /b 1"
$retryCurlCommand = "curl --retry 5 --retry-all-errors --retry-delay 2 -#fLo %1 %2 || exit /b 1"
if (-not $parentBuildContents.Contains($curlCommand, [StringComparison]::Ordinal)) {
    throw "The pinned WireGuard parent build download helper changed; review it before applying retry support."
}
$parentBuildContents = $parentBuildContents.Replace($curlCommand, $retryCurlCommand)
[System.IO.File]::WriteAllText($parentBuildScript, $parentBuildContents, [System.Text.UTF8Encoding]::new($false))

Push-Location $serviceDirectory
try {
    & $env:ComSpec /d /c "build.bat"
    if ($LASTEXITCODE -ne 0) {
        throw "The official WireGuard embeddable tunnel DLL build failed with exit code $LASTEXITCODE."
    }
}
finally { Pop-Location }

$binaryRoot = Join-Path $sourceRoot ".deps/wireguard-nt/bin"
$architectures = @(
    @{ Rid = "win-x86"; Source = "x86" },
    @{ Rid = "win-x64"; Source = "amd64" },
    @{ Rid = "win-arm64"; Source = "arm64" }
)
if (-not (Test-Path -LiteralPath $binaryRoot -PathType Container)) {
    throw "The official WireGuard build did not produce its pinned wireguard-nt binary directory."
}
New-Item -ItemType Directory -Force -Path $OutputRoot | Out-Null
$manifest = [System.Collections.Generic.List[object]]::new()
foreach ($architecture in $architectures) {
    $ridDirectory = Join-Path $OutputRoot $architecture.Rid
    New-Item -ItemType Directory -Force -Path $ridDirectory | Out-Null
    $tunnelSource = Join-Path (Join-Path $serviceDirectory $architecture.Source) "tunnel.dll"
    $wireGuardSource = Join-Path (Join-Path $binaryRoot $architecture.Source) "wireguard.dll"
    foreach ($source in @($tunnelSource, $wireGuardSource)) {
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
            throw "The official WireGuard runtime build is missing required binary: $source"
        }
    }
    Copy-Item -LiteralPath $tunnelSource -Destination (Join-Path $ridDirectory "tunnel.dll") -Force
    Copy-Item -LiteralPath $wireGuardSource -Destination (Join-Path $ridDirectory "wireguard.dll") -Force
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
Write-Host "Built and staged the official WireGuard embeddable service runtimes for x86, x64 and ARM64."
