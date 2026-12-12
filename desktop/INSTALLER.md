# LifeLink Desktop portable installation and updates

## One-time Windows ARM64 download

The supported native Windows ARM64 distribution is a self-updating Velopack portable ZIP published on the public LifeLink GitHub Releases page.

Download `RHAQUE300.LifeLink-win-arm64-Portable.zip` from the latest stable release. Do not download the GitHub source-code ZIP, the raw desktop build artifact, or an installer. The release pipeline uses Velopack's `--noInst` option, so it does not produce a Setup.exe or run an installer.

Extract the portable ZIP into a permanent, user-writable application folder and run `LifeLink.exe`. No setup wizard, desktop shortcut, Start-menu shortcut, or separate updater application is created by this portable distribution. Keep the extracted application folder in place so LifeLink can replace its application files during future updates.

Microsoft Edge WebView2 Evergreen Runtime is required. .NET is self-contained in the package.

## Direct GitHub update behaviour

The desktop app uses Velopack's `GithubSource` to check the public repository's stable Windows ARM64 release feed. No GitHub token, private publishing credential, extra update server, paid hosting, or separate update client is embedded in the application.

A managed portable copy checks for updates every time the LifeLink desktop app opens. It does not run a six-hour periodic check. Updates download silently. When LifeLink closes normally, the updater waits for the process to exit and applies the verified pending package without relaunching the app. The next normal launch runs the updated version.

Velopack applies the release package to the application directory, replacing updated files and removing obsolete packaged files. User data is deliberately stored separately and is not part of the update package.

## Preserving existing data and migrating an older ZIP copy

LifeLink keeps its WebView2 profile, app settings and local data under `%LOCALAPPDATA%\LifeLink`, outside the versioned application package. Updating the application does not replace or delete that directory.

A raw `dotnet publish` ZIP or GitHub Actions desktop artifact is not a Velopack-managed portable installation, even if it contains the same `LifeLink.exe`. To enable automatic updates, migrate once to the Velopack portable ZIP: extract it to a permanent folder, launch that copy, and confirm your existing data appears. After confirming it works, remove the old application folder. Do not remove `%LOCALAPPDATA%\LifeLink`.

After this one-time migration, future stable releases are downloaded and applied by LifeLink itself; no more manual ZIP downloads are needed.

## Release and security

A successful main-branch JavaScript regression workflow triggers the ARM64 release job. That job re-runs the regression suite, publishes the self-contained desktop host and background agent, creates the portable update package, and publishes the update feed and packages to GitHub Releases.

The first pipeline does not purchase or configure a Windows code-signing certificate. Windows may therefore display a SmartScreen or unknown-publisher warning. Velopack verifies package checksums against the release feed, but checksums are not a replacement for publisher code signing.

Only the native Windows ARM64 portable update channel is enabled. Windows x64, x86 and macOS are future update channels; their current CI builds do not feed this ARM64 updater.
