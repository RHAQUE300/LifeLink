$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$release = Get-Content (Join-Path $root ".github/workflows/release-windows-arm64.yml") -Raw
$bundle = Get-Content (Join-Path $root "desktop/installer/LifeLink.Bundle.wxs") -Raw
$openVpnAcquire = Get-Content (Join-Path $root "desktop/installer/Acquire-OpenVpnMsi.ps1") -Raw
$thirdParty = Get-Content (Join-Path $root "desktop/installer/THIRD_PARTY_NOTICES.md") -Raw
$build = Get-Content (Join-Path $root ".github/workflows/build-desktop.yml") -Raw
$macBuild = Get-Content (Join-Path $root ".github/workflows/build-macos.yml") -Raw
$docs = Get-Content (Join-Path $root "desktop/INSTALLER.md") -Raw
$desktopDocs = Get-Content (Join-Path $root "desktop/README.md") -Raw
$macDocs = Get-Content (Join-Path $root "macos/README.md") -Raw
$desktopProject = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/LifeLink.Desktop.csproj") -Raw
$desktopApp = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/App.xaml.cs") -Raw
$openVpnEngine = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/OpenVpnEngine.cs") -Raw
$network = Get-Content (Join-Path $root "lifelink-network.js") -Raw
$openVpnProfileTests = Get-Content (Join-Path $root "tests/LifeLink.OpenVpn.Tests/Program.cs") -Raw
$openVpnUpdater = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/OpenVpnDependencyInstaller.cs") -Raw
$wireGuardAcquire = Get-Content (Join-Path $root "desktop/installer/Acquire-WireGuardMsi.ps1") -Raw
$wireGuardEngine = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/WireGuardTunnelEngine.cs") -Raw
$wireGuardUpdater = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/WireGuardDependencyInstaller.cs") -Raw
$mainWindow = Get-Content (Join-Path $root "desktop/LifeLink.Desktop/MainWindow.xaml.cs") -Raw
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
Assert-Contains $build 'LifeLink-Setup-\$rid\.exe' "Every Windows architecture must build a bundled setup EXE."
Assert-Contains $build 'Copy-Item -LiteralPath \\$openVpnMsi -Destination (Join-Path \\$openVpnPayloadDirectory \\$openVpnPayloadName)' "The build must stage the verified OpenVPN MSI as an opaque payload file before packaging."
Assert-Contains $build 'OpenVPN runtime payload is missing from the full Velopack update package' "Build CI must inspect the actual full update archive for the OpenVPN MSI."
if ($build.IndexOf('Copy-Item -LiteralPath $openVpnMsi -Destination (Join-Path $openVpnPayloadDirectory $openVpnPayloadName)') -gt $build.IndexOf('vpk pack --packId')) { throw "The OpenVPN MSI must be copied into the app payload before Velopack creates the update package." }
if ($build.IndexOf('Compress-Archive -Path "$desktopOutput/*"') -gt $build.IndexOf('Copy-Item -LiteralPath $openVpnMsi -Destination (Join-Path $openVpnPayloadDirectory $openVpnPayloadName)')) { throw "Portable ZIPs must remain app-only and must not silently acquire the OpenVPN installer payload." }
Assert-Contains $build 'Acquire-OpenVpnMsi\.ps1' "The Windows build must acquire the official OpenVPN MSI through the verification script."
Assert-Contains $build '\$openVpnMsi = Join-Path \$openVpnDirectory' "The build must derive the OpenVPN MSI path deterministically, not capture installer console output."
Assert-NotContains $build '\$openVpnMsi = & pwsh' "Do not capture OpenVPN acquisition console output as an MSI path."
Assert-Contains $release '\$openVpnMsi = Join-Path \$openVpnDirectory' "The release must derive the OpenVPN MSI path deterministically."
Assert-NotContains $release '\$openVpnMsi = & pwsh' "The release must not capture OpenVPN acquisition console output as an MSI path."
Assert-Contains $build 'wix burn extract' "The Windows build must inspect the generated Burn bundle."
Assert-Contains $build 'The LifeLink MSI does not contain exactly one OpenVPN runtime payload' "Build validation must fail if the OpenVPN payload is absent from the app MSI."
Assert-Contains $build 'LifeLink MSI is not embedded' "Build validation must fail if the LifeLink payload is absent."
Assert-Contains $build 'LifeLink-Setup-\$\{\{ matrix\.rid \}\}\.exe' "The build artifacts must include the bundled setup EXE."
Assert-Contains $bundle 'Compressed="yes"' "The LifeLink MSI must be embedded in the offline setup executable."
Assert-Contains $bundle 'MsiPackage Id="LifeLink"' "The offline setup must install the LifeLink MSI as its app package."
if ($bundle -match 'MsiPackage Id="OpenVPNCommunity"|MsiPackage Id="WireGuard"') { throw "Vendor VPN installers must be installed by LifeLink from its signed app payload, not launched as separate Burn UI packages." }
Assert-Contains $bundle 'ForcePerMachine="yes"' "The bundled LifeLink app must install machine-wide."
Assert-Contains $bundle 'MsiPackage Id="LifeLink"' "The offline Burn bundle must chain the LifeLink app MSI."
Assert-Contains $bundle 'LifeLinkMsi' "The bundle must include LifeLink."
Assert-NotContains $bundle 'MsiPackage Id="OpenVPNCommunity"|MsiPackage Id="WireGuard"' "The Burn package must not show a vendor setup UI; LifeLink installs its engine MSIs on demand."
Assert-Contains $openVpnAcquire '2\.7\.10-I001' "The OpenVPN package version must be deliberately pinned."
Assert-Contains $openVpnAcquire 'swupdate\.openvpn\.org/community/releases' "OpenVPN payloads must come directly from the official release host."
Assert-Contains $openVpnAcquire 'F554A3687412CFFEBDEFE0A312F5F7B42F2B01E7' "The OpenVPN signing key fingerprint must be pinned."
Assert-Contains $openVpnAcquire 'VALIDSIG' "The downloaded OpenVPN MSI detached signature must be cryptographically verified."
Assert-Contains $openVpnAcquire '"win-x64"\s+\{\s+"amd64"' "The x64 OpenVPN payload must match the Windows architecture."
Assert-Contains $openVpnAcquire '"win-x86"\s+\{\s+"x86"' "The x86 OpenVPN payload must match the Windows architecture."
Assert-Contains $openVpnAcquire '"win-arm64"\s+\{\s+"arm64"' "The ARM64 OpenVPN payload must match the Windows architecture."
Assert-Contains $openVpnEngine 'Registry\.LocalMachine\.OpenSubKey' "OpenVPN runtime discovery must check registered MSI install locations."
Assert-Contains $openVpnUpdater 'RequiredOpenVpnVersion = "2\.7\.10"' "The in-app update dependency version must be pinned."
Assert-Contains $openVpnUpdater 'Verb = "runas"' "The in-app OpenVPN MSI must request Windows administrator approval."
Assert-Contains $openVpnUpdater 'process\.ExitCode is not' "OpenVPN MSI failures must be detected and reported to the OpenVPN provider option."
Assert-Contains $openVpnUpdater 'Architecture\.Arm64' "The in-app updater must select the ARM64 OpenVPN payload."
Assert-Contains $openVpnUpdater 'Architecture\.X64' "The in-app updater must select the x64 OpenVPN payload."
Assert-Contains $openVpnUpdater 'Architecture\.X86' "The in-app updater must select the x86 OpenVPN payload."
Assert-Contains $openVpnUpdater 'IsRuntimeExecutableHealthy' "The dependency gate must execute OpenVPN itself to detect missing or unloadable runtime files."
Assert-Contains $openVpnUpdater 'IsOpenVpnRegistered' "The dependency gate must detect a registered OpenVPN installation even when openvpn.exe is missing."
Assert-Contains $openVpnUpdater 'var repairExistingInstallation = IsOpenVpnRegistered' "Only a registered OpenVPN MSI installation should use MSI repair mode; portable binaries should use a normal install."
Assert-Contains $openVpnUpdater 'openvpn\.exe --version|--version' "The dependency gate must verify that the installed OpenVPN executable can load and start."
Assert-Contains $openVpnUpdater 'REINSTALL=ALL REINSTALLMODE=vomus' "An incomplete registered OpenVPN installation must be repaired from the bundled MSI rather than accepted based on file version alone."
Assert-Contains $openVpnEngine 'ConnectProfileAsync' "The native VPN engine must accept user-imported third-party OpenVPN profiles."
Assert-Contains $openVpnEngine 'PrepareImportedProfile' "Imported profiles must use the dedicated safe profile parser."
Assert-Contains $openVpnEngine 'IsValidRemoteHost' "Imported profiles must accept validated provider hostnames without accepting arbitrary URL values."
Assert-Contains $openVpnEngine 'external username/password file' "Imported profiles that depend on missing external credential files must fail clearly."
Assert-Contains $mainWindow 'lifelink\.vpn\.connectProfile' "The desktop bridge must route imported OpenVPN profiles to the native engine."
Assert-Contains $network 'Use another VPN provider' "The manual VPN page must expose a unified provider importer."
Assert-Contains $network 'data-vpn-profile-file' "The VPN page must accept user-selected OpenVPN profile files."
Assert-Contains $network 'lifelink\.vpn\.connectProfile' "The UI must send imported profiles through the native LifeLink VPN engine."
Assert-Contains $network 'not saved to your LifeLink account' "Imported VPN credentials must not be persisted to the LifeLink account."
Assert-Contains $openVpnProfileTests 'embedded CA certificate blocks must remain intact' "The executable OpenVPN tests must cover embedded certificate blocks."
Assert-Contains $build 'dotnet run --project tests/LifeLink.OpenVpn.Tests/LifeLink.OpenVpn.Tests.csproj' "Desktop CI must execute the native OpenVPN profile tests."
Assert-Contains $release 'dotnet run --project tests/LifeLink.OpenVpn.Tests/LifeLink.OpenVpn.Tests.csproj' "Release CI must execute the native OpenVPN profile tests."
Assert-Contains $openVpnEngine 'connectTimeoutSeconds = 240' "Slow public relays must be given enough time to complete TLS negotiation before the engine terminates the attempt."
Assert-Contains $openVpnEngine 'SaveDiagnostics' "OpenVPN failures must preserve diagnostic logs before the temporary session directory is cleaned up."
Assert-Contains $openVpnEngine 'last-attempt\.txt' "The latest OpenVPN failure log must remain available outside the temporary session directory."
Assert-Contains $openVpnEngine 'OpenVPN log \(last 240 lines\)' "Persistent VPN diagnostics must include the actual OpenVPN log output."
Assert-Contains $openVpnEngine '--verb 4' "OpenVPN must emit enough connection detail to diagnose TLS and authentication failures."
Assert-Contains $network 'Last VPN failure · saved across refreshes' "The VPN UI must keep the last connection failure visible after a page refresh."
Assert-Contains $network 'lifelink\.vpn\.diagnostics\.v1' "VPN diagnostic history must persist in local storage."
Assert-Contains $network '}, 8000\)' "Automatic failover must leave time to read the failure before starting the next relay."
Assert-Contains $openVpnEngine 'StopFailedProcessAsync' "Failed VPN connection attempts must stop the OpenVPN process before retrying."
Assert-Contains $openVpnEngine 'allow-compression asym' "Legacy VPN Gate compression must be receive-only to reduce compression side-channel risk."
Assert-Contains $openVpnEngine 'IsSupportedOpenVpnVersion' "LifeLink must reject OpenVPN runtimes older than the bundled 2.7.10 dependency."
Assert-Contains $openVpnEngine 'requires OpenVPN Community 2.7.10 or newer' "An unsupported portable OpenVPN runtime must produce an actionable error."
Assert-Contains $openVpnEngine 'data-ciphers DEFAULT:' "OpenVPN 2.7 must negotiate legacy AES-CBC ciphers used by VPN Gate when the profile requests them."
Assert-Contains $openVpnEngine 'unsupported or insecure data-channel cipher' "Weak or unsupported VPN Gate ciphers must fail clearly rather than silently fail negotiation."
Assert-Contains $openVpnEngine 'activeInlineBlock' "OpenVPN profiles must preserve and validate inline certificate and key blocks."
Assert-Contains $openVpnEngine 'unterminated inline credential block' "Malformed inline OpenVPN credentials must fail with a clear error."
Assert-Contains $openVpnEngine 'discardInlineBlock' "Embedded VPN Gate credentials must be replaced by LifeLink's managed credential file."
Assert-Contains $openVpnEngine 'VPN monitoring failed; LifeLink stopped the OpenVPN process' "A failed VPN monitor must stop an unverified tunnel."
$disconnectStart = $openVpnEngine.IndexOf('public async Task DisconnectAsync()')
$disconnectEnd = $openVpnEngine.IndexOf('private async Task WatchAsync(', $disconnectStart)
if ($disconnectStart -lt 0 -or $disconnectEnd -le $disconnectStart) { throw "Could not isolate the OpenVPN disconnect lifecycle for regression checks." }
$disconnectMethod = $openVpnEngine.Substring($disconnectStart, $disconnectEnd - $disconnectStart)
Assert-Contains $disconnectMethod 'ManagementCommandAsync\(port, password, "signal SIGTERM"\)' "Disconnect must retry through the authenticated management channel if the persistent client is unavailable."
Assert-Contains $disconnectMethod 'child\.Kill\(entireProcessTree: true\)' "Disconnect must force-stop OpenVPN if both authenticated management paths fail."
Assert-Contains $openVpnEngine 'OpenVPN emergency cleanup failed' "Abnormal engine disposal must attempt to stop a remaining OpenVPN process."
Assert-Contains $openVpnEngine 'ManagementCommandAsync' "OpenVPN lifecycle control must use the authenticated management channel."
Assert-Contains $openVpnEngine 'ConnectAsync\(IPAddress\.Loopback, port\)' "The management channel must connect only to the local loopback interface."
Assert-Contains $openVpnEngine 'OpenVPN Management Interface' "The management channel must verify the OpenVPN service banner after authentication and before control commands."
Assert-Contains $openVpnEngine 'ENTER PASSWORD:' "The management channel must wait for OpenVPN's password prompt."
Assert-Contains $openVpnEngine 'SUCCESS: password is correct' "The management channel must require the exact successful password response."
Assert-Contains $openVpnEngine 'response\.StartsWith\("SUCCESS:"' "The management channel must require the command to be accepted."
Assert-Contains $openVpnEngine 'askpass' "The engine must reject profiles that would trigger an unattended private-key passphrase prompt."
Assert-Contains $openVpnEngine 'IsPublicIpv4' "The native engine must reject private and reserved relay addresses."
Assert-Contains $openVpnEngine 'Regex\.Matches' "Route verification must consider multiple VPN adapters rather than only the first route entry."
Assert-Contains $openVpnEngine 'ReadToEndAsync' "Route-table output must be drained asynchronously so the five-second timeout is effective."
Assert-Contains $openVpnEngine 'HasSplitDefaultRoutes' "Tunnel verification must validate both split default routes on the same gateway and interface."
Assert-Contains $openVpnEngine 'routeLossStartedUtc' "An established VPN must be monitored for lost system-wide routes."
Assert-Contains $openVpnEngine 'OpenVPN exited before establishing the VPN tunnel' "Early OpenVPN process exits must report a useful connection failure."
Assert-Contains $thirdParty 'OpenVPN Community 2\.7\.10' "Bundled OpenVPN third-party notices must identify the upstream component version."
Assert-Contains $thirdParty 'openvpn-2\.7\.10\.tar\.gz' "Bundled OpenVPN notices must link to the corresponding upstream source archive."

