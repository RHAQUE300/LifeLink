# LifeLink animation and motion consistency audit

Date: 29 December 2026

## Scope

This pass establishes one motion policy across the LifeLink main workspace, route and modal surfaces, task/calendar disclosures, Browser/Vault, AI assistant, connectors, VPN, Developer Mode, Collaboration Mode, Windows WPF/WebView2 chrome, browser companion popup and offline recovery page.

Component-specific keyframes remain in place where they describe distinct interactions, but their durations and easing now reference shared motion tokens. Transition properties and delays remain component-owned so interaction semantics, including delayed visibility and direct manipulation, are preserved.

## Shared motion policy

The shared `lifelink-motion.css` stylesheet defines the timing and easing tokens used throughout the app:

| Category | Duration |
|---|---:|
| Fast control feedback | 140 ms |
| Standard interaction | 220 ms |
| Disclosure / larger panel movement | 340 ms |
| Entrance | 300 ms |
| Exit | 180 ms |
| Loading spinner cycle | 760 ms |
| Ongoing status pulse | 1,400 ms |
| Notification attention cue | 880 ms |
| Two-second dismissal countdown | 2,000 ms |

A single ease-out curve is used for standard UI motion, with a shared spring curve reserved for selected icon feedback. Loading, ongoing-state, attention and countdown indicators retain dedicated shared cadence tokens.
Transitions are scoped to explicit feedback properties (such as transform, opacity, colour, border and shadow) on known interactive controls and panels. The system does not assign transition durations to every DOM element, so routine data/render updates and layout changes remain immediate unless a component explicitly opts into a disclosure or panel transition.

## App-wide standardisation

The main workspace, Developer Mode, Collaboration Mode, extension companion popup and offline recovery page use the shared timing and easing tokens. Windows native overlays already use the matching `LifeLinkMotion` helper (140 / 220 / 340 / 300 / 180 ms), and macOS uses the same web workspace surface.

## Accessibility

Both reduced-motion sources are respected:

- LifeLink's own **Reduced motion** appearance preference applies a global `body.rm` rule. It stops animations and transitions on elements and pseudo-elements, removes transition delays, disables smooth scrolling and stops scroll-snap movement.
- The operating system's `prefers-reduced-motion: reduce` preference applies the same global suppression even when LifeLink's appearance preference is unchanged.

The selected LifeLink preference is sent to Windows Desktop over the existing, origin-validated WebView2 message bridge. The WPF motion helper also observes the Windows client-area animation accessibility setting. macOS uses the WKWebView-based workspace; its web animations follow the same shared CSS and the operating system's `prefers-reduced-motion` media query. The macOS wrapper does not implement a competing native AppKit/Core Animation animation layer.

## Platform surfaces

- Main web workspace: shared tokens are applied to buttons, navigation, task/calendar rows, cards, disclosures, loading indicators, AI messages, dialogs, browser profile panels and the app drawer.
- Developer Mode and Collaboration Mode: their feature-specific entrance and status animations remain, but the shared motion system normalises timing and globally suppresses motion when requested.
- Browser extension popup and offline page: small local interaction effects use the same cadence and honour OS reduced-motion.
- Windows Desktop: native pane, dock, rail, toolbar and bottom-bar animations use `LifeLinkMotion` for durations/easing and honour both user and Windows accessibility preferences.
- Progressive Web App: the shared stylesheet is included in the service-worker shell precache and the cache version is advanced so existing clients can receive it.

## Deliberate stability exceptions

Task, calendar and Task Bubble collection rows retain the existing interaction-stability rule that suppresses automatic row/section entrance keyframes during ordinary data updates. These lists can refresh as tasks, events or sync state changes; replaying an entrance animation for every refreshed row would create visual churn. Their active interaction motion remains: hover/press feedback where enabled, section and bubble disclosures, chevron movement, and the dedicated Focus/AI/notification interactions.

Direct-manipulation surfaces also keep transitions suppressed while being dragged or resized, so the visual surface follows pointer input immediately instead of lagging behind it. These are intentional interaction constraints, not missing animation keyframes.
Generic HTML disclosure widgets are not forced into Chromium block-size interpolation. Their content uses reversible opacity/translate transitions and discrete content visibility on both open and close while intrinsic height remains immediate; this avoids the unstable block-size interpolation that previously collapsed or reflowed menus. The app drawer and task/calendar disclosures retain their component-owned expansion behaviour.

## Regression coverage

`tests/lifelink-animation-consistency.test.js` validates:

- Shared timing/easing tokens and stylesheet wiring.
- PWA precache and cache version.
- Unique animation keyframes and the presence of every referenced keyframe definition.
- Both app-selected and OS-selected reduced-motion behaviour, including pseudo-elements and scrolling.
- Motion coverage in Developer Mode, Collaboration Mode, popup and offline surfaces.
- WebView2 preference handoff, Windows animation timing and easing policy, and the macOS shared WKWebView surface.

The existing rendering-consistency regression suite is also run by CI. The Windows desktop build workflow compiles the new native helper as part of the existing desktop project.

## Verification boundary

Automated source-level regression checks and CI validate declarations, wiring and native compilation. They do not replace screenshot or interactive testing on every physical display, refresh rate, Windows accessibility configuration or macOS device. No claim of pixel-by-pixel certification is made for those environments.


## Full-workspace component motion coverage

The shared stylesheet now explicitly covers the interactions that were previously static or inconsistent: press feedback for controls, choice/range input feedback, app-drawer tab selection, Quick Links and Recent-item hover depth, route-entry motion for task and feature panels, the embedded PWA notice, Browser modal open/close, notification-island arrivals, and task-completion/status acknowledgements. Each effect uses the shared duration/easing tokens and its own keyframe only where a state change needs an entrance or acknowledgement.

Task sections and rows animate only as part of a route transition. Routine task/calendar refreshes do not replay entrance animations, so live sync does not create visual churn. Native disclosures keep the same 300 ms open and close timing with intrinsic height; Browser modal movement is a composited fade/lift; notification cards enter from the island edge; and completion feedback is confined to the status indicator.

Direct manipulation remains immediate while dragging or resizing, including the floating island, notification swipes and resize handles. Both LifeLink's Reduced motion preference and the operating-system reduced-motion setting continue to suppress all animation and transition effects.

