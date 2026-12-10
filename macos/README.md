# LifeLink for macOS — WebView preview

The macOS DMG contains a universal (Apple silicon + Intel) AppKit/WebKit shell that opens the hosted LifeLink web application in a persistent native window.

## Current scope

This is a macOS web-app shell, **not a port of the Windows WPF desktop host**. It does not include the Windows background agent, native Windows browser-profile reader, Windows protocol registration, or Windows-only integrations. The hosted LifeLink web experience and account-backed features are available; native desktop-only capabilities remain Windows-only until they are separately implemented for macOS.

The app stores normal WebKit website data in the macOS user's standard WebKit data store. It does not include a browser-cookie bypass, read another browser's protected profile, or inject cookies into websites. Browser imports on macOS must use the authorised extension APIs in the browser profile where the extension is installed.

## Build

The Build LifeLink macOS DMG GitHub Actions workflow compiles separate arm64 and x86_64 slices, combines them into one universal executable, creates an app bundle, and packages it into a DMG.

The current CI package is ad-hoc signed and **not notarised**. A production macOS release should be Developer ID signed and notarised with the organisation's Apple Developer credentials before public distribution.