Assert-Contains $release '\$rids = @\("win-x64", "win-x86", "win-arm64"\)' "Release must build every Windows architecture."
Assert-NotContains $release 'gh release upload "v\$env:LIFELINK_VERSION" \$setupPath \$installerPath' "The public release must not advertise the app-only MSI as the complete installer."
Assert-Contains $release 'LifeLink-Setup-\$rid\.exe' "Release must publish a bundled setup EXE for each architecture."
Assert-Contains $release 'wix burn extract' "Release must inspect bundled installer payloads before publication."
Assert-Contains $release 'The LifeLink MSI does not contain exactly one OpenVPN runtime payload' "Release must verify the OpenVPN payload inside the app MSI."
Assert-Contains $release 'Copy-Item -LiteralPath \\$openVpnMsi -Destination (Join-Path \\$openVpnPayloadDirectory \\$openVpnPayloadName)' "The release must stage the verified OpenVPN MSI as an opaque payload file before packaging."
Assert-Contains $release 'OpenVPN runtime payload is missing from the full Velopack update package' "Release CI must inspect the actual update archive for the OpenVPN MSI."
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
if ($release.IndexOf('Copy-Item -LiteralPath $openVpnMsi -Destination (Join-Path $openVpnPayloadDirectory $openVpnPayloadName)') -gt $release.IndexOf('vpk pack --packId')) { throw "The OpenVPN MSI must be copied into the app payload before Velopack creates the update package." }
if ($release.IndexOf('Compress-Archive -Path "$output/*"') -gt $release.IndexOf('Copy-Item -LiteralPath $openVpnMsi -Destination (Join-Path $openVpnPayloadDirectory $openVpnPayloadName)')) { throw "Portable ZIPs must remain app-only and must not silently acquire an installer payload." }
Assert-Contains $release 'LifeLink-Installer-\*\.msi' "All Windows MSI files must be retained as build artifacts."
Assert-Contains $release 'LifeLink-Portable-\*\.zip' "All Windows portable ZIP files must be retained as build artifacts."
Assert-Contains $release 'LifeLink-Setup-\*\.exe' "Bundled setup EXEs must be retained as release artifacts."
Assert-NotContains $release 'LifeLink-Installer-win-arm64\.zip' "The new release must not disguise an MSI as a ZIP."

