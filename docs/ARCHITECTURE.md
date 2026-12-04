# LifeLink Architecture

**Status:** Approved product and technical direction  
**Updated:** 4 December 2026  
**Scope:** Core task outcomes, calendar and analytics, LifeLink Page Engine (LPE), page-bound actions, and zero-cost local session setup.

This document extends the established LifeLink design. It does not replace the existing application, task system, calendar, analytics, navigation, or Page Engine direction. Existing functionality remains in place while the implementation is migrated in controlled steps.

## 1. Product principles

1. **Reality over optimistic reporting.** Completion, dismissal, overdue work, and work still in progress are distinct states. A dismissed task is never counted as completed.
2. **Historical facts do not move.** A completion belongs to its completion timestamp, a dismissal belongs to its dismissal timestamp, and a missed deadline belongs to its original due date.
3. **No missing time buckets.** Past and currently observed periods have continuous daily or monthly positions. A quiet period is represented by zero, not silently omitted.
4. **One page-opening pipeline.** Every link opened inside LifeLink passes through the Page Engine. Users do not have to select Native, Original, or Hybrid mode manually.
5. **Adaptive rendering, one viewer.** Native reconstruction, original browser rendering, and Hybrid rendering are strategies within one viewer; a page can use more than one strategy at once.
6. **Actions are real LifeLink actions.** Reconstructed checkboxes and viewer-toolbar actions update LifeLink's task/progress records, not just the appearance of a page.
7. **Free, local-first operation.** Do not introduce paid page-rendering APIs, paid proxy services, hosted browser sessions, or a custom password vault. Use local browser/runtime capabilities and existing OS/browser facilities.
8. **Graceful and honest fallback.** Never claim that a page is reconstructed or working when it is not. If a browser-only environment cannot access or display a page, explain the limitation and offer a supported browser fallback.

## 2. First-class task outcomes: Reality vs. Intention

### 2.1 Outcome model

A task has one current lifecycle state:

- `open`: not yet completed or dismissed. It may be on track or overdue.
- `completed`: explicitly completed.
- `dismissed`: explicitly dismissed by the user; it is not a completion.

Overdue is a derived condition of an open task whose due date has passed. It is not a terminal outcome.

The canonical persisted timestamps are:

| Field | Meaning | Mutability |
|---|---|---|
| `due_at` | Original due date/time used for deadline history | Immutable once the deadline is recorded |
| `completed_at` | Time the user completed the task | Set once on completion |
| `dismissed_at` | Time the user dismissed the task | Set once on dismissal |

The implementation may retain compatibility aliases while migrating, but new history records must not use a generic `closedAt` as the only source of truth. Keep task identity, title, source, creation time, due-date revisions (if rescheduling is supported), and dismissal reason in the outcome snapshot.

A reschedule must not rewrite a deadline that has already been missed. Preserve the original deadline and any subsequent deadline revisions so calendar history can show what was due when. If a task was not overdue before a future reschedule, the new deadline becomes the active planning deadline; a previously recorded miss remains immutable.

### 2.2 User actions and history

- Provide **Complete** and **Dismiss** as explicit, distinct actions anywhere a task can be resolved, including task detail, task lists, recovery flows, and Page Engine integrations.
- Completing sets `completed_at`, marks the task complete, and records a completed outcome.
- Dismissing sets `dismissed_at`, archives the task as dismissed, and removes it from active work without pretending it was completed.
- A generic remove/delete action must not silently convert a completion into a dismissal or vice versa. Where removal is intended to close active work, use the explicit Dismiss action and preserve the reason.
- Preserve the current task-history records and migrate legacy fields: for legacy `status: dismissed`, map `closedAt` to `dismissed_at`; for legacy completed statuses, use `completedAt` and only use `closedAt` as a documented fallback when the former is absent. Retain the original `due` value as the historical due date.

### 2.3 Dashboard: Reality vs. Intention

The Dashboard Overview must make the distribution of work visible, not present a completion count as the whole story.

Show three highlighted measures:

- **Completed** — tasks completed in the selected period/cohort.
- **Dismissed** — tasks explicitly dismissed in the selected period/cohort.
- **Overdue** — tasks still open after their due date, measured at the selected period's cutoff.

