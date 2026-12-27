# LifeLink Implementation Plan

**Status:** Approved build sequence with implementation addendum  
**Updated:** 25 December 2026  
**Companion:** [Architecture](ARCHITECTURE.md)

## Current build status — 25 December 2026 (repository and CI snapshot)

The following changes have been committed to `index.html`:

| Area | Status | What is in the current build |
|---|---|---|
| Task outcomes | Implemented | Explicit Complete/Dismiss timestamps; dismiss controls in task detail and task rows; deleting is no longer silently recorded as dismissal; reopening clears the active terminal outcome |
| Legacy data migration | Implemented | Existing task/history records are normalised to `due_at`, `completed_at`, and `dismissed_at` while retaining compatibility fields |
| Reality vs. Intention | Implemented | Overview counts and percentages for Completed, Dismissed, Overdue, and Open/on track |
| Calendar history | Implemented | Green completion, purple dismissal, and red missed-deadline markers are rendered from historical outcome records, using the preserved deadline anchor |
| Continuous analytics | Implemented | Weekly and monthly charts emit all 7/12 buckets, including quiet periods at zero and future buckets at a labelled provisional zero |
| Page progress | Partially implemented | Persistent PageProgress records, editable step lists, task-bound checkboxes, daily/global progress integration, parent-task double-count prevention, and checklist activation/closure tied to Complete, Dismiss and Reopen |
| Native page analysis/rendering | Implemented baseline + semantic layer | CORS-permitted HTML fetch and desktop DOM snapshot, safe Div reconstruction, schema.org classification/facts, headings/outline, conservative action extraction, and user-created PageProgress checklist; blocked sources use an honest fallback |
| Hybrid viewer | Implemented baseline | Native LifeLink action strip and safe Div content renderer; complex controls remain in the isolated desktop WebView2 runtime. The native renderer does not use an iframe fallback |
| External link routing | Implemented | Desktop-hosted LifeLink opens web apps as top-level WebView2 pages; a normal PWA opens the original site in a separate browser tab instead of pretending every site works in an iframe |
| Smart Nudge | Partially implemented | Blank/login/actionable-content heuristics, a one-click quick setup, a Not now control, and per-origin 12-hour cooldown |
| Browser sign-in continuity | Platform-dependent | Desktop WebView2 has a persistent local profile separate from normal Edge; provider OAuth policies and site cookie/session rules still apply; no passwords are stored by LifeLink |
| Desktop Original runtime | Split-workspace WebView2 integration implemented; physical-device validation pending | WPF/WebView2 host keeps the LifeLink PWA live in one control and opens original websites in independent, resizable workspace panes with a persistent isolated profile, LifeLink-only native bridge, browser controls, URL navigation hand-back, and Windows/Waydroid launch adapter; CI builds Windows ARM64, x64 and x86 packages |
| Universal Native/Hybrid compositor | Not yet complete | The web build cannot bypass browser security; page reading/checklists remain separate from original application execution, and arbitrary Android/Windows windows are not composited into the LifeLink surface |

### Validation performed

- The `main` branch at audit time includes PR #108. The JavaScript regression workflow and Windows desktop build passed for the merged commit; the Windows release assets for v1.1.20 include ARM64, x64 and x86 installers/portable packages.
- The standalone macOS packaging workflow for that commit ended with a cancelled build job (workflow conclusion: failure); this is not evidence of a Swift compile failure. The v1.1.20 GitHub release consequently contains no macOS DMG or portable ZIP. The combined release workflow had not yet completed its macOS publishing job at the time of this audit. Treat macOS distribution as unverified until both assets are attached to a release and checked.
- The Windows build and JavaScript checks are CI evidence only. They do not establish that the WebView2 UI has been exercised on a physical Surface device.