Assert-Contains $macBuild 'LifeLink-macOS-Universal\.dmg' "macOS must build an installable DMG."
Assert-Contains $macBuild 'LifeLink-macOS-Universal-Portable\.zip' "macOS must create a portable app ZIP fallback."
Assert-Contains $macBuild 'ditto -c -k --sequesterRsrc --keepParent' "macOS portable ZIP must preserve app-bundle metadata."
Assert-Contains $macBuild 'workflow_dispatch:' "macOS packages must remain manually buildable without blocking Windows releases."
Assert-Contains $macBuild 'inputs.release_tag' "Manual macOS packaging must support publishing to an existing release."

Assert-Contains $docs 'LifeLink-Installer-win-x64\.msi' "Windows install instructions must identify x64 MSI."
Assert-Contains $docs 'LifeLink-Installer-win-x86\.msi' "Windows install instructions must identify x86 MSI."
Assert-Contains $docs 'LifeLink-Installer-win-arm64\.msi' "Windows install instructions must identify ARM64 MSI."
Assert-Contains $docs 'LifeLink-Setup-win-x64\.exe' "Windows install instructions must recommend the x64 bundled setup."
Assert-Contains $docs 'LifeLink-Setup-win-x86\.exe' "Windows install instructions must recommend the x86 bundled setup."
Assert-Contains $docs 'LifeLink-Setup-win-arm64\.exe' "Windows install instructions must recommend the ARM64 bundled setup."
Assert-Contains $docs 'offline setup EXE' "Windows docs must state that the recommended bundle works offline."
Assert-Contains $docs 'full update package contains the LifeLink app update plus the matching OpenVPN Community and WireGuard MSIs' "Windows docs must confirm both engines are delivered through in-app updates."
Assert-Contains $docs 'remain installed' "Windows docs must explain both VPN runtimes remain installed after LifeLink removal."
Assert-Contains $docs 'Portable ZIP copies do not self-update' "Portable installs must have a documented migration path to the bundled setup."
Assert-Contains $docs 'Both MSI packages are signature-verified during CI' "Windows docs must document signature verification for both VPN runtimes."
Assert-Contains $docs 'portable ZIP' "Windows docs must retain the portable fallback."
Assert-Contains $docs 'does not self-update' "Windows docs must state the portable fallback update limitation."
Assert-Contains $desktopDocs 'LifeLink-Setup-win-arm64\.exe' "Desktop README must recommend the bundled ARM64 setup EXE."
Assert-Contains $desktopDocs 'LifeLink-Setup-win-x64\.exe' "Desktop README must document the x64 bundled setup EXE."
Assert-Contains $desktopDocs 'WireGuard for Windows MSIs as application payload files' "Desktop README must explain the bundled WireGuard component."
Assert-Contains $desktopDocs 'LifeLink-Portable-win-arm64\.zip' "Desktop README must document portable ZIP fallback."
Assert-Contains $desktopDocs 'standalone MSI fallbacks rather than Burn bundles' "Desktop README must distinguish standalone MSI fallbacks from the bundled setup."
Assert-Contains $macDocs 'LifeLink-macOS-Universal\.dmg' "macOS docs must document the DMG installer."
Assert-Contains $macDocs 'LifeLink-macOS-Universal-Portable\.zip' "macOS docs must document the portable ZIP."