Also show **Open / on track** as the denominator context. This prevents a three-number ratio from hiding work that has not yet reached its deadline. Each measure should show a count and a percentage of the same clearly defined task cohort. The three highlighted measures must never be added together as if they were mutually exclusive when using different event-time and snapshot-time definitions.

For historical chart buckets, evaluate each task at that bucket's cutoff:
1. completed if `completedAt` is at or before the cutoff;
2. dismissed if `dismissedAt` is at or before the cutoff;
3. overdue if it is still open at the cutoff and its applicable deadline has passed;
4. otherwise open/on track.

This creates mutually exclusive historical state snapshots. A task dismissed after becoming overdue is shown as overdue in snapshots before dismissal and dismissed in snapshots after dismissal. The Dashboard should be labelled **Reality vs. Intention** (or **Overview — Reality vs. Intention**) and retain the weekly/monthly trend view.

## 3. Immutable historical calendar

Calendar markers are anchored to source timestamps, never to the date on which the app happens to be opened.

| Marker | Colour | Anchor |
|---|---|---|
| Completed | Green | `completedAt` |
| Missed deadline / overdue | Red | Original `dueAt` |
| Dismissed | Purple | `dismissedAt` |

Rules:

- A red marker is placed on the original due date when the task was still unresolved after that deadline passed. It stays on that date permanently; it is never moved to Today.
- A task completed late can therefore have a red marker on its due date and a green marker on its actual completion date.
- A task dismissed after it became overdue can have a red marker on its due date and a purple marker on its dismissal date.
- A task completed on time, or dismissed before its deadline, does not receive a missed-deadline marker.
- A task that remains overdue keeps its red marker on the original due date even if it is later completed or dismissed.
- Active future tasks may continue to appear on their planned due date using the existing upcoming-task style. That is a planning marker, not a historical red outcome.
- Use the user's calendar timezone consistently when deriving a calendar day from timestamps. Store the timestamp/date source, not a precomputed "today" label.

Historical calendar markers must be rendered from the task outcome ledger, not only from the active task list. Legacy history remains visible after migration.

## 4. Zero-gap analytics

Weekly and monthly views must use continuous, ordered time buckets.

- Include every day in the weekly range and every month in the monthly range.
- For an observed period with no activity, emit a numeric `0` and draw the point on the zero baseline. Do not filter the point out or bridge over it as if it did not exist.
- Completed and dismissed series count events in the bucket. Overdue is a historical state snapshot at the bucket cutoff. Open/on-track is the corresponding state count.
- Do not substitute zero for time that has not happened yet. Future buckets may be visually marked as future/unobserved, but remain in the axis so the range is continuous.
- Do not misrepresent time before an account began tracking. Keep the axis continuous and mark pre-tracking buckets as **Not tracked** (or visually distinguish them); from the tracking start onward, quiet buckets are genuine zeroes.
- Preserve the selected weekly start-day preference and existing chart transitions, legends, and reduced-motion behaviour.

## 5. LifeLink Page Engine (LPE)

### 5.1 Goal and pipeline

LPE is a core LifeLink subsystem, not an iframe feature. Every link opened from LifeLink—My Apps, task resources, notes, external links, and supported embedded services—enters one navigation and rendering pipeline:

**URL opened → Navigator → safety/policy checks → Page acquisition → Page analysis → Page Model → adaptive strategy planner → Native / Original / Hybrid renderer → action binding → local persistence.**

Core responsibilities:

- **Navigator:** URL validation, in-view navigation, back/forward, refresh, page identity, and history.
- **Fetcher / acquisition:** retrieve markup, styles, scripts, metadata, and assets when the source permits access.
- **Analyser:** inspect page structure, layout, semantics, links, interactive controls, media, and action-like sections.
- **Page Model:** normalised, origin-aware representation of the content and its renderable components.
- **Strategy planner:** choose a rendering strategy per page or component, and record why a fallback was selected.
- **Renderers:** native reconstruction, original browser-runtime rendering, and the hybrid compositor.
- **Action Binder:** connect extracted steps and toolbar actions to LifeLink tasks and progress records.
- **Compatibility / recovery:** detect unsupported features, preserve navigation state, retry safely, and provide clear fallbacks.
- **Cache:** cache eligible static resources and analysis locally, with origin-aware invalidation.

