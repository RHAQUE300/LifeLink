# LifeLink Desktop installation and updates

## Windows ARM64 first

The first managed installer channel is native Windows ARM64. It uses the open-source Velopack SDK/CLI and public GitHub Releases.

A successful main-branch JavaScript regression workflow triggers a Windows ARM64 release job. That job publishes the self-contained desktop host and background agent, builds a per-user Setup.exe, and publishes the win-arm64 update feed. The release job re-runs the regression suite and builds the installer itself before publishing.

The installer uses the Velopack WebView2 bootstrapper so a new Windows machine can install the Microsoft Edge WebView2 Evergreen Runtime when needed. .NET is self-contained within the application package.

## Update behaviour

Installed native ARM64 copies check GitHub Releases when the workspace starts and every six hours. Updates download silently in the background. When the user closes LifeLink normally, the updater waits for the application to exit, silently applies the downloaded update, and does not relaunch the app after an intentional close. The next normal launch starts the updated version.

The updater verifies package checksums against the release feed. The installed app does not contain a GitHub token or any private publishing credential.

## Free distribution

Velopack is MIT-licensed, and the pipeline uses the repository's public GitHub Releases rather than a paid update service. The only publishing credential is the short-lived, repository-scoped GitHub Actions GITHUB_TOKEN. No Velopack Flow subscription, paid hosting or paid installer service is used.

## One-time installation

Existing ZIP/artifact copies are not silently migrated into managed installations. Install once using the ARM64 Setup.exe from the GitHub Releases page. Subsequent releases update that installation automatically. LifeLink continues to keep its WebView2 profile and application data in the existing per-user LocalAppData location rather than inside the versioned application directory.

## Signing and rollout

The first pipeline does not purchase or configure a Windows code-signing certificate. Windows may therefore display a SmartScreen or unknown-publisher warning until a trusted signing identity is configured. Checksums provide package-integrity validation, but they are not a replacement for publisher code signing.

Only the win-arm64 installer/update channel is enabled in this first rollout. Windows x64, x86 and macOS are future channels; their current CI builds remain separate and do not feed the ARM64 updater.
