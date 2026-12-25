# LifeLink animation and motion consistency audit

Date: 26 December 2026

## Scope

This pass establishes one motion policy across the LifeLink main workspace, route and modal surfaces, task/calendar disclosures, Browser/Vault, AI assistant, connectors, VPN, Developer Mode, Collaboration Mode, Windows WPF/WebView2 chrome, browser companion popup and offline recovery page.

The existing component-specific keyframes remain in place where they describe a distinct interaction. The motion system now owns the effective duration and easing of every active CSS transition and keyframe animation, including late embedded feature styles and runtime inline transition shorthands. It normalises the final cascade rather than replacing every interaction with one generic animation.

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
| Stagger step / second step | 40 ms / 80 ms |

A single ease-out curve is used for standard UI motion, with a shared spring curve reserved for selected icon feedback. Loading spinners use a linear 760 ms cycle; ongoing status indicators use a shared 1,400 ms ease-in-out pulse; the notification cue uses 880 ms; and the dismissal countdown remains 2,000 ms linear. Sequential entrances use consistent 40 ms stagger steps.
Transitions remain scoped to properties explicitly declared by a component (such as transform, opacity, colour, border and shadow). A high-specificity cascade guard applies shared durations and easing to every existing transition and keyframe animation, including late embedded feature styles and runtime inline transition shorthands. It does not assign transition properties or create new transitions: ordinary data/render updates, layout changes, direct manipulation, and components that explicitly use `transition: none` remain immediate. Form feedback uses the fast token; panels and disclosures use the slow token; icon feedback uses the shared spring curve.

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
Generic HTML disclosure widgets are not forced into Chromium block-size interpolation; the app drawer and the task/calendar disclosures that already have stable expansion layouts use the shared disclosure timing instead.

## Regression coverage

`tests/lifelink-animation-consistency.test.js` validates:

- Shared timing/easing tokens and stylesheet wiring.
- Final-cascade normalisation across late embedded styles, active transitions, keyframe entrances and runtime-created inline transitions.
- Fast-control, slow-disclosure, spring-icon, spinner, pulse, attention, countdown and stagger timing categories.
- Confirmation that the app does not use Web Animations API calls that bypass the shared CSS policy.
- PWA precache and cache version.
- Unique animation keyframes and the presence of every referenced keyframe definition.
- Both app-selected and OS-selected reduced-motion behaviour, including pseudo-elements and scrolling.
- Motion coverage in Developer Mode, Collaboration Mode, popup and offline surfaces.
- WebView2 preference handoff, Windows animation timing and easing policy, and the macOS shared WKWebView surface.

The existing rendering-consistency regression suite is also run by CI. The Windows desktop build workflow compiles the new native helper as part of the existing desktop project.

## Verification boundary

Automated source-level regression checks and CI validate declarations, wiring and native compilation. They do not replace screenshot or interactive testing on every physical display, refresh rate, Windows accessibility configuration or macOS device. No claim of pixel-by-pixel certification is made for those environments.