Suggested module boundaries:

| Module | Responsibility |
|---|---|
| `LPE.Navigator` | In-app navigation and history |
| `LPE.Fetcher` | Page/resource acquisition |
| `LPE.Analyser` | HTML/CSS/metadata/interaction analysis |
| `LPE.PageModel` | Normalised page representation |
| `LPE.StrategyPlanner` | Per-component rendering decisions |
| `LPE.NativeRenderer` | LifeLink-native reconstructed content |
| `LPE.BrowserRuntime` | Isolated original website runtime |
| `LPE.HybridRenderer` | Native chrome plus mixed page content |
| `LPE.ActionBinder` | Task, checkbox, and progress actions |
| `LPE.Security` | Origin isolation, sanitisation, and permissions |
| `LPE.Compatibility` | Unsupported-feature detection and recovery |
| `LPE.Cache` | Local resource and analysis cache |

### 5.2 Three strategies in one viewer

**Native Mode**
- Reconstruct supported articles, guides, recipes, documentation, and other content using LifeLink's own components.
- Preserve source content, hierarchy, links, imagery, tables, and meaningful styling as accurately as the available source allows.
- Convert recognised actionable sections, ordered steps, and checklists into interactive LifeLink checkboxes.
- Every checkbox is bound to a persisted Page Progress record and updates the user's Daily Progress calculation immediately.
- Never check a step merely because it was viewed. Do not mark a whole task completed just because all content was loaded. Completion remains an explicit user action.
- Keep the source URL and section reference so the user can return to the original source.

**Original Mode**
- Preserve the site's own DOM, CSS, JavaScript, and interaction behaviour using a real browser runtime.
- In the desktop/native build, use a local embedded engine/runtime (for example, a platform-supported WebView/Chromium runtime) with a persistent local profile. Do not require a paid hosted browser or remote rendering proxy.
- In the web/PWA build, use browser-native capabilities only where allowed. A web page cannot bypass CORS, the same-origin policy, or a site's anti-framing policy. If the browser cannot embed or inspect a site, make the limitation clear and provide a normal-browser fallback rather than promising a reconstruction.
- The LifeLink app's privileged context must remain separate from website scripts.

**Hybrid Mode**
- Combine Native Mode components with Original Mode components on the same page.
- Put a native LifeLink top bar around the live browser view, with the current URL/title and quick triggers: **Complete Task**, **Dismiss**, and **Track Progress**.
- Complete/Dismiss act on an explicitly linked LifeLink task; when no task is linked, offer a small task-link/create step rather than silently completing or dismissing unrelated work.
- Track Progress analyses the current page and creates/opens its LifeLink checklist.
- A live video, login flow, map, editor, or complex widget may stay in the original browser runtime while surrounding article text, headings, or navigation are rendered natively.

The strategy planner may select the best renderer for each component. Native, Original, and Hybrid are not mutually exclusive user modes.

### 5.3 Action-bound page progress

When a user opens a supported guide/article/recipe/document in Native or Hybrid Mode, LPE should identify meaningful actionable content such as ordered recipe steps, procedural instructions, checklist items, and task-like sections.

Persist a local record conceptually equivalent to:

- `PageProgress`: ID, source URL/origin, page title, created/updated timestamps, linked LifeLink task (when applicable), and ordered steps.
- Each step: stable ID, text/label, section, order, completion boolean, and optional `completedAt`.

Checkbox behaviour:
- Checking or unchecking a step updates its stored state immediately.
- The Daily Progress bar includes tracked page steps as actionable progress units, alongside ordinary tasks, without double-counting a parent page task.
- Show the page's completed-step count and percentage.
- Keep the page's checklist stable across reloads and navigation.
- Provide a clear **Complete Task** action for finalising the associated task; checking boxes alone does not silently fabricate a terminal outcome.
- Dismissal uses the task's explicit `dismissedAt` path and removes it from active work while preserving its history.

Extraction must be conservative: prefer semantic lists, checklists, recipe/procedure structures, and clearly imperative steps. Do not turn every paragraph or heading into a checkbox. If confidence is low, offer **Track Progress** as a one-click prompt with an editable checklist preview.

