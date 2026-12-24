# LifeLink for macOS

LifeLink for macOS is a universal AppKit/WebKit desktop application for Apple silicon and Intel Macs. It hosts the production LifeLink web workspace in a native window and provides native navigation, address/search, progress feedback, file selection and downloads.

## Included desktop experience

- Persistent WebKit website data using the macOS user's standard WebKit data store. This profile is separate from Safari and other browsers.
- Native Back, Forward, Reload and Home controls, plus address/search.
- Command-key shortcuts for navigation, reload, home, address focus and quit.
- In-app handling of ordinary HTTP/HTTPS navigation and target-blank links.
- Explicit handoff of supported external URL schemes to their registered macOS applications.
- Native file chooser and save panels for website file uploads and downloads.
- WebKit JavaScript alert, confirm and prompt dialogs.
- Universal ARM64 + x86_64 executable, packaged as an installable DMG with a separate portable app ZIP fallback.

## Browser data and account security

LifeLink Browser Companion can be installed separately in supported browser profiles on macOS. Each extension instance can only access the browser profile in which it is installed and explicitly authorised. Browser import uses supported extension APIs and the user's permissions.

This macOS application does not read another browser's protected profile, extract browser encryption keys, bypass App-Bound Encryption, or transfer cookies between browser profiles. Saved passwords, autofill profiles and payment-card records are not exposed by the public browser extension APIs. The WebKit profile is not silently merged with Safari or Chrome.

## Free VPN on macOS

The macOS desktop shell can hand a selected free OpenVPN Gate profile to **Tunnelblick**, a separate free and open-source macOS OpenVPN client. Install Tunnelblick from [its official downloads page](https://www.tunnelblick.net/downloads.html) first. In LifeLink VPN, choose a free relay and select **Import to Tunnelblick**; confirm the profile import and connect inside Tunnelblick. Use Tunnelblick's own menu to disconnect.

LifeLink writes the selected `.ovpn` profile and a `vpn` / `vpn` credential file under `~/Library/Application Support/LifeLink/Vpn/Tunnelblick/` with user-only file permissions. The credential file is needed by VPN Gate's public relays. LifeLink does not embed Tunnelblick, silently install it, claim the tunnel is connected, monitor its route, or control its disconnect state. Tunnelblick must be installed separately, and public volunteer relays are not suitable for sensitive activity.

## Platform scope

The macOS app provides the hosted LifeLink web experience in a native shell, plus the Tunnelblick OpenVPN profile hand-off described above. It is not yet a port of the Windows WPF desktop host. Windows-only capabilities—including the Windows background agent, Windows registry/protocol integration, local Windows/Waydroid app launcher and native Windows browser-profile reader—remain Windows-specific. macOS-specific native browser import and native application-launch integrations are future parity work.

The web workspace, account-backed features, chart controls and browser-extension workflow are shared where their underlying browser APIs support them. Web platform security restrictions remain in force.

## Build and distribution

The GitHub Actions workflows compile separate `arm64-apple-macos13.0` and `x86_64-apple-macos13.0` slices, combine them into one universal executable, validate both architectures, sign the app bundle ad hoc, and create both an installable DMG and a portable ZIP containing `LifeLink.app`.

- Recommended: download `LifeLink-macOS-Universal.dmg`, open it, and drag `LifeLink.app` into Applications.
- Recovery option: download `LifeLink-macOS-Universal-Portable.zip`, extract it, and run the enclosed `LifeLink.app`. Keep the app in a writable folder.
- Both packages support Apple silicon and Intel Macs. The portable ZIP is the app bundle itself, not a copy of the DMG.

The CI DMG is ad-hoc signed and **not notarised**. It is suitable for build validation and preview distribution, not frictionless public distribution. A public release requires an Apple Developer ID certificate, hardened runtime, secure timestamp, notarisation and stapling. Those credentials must be supplied as repository secrets by the project owner; no signing credentials are embedded in source.

## Local build

On macOS 13 or later with Xcode command-line tools installed:

```sh
xcrun swiftc -O -parse-as-library -swift-version 5 \
  -framework AppKit -framework WebKit \
  macos/LifeLinkMac/LifeLinkMac.swift \
  -o LifeLink
```
