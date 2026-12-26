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

## Native VPN availability

The independent LifeLink VPN connector is currently implemented for Windows using the operating system's built-in networking stack. The macOS shell does not hand profiles to third-party VPN applications and does not claim to establish or monitor a VPN tunnel. A native macOS connector will require a separate Network Extension implementation and the appropriate Apple entitlements.

## Release downloads and signing

The primary macOS download is `LifeLink-macOS-Universal.dmg`. The portable recovery archive is `LifeLink-macOS-Universal-Portable.zip`; it contains the app bundle and preserves macOS resource metadata.

The current public build is not yet Developer ID signed and notarised. macOS Gatekeeper may therefore display an unidentified-developer warning. Do not bypass Gatekeeper for a download unless its source and checksum have been independently verified.