### 5.4 Unified viewer UI

The LifeLink viewer owns its navigation chrome and state: back, forward, refresh, URL/title, loading state, rendering strategy, compatibility status, and permission prompts. Hybrid Mode also displays the three action triggers. The user stays in one LifeLink navigation environment wherever the platform permits.

The existing iframe-based modal is a transitional implementation only. It should be replaced progressively, not removed before a working local BrowserRuntime and fallback path exist.

## 6. Zero-cost Smart Setup and sign-in continuity

### 6.1 Smart Nudge

Provide small, non-blocking Smart Nudge prompts when LPE detects a genuinely blank/unavailable page, an obvious sign-in wall, or a page that cannot be reconstructed.

- Explain the issue in plain language and offer a one-click quick setup, such as creating a tracked page, extracting a checklist, linking a task, or opening the sign-in flow.
- Do not repeatedly interrupt the same user/site. Persist per-origin dismissal/cooldown preferences locally.
- Do not claim to detect every login wall; detection is heuristic and may be unavailable for cross-origin pages.
- Never bypass authentication, automate credential submission, or scrape password fields.

### 6.2 Credentials and cookies

- LifeLink will **not** implement a custom password manager or store third-party website passwords.
- Use the user's existing OS/browser autofill and password manager (such as Keychain, Google Password Manager, or Bitwarden) when supported by the host runtime.
- Keep each site's session in the underlying browser's normal persistent local profile/cookie store. LifeLink should not copy site cookies into its app database or localStorage.
- In a desktop runtime, use the engine's persistent profile and its native storage protections. Provide controls to clear a site's session/profile data.
- In a normal web/PWA build, persistence is bounded by the user's browser context, cookie policy, privacy settings, and third-party restrictions. Do not promise that a session will cross browser profiles or private sessions.
- "Auto-login" means a previously authenticated site session remains valid and the browser can use its own autofill. It does not mean LifeLink captures passwords or silently submits credentials.
- Session persistence is opt-in where appropriate and must be origin-isolated.

## 7. Security, privacy, and platform boundaries

- Only allow `http:` and `https:` page navigation. Reject script/data/file or other unsafe schemes from untrusted links.
- Sanitize all content before native rendering. Never insert untrusted page HTML into LifeLink's privileged DOM without sanitisation.
- Run original website JavaScript in a separate origin/process/profile context with no direct access to LifeLink account data or task APIs.
- Bridge website content to LifeLink only through explicit, narrow, user-triggered actions.
- Keep permissions (camera, microphone, clipboard, downloads, notifications) disabled until the user or platform permission flow grants them.
- Respect source access controls, authentication, robots/usage restrictions, framing policies, and copyright. Do not promise that every page can be perfectly reconstructed.
- Do not add a paid proxy, cloud browser, hosted scraping service, or external password vault to satisfy the zero-cost/local requirement.

## 8. Current implementation baseline and migration notes

The current single-page implementation already contains useful foundations:

- `dismissTask()` exists and the task detail view exposes a dismiss action.
- `S.taskHistory` stores archived task outcomes. Current legacy records use `closedAt`, `completedAt`, `due`, and statuses such as `completed_ontime`, `completed_late`, and `dismissed`.
- The Overview chart already has Completed, Not completed, Overdue, and Dismissed series, and weekly/monthly tabs.
- The calendar already renders green completed markers, purple dismissed markers, red overdue markers, and upcoming due tasks.
- Important gaps to close: dismissal currently relies on `closedAt`; red overdue markers are currently rendered from active tasks only and disappear after closure; some chart buckets are represented as `null` and omitted from line geometry; early monthly buckets are suppressed.
- The current `openBrowser()` flow is platform-aware. In the regular PWA it opens the original website in a normal browser tab (with an explicit popup-blocked recovery), because a PWA cannot create an unrestricted browser runtime. In LifeLink Desktop it sends a narrow message to the local Windows host, which keeps the LifeLink PWA alive in one WebView2 control and opens the website as a top-level page in a second WebView2 control. The old iframe/Page Engine viewer remains for supported reading/preview workflows and compatibility paths; it is not treated as the universal app runtime.