- All four inline JavaScript blocks in the current `index.html` passed JavaScript syntax compilation after the changes.
- Isolated tests passed for legacy timestamp migration, Complete/Dismiss/Delete/Reopen transitions, late completion and late dismissal classification, immutable missed-deadline anchoring, weekly 7-point and monthly 12-point chart continuity, PageProgress persistence/update, Native renderer sanitisation/step extraction/checkbox restoration, Native loader success, Original fallback on a CORS failure, and Smart Nudge cooldown.
- Native page acquisition uses CORS and does not forward cross-origin cookies. Source scripts and source CSS are not executed or injected in Native Mode.
- The LifeLink Desktop build workflow successfully published both `win-arm64` and `win-x64` artifacts. This confirms restore, compile and publish; it is not a physical-device test.
- The desktop bridge accepts commands only from the LifeLink Pages origin, and the original website WebView has no LifeLink message bridge.
- Desktop web apps now open in a resizable split view: the LifeLink PWA stays live on the left and the original app runs in a separate WebView2 surface on the right. This is the reliable desktop inline-style experience; it does not depend on iframe permission or unsafe DOM injection.
- These checks do **not** replace testing the deployed application in a real browser or on the Surface. No claim is made that every site can be embedded, signed in, or kept authenticated: same-origin policy, CORS, framing policy, OAuth provider rules, third-party-cookie restrictions and site behaviour still apply.

### Remaining work before calling the Page Engine first-class

1. Run the ARM64 desktop artifact on the Surface Pro 11 and smoke-test the integrated split view: LifeLink remains usable on the left, the app works on the right, divider resizing, close/return, navigation, popup handling, persistent site data, permissions, and the preconfigured Edge/Play Store Waydroid launchers.
2. Add a controlled system-browser handoff for provider sign-in flows that prohibit embedded user agents; do not scrape or transfer OAuth cookies/tokens back into LifeLink.
3. Connect desktop navigation events to the shared PageProgress/action-binding model so task link, Complete/Dismiss, and Track Progress can be used from the desktop browser chrome without giving website scripts privileged access.
4. Extend Native reconstruction into a richer per-component Page Model/compositor; the current web renderer is a safe article-focused reconstruction, not a universal pixel-perfect clone.
5. Add automated browser tests for real DOM interactions, task actions, historical calendar states, chart rendering, PageProgress, Smart Nudge, session persistence, Android app launch failures and Drive-preview regression.
6. Perform a manual desktop and cross-browser pass, including mobile layout, accessibility, reduced motion, permission handling, cookie/session clearing, and site-specific sign-in/embedding behaviour.

The iframe and Google Drive preview paths remain compatibility/preview mechanisms; they are not the default app runner. The regular PWA opens original sites in separate browser tabs, while the desktop companion provides the local browser runtime.


This plan adds the Reality vs. Intention task model and the action-bound LifeLink Page Engine to the existing LifeLink implementation. Work is incremental: preserve current behaviour, migrate existing records safely, and ship testable slices. Do not replace the application shell or remove the iframe fallback before its successor is usable.

## Build order at a glance

1. Protect and test the current baseline.
2. Introduce explicit, timestamped task outcomes and migrate legacy history.
3. Update task actions and the Reality vs. Intention Dashboard.
4. Make calendar outcome markers immutable and timestamp-anchored.
5. Make weekly/monthly analytics continuous and gap-free.
6. Add persistent Page Progress and task-step binding.
7. Build the shared LPE navigation and adaptive rendering foundation.
8. Add Hybrid Mode's LifeLink top bar and quick actions.
9. Add quiet Smart Nudges and browser-native session continuity.
10. Harden security, accessibility, performance, and regression coverage.

The first five steps improve and stabilise the existing task product. Steps 6–9 extend that foundation into the Page Engine. Steps 1–5 should not wait for the full Page Engine.

---

## Phase 0 — Baseline protection and test fixtures

**Goal:** Keep the current working application and user data safe before touching the outcome model.

Tasks:
- Fetch the current default-branch implementation before each edit and use the latest file SHA for updates.
- Record current task, calendar, overview, chart, task-detail, and browser-modal behaviour.
- Add fixtures for: open/future task, open/overdue task, completed on time, completed late, dismissed before due, dismissed after due, task with no due date, and legacy history record.
- Preserve existing task history, calendar events, app links, settings, chart animation, and browser diagnostics.
- Identify all task-completion and task-removal entry points, including recovery, card/list actions, keyboard actions, and future Page Engine calls.

Acceptance:
- Existing account data loads unchanged.
- Existing completed and dismissed history remains readable.
- No broad storage reset or destructive migration is introduced.

## Phase 1 — First-class task outcome data and migration

**Goal:** Make Complete and Dismiss separate persisted outcomes.

Canonical persisted event timestamps:
- `due_at`: immutable original deadline used for historical overdue anchoring.
- `completed_at`: set when the task is explicitly completed.
- `dismissed_at`: set when the task is explicitly dismissed.