Assert-Contains $desktopProject '<ApplicationIcon>Assets\\lifelink\.ico</ApplicationIcon>' "Windows executable must embed the LifeLink icon."
Assert-Contains $desktopApp 'BackgroundAgentBridge\.EnsureAgentRunning' "Desktop app must still launch its background agent."
if (-not (Test-Path -LiteralPath $iconPath)) { throw "The LifeLink Windows icon file is missing." }
$iconBytes = [System.IO.File]::ReadAllBytes($iconPath)
if ($iconBytes.Length -lt 30 -or $iconBytes[0] -ne 0 -or $iconBytes[1] -ne 0 -or $iconBytes[2] -ne 1 -or $iconBytes[3] -ne 0 -or $iconBytes[4] -ne 1 -or $iconBytes[5] -ne 0) { throw "The LifeLink .ico header is invalid." }


# Unified VPN engines: both protocols use the LifeLink-owned interface and native bridge.
Assert-Contains $build 'Acquire-WireGuardMsi\.ps1' "The Windows build must acquire the official signed WireGuard MSI."
Assert-Contains $release 'Acquire-WireGuardMsi\.ps1' "The Windows release must acquire the official signed WireGuard MSI."
Assert-Contains $build 'Verify-App-Msi-\$rid' "Build CI must inspect the LifeLink MSI administrative image."
Assert-Contains $release 'Verify-App-Msi-\$rid' "Release CI must inspect the LifeLink MSI administrative image."
Assert-Contains $build 'The LifeLink MSI does not contain exactly one OpenVPN runtime payload' "Build CI must verify the OpenVPN MSI inside the LifeLink app package."
Assert-Contains $release 'The LifeLink MSI does not contain exactly one OpenVPN runtime payload' "Release CI must verify the OpenVPN MSI inside the LifeLink app package."
Assert-Contains $build 'The LifeLink MSI does not contain exactly one WireGuard runtime payload' "Build CI must verify the WireGuard MSI inside the LifeLink app package."
Assert-Contains $release 'The LifeLink MSI does not contain exactly one WireGuard runtime payload' "Release CI must verify the WireGuard MSI inside the LifeLink app package."
Assert-Contains $build 'WireGuard runtime payload is missing from the full Velopack update package' "Build CI must inspect the actual full update archive for WireGuard."
Assert-Contains $release 'WireGuard runtime payload is missing from the full Velopack update package' "Release CI must inspect the actual full update archive for WireGuard."
Assert-Contains $build 'The LifeLink MSI does not contain exactly one WireGuard runtime payload' "Build validation must fail if WireGuard is absent from the app MSI."
Assert-Contains $release 'The LifeLink MSI does not contain exactly one WireGuard runtime payload' "Release validation must fail if WireGuard is absent from the app MSI."
Assert-Contains $build 'Join-Path \$desktopOutput "WireGuard"' "Build updates must stage WireGuard in the app update payload."
Assert-Contains $release 'Join-Path \$output "WireGuard"' "Release updates must stage WireGuard in the app update payload."

