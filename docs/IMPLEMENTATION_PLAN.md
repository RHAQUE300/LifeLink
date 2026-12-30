# LifeLink Implementation Plan

**Status:** Active implementation and verification record  
**Updated:** 30 December 2026  
**Companion:** [Architecture](ARCHITECTURE.md)

## Current build status — 30 December 2026 (merged Windows-first baseline)

This snapshot reflects PR #159 and PR #160 merged into `main` on 30 December 2026. The latest merge is `ed4208035f82d9cc4664337ec0678115e30b538f` (PR #160). The full JavaScript regression workflow passed on that merge. The Windows desktop build matrix and Windows release workflow passed on the preceding PR #159 merge; the post-PR #160 Windows release workflow is tracked separately and must finish before its packaging result is called green. Automated checks do not replace Surface Pro 11 acceptance or live provider-account testing.

| Area | Current status | Evidence / boundary |
|---|---|---|
| Core task outcomes | Implemented | Complete, Dismiss, overdue classification, outcome history and legacy migration have regression coverage. |
| Reality vs. Intention and calendar history | Implemented | Outcome summaries, immutable deadline markers and continuous weekly/monthly buckets are covered by regression tests. |
| Page Progress | Implemented baseline | Persisted page records, editable checklists, task/daily-progress linkage, stable step IDs and completion state matched by normalised text/section across reorder and refresh are regression-covered. Successful WebView2 navigation updates active page identity, invalidates stale reader state and rebinds checklist controls without creating a task. Browser-driven DOM/action acceptance remains external validation. |
| Semantic Page Engine | Implemented baseline | Structured-page analysis, conservative step extraction and safe native content reconstruction work where the page content is accessible. This is not a universal website clone. |
| Windows Original browser runtime | Implemented baseline | WebView2 hosts original sites in independent, resizable panes with popup handling, browser controls and a persistent local profile. Successful navigation is reported back to the web shell; provider policies and site-specific behaviour still apply. |
| Installed Windows PWAs | Implemented baseline | Chromium Start Menu PWA shortcuts retain app identity and attempt to resolve the installed manifest start URL using safe HTTP(S) URLs. A verified destination is carried into the Apps tile for WebView2 launch; unresolved PWAs retain their native launch path instead of guessing a URL. |
| Task Bubbles and workspace links | Implemented baseline with user controls | Automatic task grouping, resource/event links, low-confidence suggestions, related-resource intelligence, selected-task Bubble creation, and user-managed rename/merge/split are implemented. Manual changes persist through reconciliation; task-only and shared resource/calendar links are preserved. WebView2 panes retain Bubble identity and per-pane snapshots. |
| Resource Index and source sync | Implemented baseline | Stable resource identity, conservative deduplication and non-destructive source observations cover approved Browser Vault bookmarks/history while unlocked, LifeLink quicklinks, installed-PWA metadata, manual additions, search/filter and availability reporting. Locked/unavailable sources are not treated as empty and do not delete durable resources. |
| Apps navigation | Implemented | Native Apps navigation is restored after host capability readiness and on signed-in workspace entry. My Apps includes consent-gated Smart Organise with preview, audit history and undo; Resources exposes search, availability, source observations and Bubble links. |
| Google connections and sync | Implemented for supported services | Multi-account connection, account-scoped Task sync and supported Calendar/Drive context are covered by existing integration tests; provider permissions still govern availability. |
| Microsoft 365 connections | Implemented connection foundation | Personal, family-managed and school/work account paths coexist; personal uses one unified consumer Microsoft 365 connection, with an explicit account-type picker. Live consent still needs a real personal account. |
| Microsoft AI context | Implemented bounded coverage | The deep scan reads up to 50 contact summaries (name/role/company only) and up to 10 recent OneNote page bodies (sanitised), with account-scoped sources and opaque OData pagination. |
| Microsoft synchronisation | Partial by design | Continuous two-way mirroring is implemented for Microsoft To Do and Outlook Calendar. Contacts and OneNote now have account-scoped in-app management surfaces: Outlook contact create/read/update/delete and OneNote notebook/page browse/read/create/append/replace/delete. These direct writes are not a continuously mirrored local cache; live personal-account permissions and endpoint behaviour still need verification. |
| Windows packaging and updater | Implemented baseline | CI builds ARM64, x64 and x86 runtimes, MSIs, bundled Setup EXEs, portable ZIPs and Velopack feeds. The desktop host checks the compatible GitHub release feed, stages the newest update, reports progress/readiness and applies it on exit. Release signing and installed-device rollback acceptance remain external. |
| VPN functionality | Removed | No VPN client, runtime, connector or tunnel-management feature is intended to ship. Obsolete source/test references are removed and guarded by regression checks. |
| macOS application | Deferred | Windows ARM64 remains the priority until the Windows desktop experience is physically tested and accepted. |
| Hosted PWA constraints | By design | Browser CORS, same-origin, framing, OAuth and permission policies are not bypassed. Blocked sites use an honest browser fallback. |

### Validation and known boundaries