The live application currently uses camelCase and legacy fields such as `due`, `completedAt`, and `closedAt`. During migration, either introduce the canonical snake_case fields with compatibility readers/writers, or keep a single canonical internal representation and map it explicitly at persistence boundaries. Do not leave two competing timestamp sources. Keep legacy fields readable until every stored account has been migrated.

Tasks:
1. Define one outcome transition function; reject contradictory terminal outcomes.
2. On Complete, set `completed_at` once, retain the historical `due_at`, and archive a completed outcome.
3. On Dismiss, set `dismissed_at` once, preserve the reason, archive the dismissed outcome, and remove it from active work.
4. Treat overdue as a derived state: task is still open and its applicable deadline is in the past.
5. Make deletion semantics explicit; generic delete must not silently fake completion.
6. Add a versioned, idempotent migration:
   - legacy completed records: use `completedAt`; if absent, use documented `closedAt` fallback;
   - legacy dismissed records: map `closedAt` to `dismissed_at`;
   - legacy `due` becomes the preserved original `due_at`;
   - preserve IDs, titles, reasons, source, created time, and all unrelated fields.
7. Preserve legacy history and avoid duplicate archive entries when the migration or transition function runs more than once.

Tests:
- Complete and dismiss set only their own terminal timestamp.
- Repeated actions do not overwrite the original outcome timestamp.
- A dismissed task is not counted as completed.
- A late completed task retains its original due date.
- Legacy migrations are idempotent and preserve all user records.

## Phase 2 — Task actions and Reality vs. Intention Dashboard

**Goal:** Give users a truthful view of the work they planned and what actually happened.

Tasks:
- Ensure every task surface exposes the correct explicit action: **Complete** and **Dismiss**.
- Dismissal removes an item from active work without recording a completion.
- Replace a completion-only summary with a **Reality vs. Intention** overview.
- Show Completed, Dismissed, and Overdue counts and percentages, with Open / on-track context and an explicit denominator.
- Use a clearly defined cohort and selected time period. Do not divide event counts from one period by a different all-time task total.
- For weekly/monthly historical snapshots, classify each task exactly once at each cutoff: completed, dismissed, overdue, or open/on track.
- Keep dismissal distinct from overdue after the dismissal timestamp; before dismissal, a task that had missed its deadline remains overdue in historical snapshots.
- Keep the existing daily progress indicator, but ensure dismissed tasks do not inflate completion progress.

Acceptance:
- Dashboard labels and percentages explain what is counted.
- Completed + dismissed + overdue + open/on-track reconcile to the selected cohort when using the same snapshot definition.
- Dismissed never increases the completed count or completion percentage.

## Phase 3 — Immutable historical calendar anchoring

**Goal:** Calendar history records when each outcome occurred and never rewrites past dates.

Tasks:
- Render green completed markers from `completed_at`.
- Render purple dismissed markers from `dismissed_at`.
- Render red missed-deadline markers on the original `due_at`, provided the task remained unresolved after the deadline.
- Render a red due-date marker even after the task is later completed or dismissed.
- A late completion may show both red on the deadline and green on the completion date.
- A dismissal after a missed deadline may show both red on the deadline and purple on dismissal date.
- Dismissal or completion before the due date must not create a red missed-deadline marker.
- Keep future planned due dates in the existing upcoming-task style; do not confuse planned work with historical overdue.
- Make the calendar source its history from the persisted outcome ledger, not only active tasks.
- Use a single timezone conversion rule for timestamp-to-calendar-day rendering. Store the event timestamp/date, never a moving "Today" anchor.

Acceptance scenarios:
- A task due on Monday and still open Tuesday has a red marker on Monday.
- Completing it on Wednesday adds green on Wednesday; red remains Monday.
- Dismissing it on Wednesday adds purple on Wednesday; red remains Monday.
- Reloading next week does not move any marker.
- Existing Google/local calendar events and upcoming task markers remain unchanged.

## Phase 4 — Zero-gap weekly and monthly analytics

**Goal:** Every observed date/month appears in chronological order, even when no event occurred.