if ($bundle -match 'MsiPackage Id="WireGuard"|MsiPackage Id="OpenVPNCommunity"') { throw "The Burn chain must not show separate VPN product UI; LifeLink installs engines in-app." }
Assert-Contains $bundle 'MsiPackage Id="LifeLink"' "The only Burn MSI package must be LifeLink."

Assert-Contains $wireGuardAcquire '1\.1\.1' "The WireGuard dependency version must be pinned."
Assert-Contains $wireGuardAcquire 'download\.wireguard\.com/windows-client' "WireGuard packages must come from the official download host."
Assert-Contains $wireGuardAcquire 'Get-AuthenticodeSignature' "WireGuard installer payloads must be Authenticode verified."
Assert-Contains $wireGuardAcquire 'SignatureStatus\]::Valid' "WireGuard installer payloads must have a valid Authenticode signature."
Assert-Contains $wireGuardAcquire 'SignerCertificate\.Subject' "WireGuard signature verification must inspect the signer identity."
Assert-Contains $wireGuardAcquire '"win-x64"\s+\{\s+"amd64"' "The x64 WireGuard MSI must match the Windows architecture."
Assert-Contains $wireGuardAcquire '"win-x86"\s+\{\s+"x86"' "The x86 WireGuard MSI must match the Windows architecture."
Assert-Contains $wireGuardAcquire '"win-arm64"\s+\{\s+"arm64"' "The ARM64 WireGuard MSI must match the Windows architecture."

