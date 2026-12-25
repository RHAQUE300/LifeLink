# LifeLink rendering consistency audit

Date: 26 December 2026

## Surfaces reviewed

- Main web workspace: startup and authentication shell, navigation, Home, Recents and Quick Links, task management, calendar, Notes and whiteboard, AI and focus surfaces, notifications, settings, Recovery, Apps, Browser and Vault, Connectors, Google service views, Microsoft connection surfaces, and VPN.
- Companion interfaces: Developer Mode, Collaboration Mode, browser-extension popup, extension feature styles, and the offline PWA page.
- Native shells: Windows WPF/WebView2 overlay sizing and macOS WKWebView navigation/layout constraints.

## Findings corrected

1. The main workspace used semantic custom properties (--tx, --t, --muted, --bg, and --red) without defining them in its shared theme palette. Text, muted labels, status/error colour and focus-workspace surfaces could therefore fall back to inherited browser styling or lose their intended theme colour. The shared tokens are now defined for light and dark themes, and the focus-workspace background follows the selected light palette or dark background.
2. Recents and Quick Links retained seven narrow columns below tablet width. This squeezed tile previews and labels on phones. They now use an auto-fit grid with a readable minimum tile width and responsive spacing.
3. Both the main calendar and Google Calendar month view kept seven equal columns on narrow phones, compressing day cells and event chips. Each now preserves a readable minimum width inside a swipeable horizontal viewport, without changing the seven-day calendar model.

## Cache and regression coverage

The PWA shell version was advanced so installed clients refresh the updated rendering layer. A new regression test checks semantic theme-token coverage, missing custom-property references, CSS block integrity, unique style IDs, small-screen dashboard tile and calendar reflow, companion responsive breakpoints, and native desktop sizing invariants.

## Verification boundaries

This was a source-and-layout audit across the listed surfaces, supported by automated structural checks. No live user session or physical Windows/macOS device was available for screenshot-based visual comparison in this pass, so exact pixel rendering and device-specific font rasterisation are not claimed as visually certified. CI results are tracked on the consolidated pull request.