### 8.1 Implementation state

The current `index.html` now includes:
- timestamped task outcomes and legacy-field migration;
- task-row and task-detail dismissal actions, with deletion kept distinct;
- the Reality vs. Intention overview;
- calendar markers derived from completed, dismissed, and missed-deadline timestamps;
- full weekly/monthly chart buckets;
- persistent PageProgress records and progress checkboxes;
- semantic ordered-list / checkbox extraction when same-origin access is permitted;
- a Hybrid viewer action strip, task linking, quick setup, and open-in-browser fallback.

The current web implementation now has a CORS-aware, no-script Native reading renderer for pages whose servers explicitly permit HTML acquisition. It reconstructs selected article/main content through a whitelist of semantic elements, keeps only safe HTTP(S) links and images, and converts ordered/named instruction lists and clearly imperative paragraphs into interactive LifeLink steps. It does not execute source scripts or inject source CSS. A lightweight strategy decision keeps pages with forms, media, canvas, or other complex controls in Hybrid mode; blocked or unsuitable acquisitions fall back to the live iframe/normal browser. Cross-origin acquisition omits cookies; same-origin requests use the existing same-origin session.

External HTTP(S) links from LifeLink's app UI now route through the Page Engine, while internal LifeLink routes, downloads, and explicit action links are preserved. PageProgress is persisted with a linked parent task. While active, the parent task is excluded from the progress total when its individual steps are counted; Complete and Dismiss close that checklist out of active progress, and Reopen restores it. Historical step state remains saved. Smart Nudge uses URL/content heuristics, a one-click quick setup, a dismiss control, and a locally stored per-origin cooldown.

The regular web/PWA build still does **not** provide a dedicated browser process or unrestricted cross-origin DOM access. A first Windows desktop companion now exists under `desktop/LifeLink.Desktop`: it hosts LifeLink and original websites in separate WebView2 controls, shares a persistent local WebView2 profile, offers native back/forward/refresh/return controls, and accepts a narrow message bridge only from the LifeLink Pages origin. External website content does not receive the LifeLink bridge. The `On this device` shelf can launch allow-listed Windows executables or Android packages through WSL/Waydroid; those native apps run in their own OS windows rather than being composited into the browser surface. The first-run Waydroid manifest includes the existing Edge Android and Play Store package IDs.

GitHub Actions has successfully published both `win-arm64` and `win-x64` desktop artifacts. That verifies restore, compilation and publishing only; a physical-device smoke test on the Surface Pro 11, site-by-site sign-in tests, popup/permission tests, and app-launch tests are still required. The WebView2 profile is separate from the user's regular Edge profile. Some identity providers reject embedded user agents and must be completed in the system browser; no universal sign-in or session guarantee is made. The implementation is an initial reliable runtime foundation, not yet a universal app compositor or a replacement for all site-specific/native integrations.


Migrate existing data in place and preserve current task history, calendar events, chart animation, app navigation, and user preferences. Do not wipe existing user records or rewrite unrelated UI.

## 9. Definition of done

The architecture is realised when:
- Complete and Dismiss are explicit, distinct, persisted outcomes.
- Completed, dismissed, overdue, and on-track work are represented honestly in the Dashboard and historical charts.
- Calendar outcomes remain pinned to immutable source timestamps after tasks leave the active list.
- Observed empty analytics buckets render as zero without gaps.
- Every LifeLink-opened link uses the LPE navigation pipeline.
- Native pages can create persistent, actionable checklists tied to Daily Progress.
- Hybrid pages have the LifeLink action bar and correctly bound task actions.
- Original rendering uses a local browser runtime where available, with honest web-platform fallbacks.
- Smart Nudge is useful, quiet, and locally configurable.
- External passwords are never stored by LifeLink, and session continuity uses the underlying browser profile.
- No paid rendering, proxy, or password-storage service is required.


## 10. Semantic page intelligence and service integrations — implementation addendum

The Page Engine now has a separate, read-only semantic analysis module. It parses captured HTML as data and inspects supported Schema.org JSON-LD types, including `Recipe`, `HowTo`, `FAQPage`, article types, `Product`, and `Course`. It also extracts page headings, concise descriptions, selected structured facts, and conservative action candidates from structured instructions and clearly imperative lists. The user can inspect these results and create a real PageProgress checklist using the existing task/progress model.