Assert-Contains $wireGuardUpdater 'RequiredVersion = "1\.1\.1"' "The installed WireGuard runtime version must be checked against the pinned version."
Assert-Contains $wireGuardUpdater 'DO_NOT_LAUNCH=1' "WireGuard updates must not open the separate manager UI."
Assert-Contains $wireGuardUpdater 'Verb = "runas"' "WireGuard driver installation must request Windows administrator approval."
Assert-Contains $openVpnUpdater 'ADDLOCAL=\{features\}' "OpenVPN repair must omit its separate GUI feature."
Assert-Contains $wireGuardEngine '/installtunnelservice' "LifeLink must install WireGuard tunnels through the native service interface."
Assert-Contains $wireGuardEngine '/uninstalltunnelservice' "LifeLink must remove its WireGuard tunnel service on disconnect."
Assert-Contains $wireGuardEngine 'latest-handshakes' "LifeLink must wait for an authenticated WireGuard handshake before showing connected."
Assert-Contains $wireGuardEngine 'ReadTransferAsync' "LifeLink must poll WireGuard peer transfer counters."
Assert-Contains $wireGuardEngine '"transfer"' "LifeLink must read the WireGuard receive and transmit counters."
Assert-Contains $wireGuardEngine 'icacls\.exe' "WireGuard private keys must be protected with a Windows ACL."
Assert-Contains $wireGuardEngine 'SpecialFolder\.LocalApplicationData' "WireGuard private keys must be staged in user-local app data before elevation."
Assert-Contains $wireGuardEngine 'ArgumentList\.Add\("/grant:r"\)' "WireGuard ACL rules must explicitly set each protected principal."
Assert-Contains $wireGuardEngine 'unsupported or unsafe setting' "WireGuard profile hooks and unknown settings must be rejected."
Assert-Contains $wireGuardEngine 'WireGuardTunnel' "LifeLink must manage its own named WireGuard tunnel service."

