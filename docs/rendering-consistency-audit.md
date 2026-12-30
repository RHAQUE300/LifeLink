# LifeLink rendering consistency audit

Date: 30 December 2026

## Surfaces reviewed

- Main web workspace: startup and authentication shell, navigation, Home, Recents and Quick Links, task management, calendar, Notes and whiteboard, AI and focus surfaces, notifications, settings, Recovery, Apps, Browser and Vault, Connectors, Google service views and Microsoft connection surfaces.
- Companion interfaces: Developer Mode, Collaboration Mode, browser-extension popup, extension feature styles, and the offline PWA page.
- Native shells: Windows WPF/WebView2 overlay sizing and macOS WKWebView navigation/layout constraints.

## Findings corrected

1. The main workspace used semantic custom properties (--tx, --t, --muted, --bg, and --red) without defining them in its shared theme palette. Text, muted labels, status/error colour and focus-workspace surfaces could therefore fall back to inherited browser styling or lose their intended theme colour. The shared tokens are now defined for light and dark themes, and the focus-workspace background follows the selected light palette or dark background.
2. Recents and Quick Links retained seven narrow columns below tablet width. This squeezed tile previews and labels on phones. They now use an auto-fit grid with a readable minimum tile width and responsive spacing.
3. Both the main calendar and Google Calendar month view kept seven equal columns on narrow phones, compressing day cells and event chips. Each now preserves a readable minimum width inside a swipeable horizontal viewport, without changing the seven-day calendar model.
4. The Task Bubble linked-items style block was missing its closing `</style>` before the Resource Index style element. The browser therefore treated the Resource Index opening tag as CSS text inside the previous block, so the Resource Index card's grid layout was not reliably applied. The style elements are now separated correctly.
5. The AI assistant history rail used an 82%-width mobile drawer while its heading and chat list retained a 288px desktop minimum. On phones narrower than about 351px, their right edges could be clipped. The mobile rule now lets both children shrink to the actual rail width.
6. The Windows WebView2 Open Windows rail was positioned at the pane's 88px top inset but used `canvas height - 80px` for its height. It therefore extended 8px beyond the overlay canvas. The rail and edge zone now use the same named 88px top and 18px bottom insets as the app pane.
7. The floating AI Island's saved pixel coordinates were replayed without checking the current viewport. Dragging it near or beyond an edge and then using a smaller window could leave part or all of the Island unreachable. Drag motion, layout restore, and viewport resize now clamp the panel to an 8px safe margin.
8. The expanded Google account manager used CSS `inset` values that could be overridden by the floating Island's persisted inline `left/top` coordinates. The expanded view now enforces its intended 40px desktop / 12px phone inset, and the full-panel manager is excluded from floating-card drag behaviour.
9. The Windows WebView2 Apps dock and Open Windows rail reused hard-coded light surfaces and text colours after a dark-mode change, leaving titles, controls and dynamic app cards with poor contrast. The native overlay now refreshes the full dock, toolbar, rail, home bar, button and card palette from the active LifeLink theme.
10. Collaboration Mode's fixed-position global header styles could leak into its in-modal header. The Collaboration stylesheet now resets positioning, transform, size and stacking context on that header, wraps long room names, and retains its action group on narrow layouts.

## Cache and regression coverage

The PWA cache is advanced to `v28-routed-resources-and-visual-consistency`, and Collaboration Mode CSS is precached so installed clients receive the corrected header layout. Network-first navigation continues to refresh the inline rendering layer. The rendering regression now walks actual HTML raw-text elements (skipping script bodies and comments), rejects nested/unclosed style markup, checks real style-element IDs and ensures Resource Index styling is a distinct element. It also guards the narrow-screen AI history rail fit, viewport clamping of persisted Island positions, expanded Google-manager insets, theme-token coverage, missing custom-property references, balanced CSS, responsive Home/calendar layouts, companion breakpoints, and shared WebView2 pane/rail insets.

## Verification boundaries

This was a source-and-layout audit across the listed surfaces, supported by automated structural checks. No live user session or physical Windows/macOS device was available for screenshot-based visual comparison in this pass, so exact pixel rendering and device-specific font rasterisation are not claimed as visually certified. CI results are tracked on the consolidated pull request.