The analyser does not execute source scripts, inspect passwords or hidden form values, bypass same-origin rules, or claim that a protected widget has been reconstructed. A type label is a classification, not a guarantee that every field of that schema was present or understood. Candidate instructions remain user-reviewable.

A new **Apps → Connected services** workspace provides configurable REST API connectors. Connector definitions and action descriptions are stored in the browser's local account-scoped storage. API keys, OAuth access tokens, refresh tokens, PKCE verifiers and pending OAuth state are kept in session storage rather than the synced LifeLink workspace. The connector supports public endpoints, configurable API-key headers, and OAuth 2.0 Authorization Code with PKCE for public clients. Actions use relative paths constrained to the configured API origin and support GET, POST, PUT, PATCH and DELETE. Write operations require an explicit confirmation. API results are displayed as text; only results deliberately selected with **Use result in AI** enter a subsequent AI prompt, with sensitive response fields redacted.

This is a user-configured connector framework, not a universal adapter for every commercial product. Each service still needs its own API endpoint definitions, scopes and provider registration. In the regular PWA, API fetches and OAuth token exchanges require provider CORS permission. In LifeLink Desktop, the isolated WebView2 shell routes configured API requests through a native HttpClient transport with HTTPS and connector-origin checks, a fixed method set, no redirects, no cookies/default credentials, bounded request/response sizes and restricted headers. This is a local native transport, not a hosted proxy. A provider may still reject access under its authentication, scope, IP or network policy. Confidential OAuth clients requiring a client secret are not supported by this public-client PKCE flow.

The desktop companion now also discovers registered Windows desktop programs from the 64-bit, 32-bit and current-user uninstall registry views, in addition to Start Menu apps and the existing configured Waydroid launchers. It launches only a discovered executable path or a validated Start Menu application identifier. Browser-profile discovery has been broadened to Chromium, Yandex Browser, and additional Firefox-family profile locations. The import boundary remains the current Windows user's browser-profile folders: bookmarks and recent HTTP(S) history may be imported with explicit user approval, but passwords, cookies, payment data, autofill secrets and authentication tokens are excluded.

The native WebView2 host now reports completed website navigation back to the LifeLink shell so the reader URL and page context do not silently remain attached to an earlier page. OAuth can request the Windows default browser from the desktop host, with a redirect URL paste-back path when the external browser and LifeLink use separate browser sessions.

These additions do not remove platform boundaries. Windows registry enumeration is not a guarantee that every installed or packaged application is discoverable. Other Windows user profiles are not scanned. Arbitrary native application windows are not universally composited into LifeLink, and no PWA can read protected cross-origin frames, closed shadow roots or a website's private JavaScript state. Provider-specific setup and physical device validation remain required.

## 10. Web-first LifeLink OS direction

The product direction has been clarified: LifeLink is a web-first operating environment that discovers the user's apps and digital resources, organises related resources into activity Bubbles, and opens those resources through a unified workspace. External applications retain responsibility for their own functionality, rendering, data and authentication. The Apps area is the discovery/synchronisation centre; the Resource Index and Resource Intelligence connect discovered items; the Bubble Engine creates actionable activity containers; and the Workspace Runtime opens the original web application or a supported native app.

This direction supersedes any assumption that LifeLink should recreate or natively render every external application. The Page Engine remains useful for LifeLink-native content and permitted semantic reading/checklist experiences, but it is not the general-purpose application runtime. The detailed target architecture, credential boundaries, resource model, Bubble lifecycle, web-first runtime and future installer updater are specified in [WEB_FIRST_OS_ARCHITECTURE.md](./WEB_FIRST_OS_ARCHITECTURE.md).

Passwords, cookies, autofill values and authentication tokens remain outside the Resource Index. Bookmarks and quicklinks are navigation references, not credential stores. Website sessions should remain in the underlying browser's persistent, origin-isolated profile; existing browser/OS password managers provide autofill; connected services use OAuth/PKCE. The future desktop installer updater must verify signed release artifacts and support rollback. The PWA continues to update through its deployment and service-worker lifecycle.