Assert-Contains $mainWindow 'GetString\(message, "profileType"\)' "The desktop bridge must receive the selected profile protocol."
Assert-Contains $mainWindow '_wireGuardEngine\.ConnectProfileAsync' "WireGuard profiles must route through the native WireGuard engine."
Assert-Contains $network 'detectImportedProfileType' "The UI must detect the provider protocol before dispatch."
Assert-Contains $network 'profileType' "The UI must send protocol type through the shared native bridge."
Assert-Contains $network 'state\.activeProfileType === ''wireguard''' "The floating island must identify imported WireGuard sessions."
Assert-Contains $network 'Use another VPN provider' "The provider importer must be unified across supported protocols."

Assert-Contains $openVpnProfileTests 'PrepareWireGuard' "Native regression tests must call the WireGuard profile validator."
Assert-Contains $openVpnProfileTests 'validWireGuard' "Native regression tests must include a valid WireGuard configuration."
Assert-Contains $openVpnProfileTests 'PostUp' "Native regression tests must reject unsafe WireGuard command hooks."
Assert-NotContains $desktopApp 'OpenVpnDependencyInstaller\.EnsureInstalled|WireGuardDependencyInstaller\.EnsureInstalled' "LifeLink must not prompt for VPN dependencies at app startup."
Assert-Contains $mainWindow 'Task\.Run\(OpenVpnDependencyInstaller\.EnsureInstalled\)' "OpenVPN must be installed on demand only when the user attempts an OpenVPN connection."
Assert-Contains $mainWindow 'Task\.Run\(WireGuardDependencyInstaller\.EnsureInstalled\)' "WireGuard must be installed on demand only when the user attempts a WireGuard connection."
Assert-Contains $mainWindow 'shutdownErrors\.Add' "Shutdown must continue to attempt the second VPN engine if the first engine fails."
Assert-Contains $mainWindow 'new AggregateException' "LifeLink must remain open if it cannot confirm shutdown of either VPN engine."
Assert-Contains $docs 'WireGuard for Windows 1.1.1' "Installer docs must state the bundled WireGuard version."
Assert-Contains $docs 'Neither VPN engine is a workspace startup prerequisite' "Neither provider engine may block the LifeLink workspace."
Assert-Contains $docs 'a WireGuard configuration must be supplied by the chosen provider' "Docs must explain WireGuard uses a provider-supplied configuration."
Assert-Contains $desktopDocs 'Neither VPN engine blocks workspace startup' "Desktop docs must explain that each VPN engine can fail independently."
Assert-Contains $thirdParty 'WireGuard for Windows 1\.1\.1' "Third-party notices must attribute the official WireGuard runtime."

Write-Host "LifeLink cross-architecture installer and portable packaging regression tests passed."