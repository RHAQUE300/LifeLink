# LifeLink rendering consistency audit

Date: 26 December 2026

## Surfaces reviewed

- Main web workspace: startup and authentication shell, navigation, Home, Recents and Quick Links, task management, calendar, Notes and whiteboard, AI and focus surfaces, notifications, settings, Recovery, Apps, Browser and Vault, Connectors, Google service views and Microsoft connection surfaces.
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

## Follow-up visual consistency pass

Date: 30 December 2026

The follow-up source audit covered the AI Island and full-screen AI header as well as the native Windows WebView2 app dock, open-window rail, home bar and bottom bar.

Additional defects corrected:

4. The floating AI Island persisted absolute coordinates without constraining them when the display or browser viewport became smaller. It could be moved partly or fully off-screen and remain there after a resize. Island movement now clamps to a 12px viewport margin, saved positions are re-constrained when restored or resized, and the full-screen Google manager is excluded from drag handling.
5. The full-screen AI header retained a single flex row at phone widths. The model selector, chat actions and close control could compete for the same narrow line. A compact two-row grid places the title and close action above the model selector and new-chat action, and the chat history/input areas reclaim their minimum widths on small phones.
6. Windows WebView2 dark mode only recoloured the browser toolbar and address field. The Apps dock, open-window rail, generated app tiles, generated window cards, home bar and bottom bar retained light surfaces and dark text. All native chrome and dynamically generated cards now use the selected palette, including muted labels, active borders and icon tiles.
7. The Windows open-window rail and its edge activation zone were sized from canvas height minus 80px while beginning 88px down the canvas. This extended both overlays 8px beyond the available area. Their height now leaves the intended 18px bottom inset.

Regression coverage now asserts the AI header's narrow-screen structure, viewport-clamped Island handling, maximised-manager drag exclusion, native theme propagation into both static and generated UI, and the rail's top/bottom geometry. The PWA cache version is advanced to invalidate the older shell.

## Follow-up verification boundary

These changes are source-driven and covered by the repository's regression suite and Windows compilation workflow. No attached live LifeLink session, running WebView2 window, or physical phone/Windows display was available for screenshot comparison in this pass. The audit therefore does not claim pixel-by-pixel visual certification or device-specific font rasterisation testing.
