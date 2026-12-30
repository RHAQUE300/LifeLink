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
7. The floating AI Island's saved pixel coordinates were replayed without checking the current viewport. Dragging it near or beyond an edge and then using a smaller window could leave part or all of the Island unreachable. Drag motion, layout restore, and viewport resize now clamp the panel to an 12px safe margin.
8. The expanded Google account manager used CSS `inset` values that could be overridden by the floating Island's persisted inline `left/top` coordinates. The expanded view now enforces its intended 40px desktop / 12px phone inset, and the full-panel manager is excluded from floating-card drag behaviour.

## Cache and regression coverage

The PWA's network-first navigation continues to refresh the inline rendering layer. The rendering regression now walks actual HTML raw-text elements (skipping script bodies and comments), rejects nested/unclosed style markup, checks real style-element IDs and ensures Resource Index styling is a distinct element. It also guards the narrow-screen AI history rail fit, viewport clamping of persisted Island positions, expanded Google-manager insets, theme-token coverage, missing custom-property references, balanced CSS, responsive Home/calendar layouts, companion breakpoints, and shared WebView2 pane/rail insets.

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

## Microsoft To Do time-zone parsing follow-up — 30 December 2026

Microsoft Graph `dateTimeTimeZone` due values may carry Windows time-zone identifiers. LifeLink now maps common Windows zones to IANA zones and converts their wall-clock values using the zone's date-specific daylight-saving rules. Explicit UTC offsets remain handled by the existing UTC parser; unknown/custom zones and values without a declared zone preserve the provider-written calendar date rather than being guessed.


## Shared top-bar Island WebView2 rendering follow-up — 30 December 2026

- All AI, notification, settings, account/profile and Google panels share the same top-bar Island shell. Its backing is now explicitly opaque and isolated so WebView2 composition does not expose the native desktop surface through translucent glass pixels.
- The shared header and body are shrinkable, clipped and independently scrollable; controls and media are constrained to the available width.
- Light and dark themes receive explicit opaque surfaces, with compact viewport sizing for narrow windows.
- The PWA shell cache advances to `v31-shared-island-webview2-surface` so installed clients receive the shared-surface update.

Automated regression coverage verifies the shared open path, opaque light/dark surfaces and constrained body layout. A live Windows WebView2 visual retest remains necessary to confirm the screenshot symptom is gone on-device.


## Native-only shared Island backing follow-up — 30 December 2026

- The shared top-bar Island receives its opaque, isolated light/dark backing only in native WebView2 and native Mac hosts. The regular browser and installed PWA retain their existing translucent glass appearance.
- Native host detection is enabled immediately for the WebView2/Mac bridge and again when the desktop host-ready handshake arrives, ensuring the shared AI, notification, settings, account and Google panels use the correct surface.
- The shared Island body is constrained and independently scrollable, with responsive sizing for narrow viewports.
- The PWA shell cache advances to `v32-native-island-webview2-surface` to deliver the corrected host-scoped styling.

Automated rendering regressions verify native-host activation, light/dark opaque surfaces, preserved browser/PWA glass styling and the shared panel path. Live Windows WebView2 and native Mac visual confirmation remains outstanding.


## Native glass transparency restoration — 31 December 2026

- Restored translucent glass materials on the shared AI, notifications, settings, account and Google Island in native WebView2 and macOS hosts. The native host-specific rules now use semi-transparent light/dark RGBA surfaces and backdrop blur/saturation rather than opaque RGB fills and `backdrop-filter:none`.
- Kept the responsive sizing, constrained media/control widths and independent Island body scrolling from the shared-surface fix.
- Advanced the PWA shell cache to `v33-native-glass-transparency` so installed clients receive the corrected rendering layer.
- Added regression assertions for native light/dark transparency, blur, and the absence of opaque/blur-disabling overrides.

CI validates the source-level glass rules. A live WebView2/macOS visual retest is still required to certify the final compositing appearance on-device.