- PRs #149, #151, #152, #153, #155, #156, #157, #159 and #160 are merged into `main`; PR #154 was superseded by #155 and was not merged.
- The latest verified merge commit is `ed4208035f82d9cc4664337ec0678115e30b538f` (PR #160).
- On the PR #160 merge commit, the full `Check LifeLink JavaScript` workflow passed (run `52682477523`). The PR-head run `52682270606` also passed the complete syntax/regression job, including the new route-fragment, Bubble migration and Microsoft To Do cases.
- On the preceding PR #159 merge commit `bf93aac751a72e719481b25eb2627f282d7f762d`, `Check LifeLink JavaScript` (run `52679088237`), `Build LifeLink Desktop` (run `52679088294`), and `Release LifeLink Desktop (Windows)` (run `52679088200`) all completed successfully. The release workflow's x64/x86/ARM64 package-and-release job passed every step and retained the `LifeLink-Windows-Installers-and-Portable-Fallbacks` artifact.
- The PR #159 pull-request checks also passed before merge: JavaScript regression run `52670623848` and Windows desktop build run `52670623865`.
- The post-PR #160 Windows release workflow is run `52682477616`; it was still running at this snapshot. Its result is not represented as passed until GitHub reports completion.
- GitHub Pages build and deployment passed on the #156 merge commit. The Windows release workflow packages ARM64, x64 and x86 installers, portable fallbacks and update feeds. CI packaging does not substitute for installing and exercising those packages on the target Surface Pro 11.
- The Windows ARM64 package has not been manually exercised on the Surface Pro 11 in this repository validation pass. CI compile/package success is not a substitute for checking real WebView2 interaction, performance, sign-in, popup and app-launch behaviour.
- Personal Microsoft consent and service coverage have not been confirmed against a live personal account in this pass. School/work tenant restrictions cannot be changed by LifeLink.
- The current Windows packages are not signed with a LifeLink code-signing certificate; Windows SmartScreen/unknown-publisher prompts may appear.
- No claim is made that every website can be embedded, reconstructed, authenticated or kept signed in. Browser and provider security boundaries remain in force.

### Remaining work that requires external validation or owner-controlled credentials

1. **Surface Pro 11 acceptance:** install the ARM64 Setup EXE and test startup, real WebView2 responsiveness, three-pane layout, Bubble grouping and manual controls, side-rail behaviour, navigation, popup handling, session persistence, permissions and Waydroid/app launch.
2. **Live Microsoft account:** complete the consumer OAuth consent flow and verify Contacts, OneNote, Outlook, Calendar and To Do against a real personal account. School/work tenant policy and service-specific permissions can restrict endpoints; CI cannot validate those account settings.
3. **Page Engine browser acceptance:** run interactive tests on actual supported sites for component extraction, checklist actions, authentication/session behaviour, downloads, popup and permission handling. The navigation-to-PageProgress bridge is implemented and regression-tested, but arbitrary site DOM behaviour is not universal.
4. **Compatibility and accessibility:** perform manual keyboard, screen-reader, reduced-motion, small-screen and browser-profile/session-clearing checks on supported environments.
5. **Windows distribution:** code signing requires a real certificate and owner-controlled secret. Verify staged update installation and rollback on an installed ARM64 device; the build workflow alone cannot validate the owner’s certificate or machine state.
6. **macOS:** keep deferred until Windows is finished and accepted; do not let macOS packaging block Windows work.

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

**Current sequencing:** phases 1–4 are treated as implemented and regression-covered. Continue with the first-class Page Engine and desktop action binding after the Windows ARM64 acceptance and live-provider validation gates above. Keep platform-specific work behind the shared data and navigation contracts.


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

### Architecture work — current Windows branch status

1. **Apps and Resource Index:** implemented baseline for approved Browser Vault bookmarks/history (only while unlocked), LifeLink quicklinks, installed-PWA metadata and user-added resources. Source observations are timestamped and non-destructive; locked or disconnected sources are reported unavailable rather than treated as empty.
2. **Resource Intelligence:** implemented conservative URL deduplication and explainable resource relationships using shared task, event, Bubble and content evidence. Lower-confidence matches are reviewable suggestions; passive browsing does not create tasks.
3. **Bubble Engine:** automatic task grouping, resource/event relationships, selected-task manual Bubble creation, rename, merge, split, and persistence of user overrides through reconciliation are regression-covered.
4. **Workspace Runtime:** the Windows host opens original sites in persistent WebView2 panes, preserves Bubble identity, handles popups, and reports successful navigation back to the Page Engine so Page Progress rebinds to the active page without creating tasks.
5. **User data and credentials:** existing task states, calendar date anchoring, analytics, checklists and user decisions remain preserved. Passwords, cookies, autofill values and authentication tokens remain outside LifeLink's resource/account data.
6. **Windows Update Manager:** the desktop host uses the Velopack GitHub release feed to check once for the newest compatible release, stage that update, report progress and apply it on exit. Signature/certificate ownership and physical install/rollback acceptance remain external.
7. **Remaining scope:** extend only where additional supported browser/provider APIs expose safe metadata; validate actual site DOM interactions, live Microsoft account permissions, accessibility, device performance and the installed update/rollback path.