Tasks:
- Generate a complete weekly range respecting the user's week-start preference.
- Generate all 12 months for the selected year (or the app's explicitly selected monthly range).
- Use numeric zero values for observed buckets with no activity.
- Include zero-baseline points and line segments for zero-activity days; do not filter zero points out of the geometry.
- Keep future dates/months in the axis, but represent them as future/unobserved rather than as actual zero activity.
- Distinguish pre-tracking dates from tracked no-activity dates when the account has no history yet.
- Preserve series labels, colours, animation transitions, and reduced-motion preference.
- Ensure empty series still render a valid baseline rather than disappearing because all values are missing.

Acceptance:
- A week with activity only Monday and Friday still has all seven dates plotted.
- An inactive month still appears as a flat 0.
- No line bridges a missing bucket.
- No future or pre-account period is falsely represented as observed inactivity.

## Phase 5 — Persistent Page Progress and native action extraction

**Goal:** Page content can become real LifeLink progress, not decorative checkboxes.

Tasks:
1. Introduce a local `PageProgress` model keyed by source/page identity, with title, URL/origin, linked task ID, creation/update timestamps, and ordered steps.
2. Each step has stable ID, text, section, order, checked state, and optional checked timestamp.
3. In Native Mode, recognise genuine actionable structures: recipe instructions, ordered guide steps, checklists, procedural documentation, and explicitly task-like sections.
4. Convert only high-confidence steps into checkboxes automatically.
5. For low-confidence extraction, show a one-click **Track Progress** prompt and an editable checklist preview.
6. Persist every check/uncheck immediately and restore it on reload.
7. Reflect checked steps in the daily progress bar and daily progress total.
8. Prevent double-counting when a PageProgress checklist is linked to a parent task.
9. Keep **Complete Task** as an explicit terminal action. Merely viewing a page or checking a step must not silently complete the parent task.
10. Allow explicit dismissal through the normal `dismissed_at` workflow.

Acceptance:
- Open a recipe, check one step, navigate away, return, and see that step still checked.
- The daily progress bar increments once per step and decrements when unchecked.
- Re-opening a page does not create duplicate progress records.
- Plain article paragraphs are not indiscriminately converted to checkboxes.
- Completing/dismissing the linked task preserves step history.

## Phase 6 — LPE navigation and adaptive rendering foundation

**Goal:** Every link opened by LifeLink uses one navigation pipeline, with no user-facing renderer choice.

Tasks:
- Introduce LPE Navigator and unified viewer state: URL, title, back, forward, refresh, loading, errors, permissions, and compatibility status.
- Route My Apps, user links, task resources, notes, and in-app external links through the LPE entry point.
- Add safe URL validation and navigation policy checks.
- Define the normalised Page Model and analyser interface.
- Add per-page/per-component strategy planning for Native, Original browser runtime, and Hybrid.
- Keep the existing iframe viewer as a temporary fallback during migration; preserve current diagnostics, Google Drive previews/streams, and recovery buttons until their replacements are verified.
- Add Native Mode first for accessible and permitted content.
- Add Original Mode through a local embedded browser runtime in a desktop/native package where supported.
- In web/PWA, use normal browser capabilities and allowed embedding only. If a site blocks framing or cross-origin access, explain it and provide a normal browser fallback. Do not build a paid remote browser/proxy or claim to bypass browser security.
- Keep page JavaScript isolated from LifeLink's user data and task APIs.

Deployment direction:
- Keep one shared Page Model, Navigator contract, analyser, strategy planner, and action-binding model.
- Support both the web app and a dedicated desktop runtime where feasible. The web build remains constrained by browser isolation; the desktop runtime supplies stronger original-site compatibility and a persistent local browser profile.
- The current target is a shared architecture with platform-specific adapters, not two independent implementations.

Acceptance:
- Every LifeLink-originated URL passes through the Navigator.
- A blocked iframe is reported honestly and can be opened through a supported browser fallback.
- The user sees one viewer and does not have to choose Native/Original/Hybrid.
- No website script can read LifeLink account storage.

## Phase 7 — Hybrid Mode and LifeLink action bar

**Goal:** Preserve complex live interactions while keeping LifeLink actions available.

Tasks:
- Wrap original/live content in a native LifeLink top bar.
- Show **Complete Task**, **Dismiss**, and **Track Progress** triggers.
- Bind Complete/Dismiss to an explicitly linked task; prompt to link or create a task if none exists.
- Track Progress invokes the analyser and creates/opens a persistent checklist.
- Compose native page sections and live components in a single view.
- Preserve navigation state when changing a page component's rendering strategy.
- Ensure browser content cannot invoke the native actions without a user gesture and narrow validated bridge call.

Acceptance:
- Hybrid pages display the native bar around the live view.
- Each quick action performs the correct explicit LifeLink action.
- Track Progress produces a stable checklist and updates daily progress.
- Website JavaScript cannot call privileged task functions directly.

## Phase 8 — Zero-cost Smart Nudge and session continuity

**Goal:** Reduce setup friction without building credential infrastructure or charging for hosted services.

Tasks:
- Detect blank/unavailable pages and likely login walls heuristically.
- Show a small non-blocking Smart Nudge with one-click quick setup actions (create/link task, Track Progress, or open sign-in).
- Add per-origin cooldown and dismissal preferences stored locally.
- Respect user intent; never repeatedly interrupt a site.
- Do not collect, store, autofill, or submit website passwords in LifeLink.
- Use system/browser autofill and the user's configured password manager (Keychain, Google Password Manager, Bitwarden, etc.) where supported by the host browser.
- Use the underlying browser runtime's persistent local profile and normal session cookies.
- Do not copy session cookies into LifeLink localStorage or its user-account database.
- Provide clear site-data/session-clearing controls for the desktop runtime.
- Explain web/PWA cookie restrictions and that session continuity depends on browser settings, same profile, and the site's own session expiry.

Acceptance:
- A nudge appears only when useful and can be dismissed.
- A returning user can remain signed in when the underlying browser profile and site session permit it.
- No password database or paid third-party dependency is introduced.
- Clearing a site's browser data ends that local session without affecting unrelated LifeLink data.

## Phase 9 — Security, accessibility, performance, and regression pass

Tasks:
- Sanitize acquired content before Native Mode rendering.
- Enforce origin isolation and narrow, explicit action bridges.
- Restrict navigation to HTTP(S) unless a platform-specific trusted handler explicitly allows another scheme.
- Require explicit permission flows for camera, microphone, clipboard, downloads, and notifications.
- Respect authentication, provider framing policy, CORS, same-origin rules, and source terms.
- Test keyboard operation, accessible checkbox labels, focus order, contrast, screen readers, and reduced motion.
- Test large pages, slow networks, offline cache recovery, repeated navigation, and browser-runtime restart.
- Verify free/local operation: no paid API, hosted proxy, custom password vault, or cloud browser is silently required.
- Validate all migrations against representative existing local-account snapshots.

## Release gates

A phase is not complete until its acceptance scenarios pass on existing data, and all earlier gates still pass. Each change should be narrowly scoped, tested, and committed independently where practical. Keep a short migration/rollback note for any persisted schema change.

**Immediate next build steps:** start with Phase 1's idempotent task-history migration, then Phase 2's explicit actions and dashboard. Phase 3 and Phase 4 follow before starting new Page Engine UI. This order gives the current LifeLink task/calendar experience a trustworthy data foundation that the Page Engine can reuse.


## Implementation addendum — 4 December 2026

The deferred work has now been implemented to the browser/API boundary:

| Area | Current implementation | Remaining dependency |
|---|---|---|
| Semantic Page Engine | Separate analyser for supported structured page types, headings, selected facts, and conservative actionable steps; checklist creation uses the existing PageProgress/task model | Content that is not present in the captured DOM or structured data still cannot be inferred reliably |
| Website/live navigation continuity | Desktop WebView2 sends successful/failed navigation state back to the LifeLink reader; stale page context is cleared when the original site changes URL | Manual Surface validation, provider sign-in behaviour, pop-ups and media permissions |
| REST service backends | User-configured API base URL, request actions, query/body JSON, public/API-key/OAuth-PKCE auth, HTTPS/same-origin validation, write confirmation and selectable AI context; desktop requests use native HttpClient without browser CORS | Each provider's endpoint documentation, OAuth registration, scopes and provider/network policy; browser-only PWA additionally requires CORS |
| Credential handling | API keys and OAuth tokens are session-only; no client secret field; results redact common secret fields before AI context selection | A provider may require a confidential-client secret or a native app registration; this browser PKCE flow cannot support that |
| Windows app inventory | Start Menu apps plus registered desktop programs from machine and current-user uninstall registry views; launches resolve to exact executable paths | Packaged apps not exposed by Start Menu/registry, portable apps, and other Windows user accounts |
| Browser profiles | Chromium, Yandex Browser, Edge, Chrome, Brave, Vivaldi, Opera, Firefox and selected Firefox-family profile roots | Vendor changes, unsupported browser forks, private/portable profiles and other Windows users |
| Browser data | Explicit bookmarks and recent history import; automatic refresh remains opt-in | Passwords, cookies, tokens, autofill/payment data and authenticated sessions are intentionally excluded |

### Connector setup and operating boundaries

A user creates a service connector in **Apps → Connected services**, enters its API base URL and authentication mode, then adds one or more documented relative API actions. A GET action can read a resource. POST/PUT/PATCH/DELETE actions require confirmation before the request is sent. The user can then deliberately select a result for AI context. Connector definitions are local to the current browser profile/account; credentials are session scoped.

OAuth providers must register the exact redirect URI shown in the connector form. LifeLink uses Authorization Code + PKCE and does not ask for a client secret. A desktop sign-in can open the Windows default browser; when the system browser and WebView2 use separate sessions, the user pastes the returned redirect URL back into the connector. Both the provider's authorization/token endpoint and API endpoint must permit the LifeLink origin when using the browser-only PWA. The Windows desktop companion performs those requests through its constrained local HTTPS transport, so CORS is not required for desktop-hosted connectors.

The connector framework is not an automatic integration with every online service: it makes a service usable once its API and permissions are configured. The hosted PWA uses browser fetch and therefore requires provider CORS. LifeLink Desktop uses a constrained local HTTPS transport for configured API requests and OAuth token exchange, so desktop-hosted connectors do not require browser CORS; provider authentication, scope, IP and network rules still apply. No paid proxy or third-party relay is introduced.

### Still requires real-device/provider validation

- Publish and install the new ARM64 desktop artifact on the Surface Pro 11 and test registry enumeration/launching, WSL/Waydroid launchers, WebView2 navigation, sign-in callbacks, and browser profile imports.
- Configure a real OAuth provider and verify its redirect policy, PKCE support, CORS behaviour, scopes and token refresh.
- Test representative public, API-key and OAuth-protected REST APIs, including write confirmation and failure paths.
- Validate semantic extraction against real pages containing recipe/HowTo schema, article content, mixed navigation, long lists, media, and inaccessible embeds.
- Add provider-specific connector presets only where an API is officially documented and its permission model can be handled safely.
- Keep arbitrary app-window composition, private browser data access and protected-frame reconstruction out of scope: they are operating-system/browser security boundaries, not missing UI toggles.

## 12. Web-first LifeLink OS implementation direction

The next architecture phase is defined in [WEB_FIRST_OS_ARCHITECTURE.md](./WEB_FIRST_OS_ARCHITECTURE.md). This is the product-level direction for Apps, Resource Index, Resource Intelligence, Bubbles, Workspace Runtime and the future installer Update Manager.

### Immediate reliability work

- [Completed in the disclosure-stability fix] Stabilise native disclosure/dropdown behaviour: native menus retain intrinsic height, component-level `details::details-content` height interpolation is disabled, and all disclosures use one predictable plus/minus indicator.
- Fix the seven-point weekly chart: the long line-drawing dash offset previously used for weekly paths could leave them invisible. Monthly and weekly charts must both explicitly render their lines.
- Keep regression tests for the chart renderer and disclosure CSS.

### Architecture work

1. Make Apps the unified application and browser-resource inventory, with opt-in incremental sync for supported bookmarks, quicklinks, history and connected-service resources.
2. Introduce a stable Resource Index and conservative deduplication.
3. Build Resource Intelligence and a Bubble Engine that distinguishes actual activities from passive browsing/bookmark discovery.
4. Attach resources to Bubbles through a many-to-many relationship and open the original resource from the web-first Workspace Runtime.
5. Preserve existing task states, calendar date anchoring, analytics, checklists and user-authored decisions.
6. Keep passwords, cookies, autofill values and authentication tokens out of LifeLink's resource/account data. Reuse browser/OS password managers and persistent browser profiles without extracting secrets.
7. Design the installer Update Manager now, but implement native installation/update execution with the desktop installer. Verify signed release manifests and artifacts, preserve user data, and support rollback.

The immediate UI/chart fixes are implemented in the current branch. The resource graph, automatic Bubble generation, expanded browser quicklink sync and native installer updater remain planned implementation phases rather than being represented as finished functionality.
