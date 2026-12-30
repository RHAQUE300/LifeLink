# LifeLink Web-First OS Architecture

**Updated:** 4 December 2026  
**Status:** Target architecture for the next implementation phases

## 1. Product definition

LifeLink is a web-first personal operating environment. It discovers the applications and digital resources a person already uses, organises related resources into actionable Bubbles, and provides a unified workspace for opening those resources and completing the associated activity.

LifeLink is not intended to replace the applications it discovers. External applications remain responsible for their own features, data models, authentication and rendering. LifeLink provides the shell, discovery, organisation, navigation, task context and system-level coordination.

The guiding principle is:

> **LifeLink manages the environment. Applications manage themselves.**

## 2. Core system layers

1. **LifeLink Shell** — navigation, desktop/workspace, taskbar or dock, window/panel management, settings and notifications.
2. **Apps** — the user's application catalogue, populated from supported browser and operating-system discovery sources.
3. **Resource Index** — a deduplicated catalogue of URLs, bookmarks, quicklinks, documents, emails, calendar events and other permitted resources.
4. **Resource Intelligence** — identifies relationships between resources and proposes activities using metadata and permitted content.
5. **Bubble Engine** — creates, updates and groups activity Bubbles from sufficiently strong evidence.
6. **Bubble Resource Manager** — maintains the many-to-many links between Bubbles and the resources needed to complete them.
7. **Workspace Runtime** — opens web applications as first-class web views and uses supported native launch methods for applications that cannot run on the web.
8. **LifeLink-native tools** — tasks, calendar, notes, checklists, analytics and other functionality that genuinely belongs to LifeLink.
9. **AI services** — optional providers that help interpret, group and prioritise information. AI is not required for basic browsing, indexing or task management.
10. **Update Manager** — checks compatible releases and, in the future desktop installer, stages, verifies, applies and rolls back signed updates.

## 3. Apps: automatic application and browser discovery

The Apps area is the inventory and synchronisation centre, not merely a manually maintained icon grid.

### Sources

- Installed Windows applications discoverable through supported Start Menu and registry sources, including installed PWAs where their app identity and launch URL can be safely resolved.
- Browser profiles that the user explicitly selects.
- Bookmarks/favourites and supported browser quicklinks or new-tab shortcuts.
- Recent browsing history when the user enables it.
- Open tabs or active browser context only where a supported browser extension or desktop bridge exposes them.
- Connected services through provider APIs and OAuth.
- User-added web applications and URLs.

### Synchronisation behaviour

- Discover supported sources and show the user what will be imported.
- Allow automatic refresh to be enabled per source; manual refresh remains available.
- Use incremental refresh where source formats permit it.
- Preserve source identity, profile, folder, URL, title and last-seen timestamps.
- Canonicalise URLs conservatively and deduplicate repeated resources without merging distinct query-dependent destinations.
- Mark a discovery source as absent or stale when it disappears; never interpret an uninstall, missing bookmark, disconnected browser profile or failed scan as permission to delete the user's LifeLink app tile or saved resource.
- Keep the app tile as a user-owned, durable record independent of its discovery sources. If an installed PWA is uninstalled, update its installed state to unavailable/not installed while retaining its canonical web URL, icon, title, associations, Bubble links and tile placement.
- If a source is removed, detach or mark only that source record. Remove the app tile only after an explicit user deletion or a separately confirmed cleanup action. A tile with a working web URL remains launchable in WebView2 even when its installed PWA source disappears.
- Distinguish `not installed`, `not detected`, `source disconnected`, `web reachable`, and `unavailable` rather than collapsing these into a destructive missing state.
- Never infer that every installed program has a web version. Prefer a known official web URL only when it is verified or user-supplied.
- Do not scan other Windows users' profiles or bypass operating-system permissions.

The current Windows inventory discovers supported installed applications and selected browser profiles. The Resource Index synchronises approved Browser Vault bookmarks and recent HTTP(S) history only while the Vault is unlocked, LifeLink-managed quicklinks and installed-PWA source records; snapshots are deduplicated and missing items become absent source observations rather than destructive deletions. The desktop companion inspects supported current-user/common Start Menu Chromium PWA shortcuts, retains the app ID and attempts to resolve the installed manifest `start_url` from the matching browser profile. A verified safe HTTP(S) URL is carried into the Apps tile for WebView2 launch. If the manifest cannot be resolved, LifeLink keeps the native shortcut path and does not guess a website URL. Browser passwords, cookies, autofill and authentication state are not imported.

## 4. Credentials, cookies, autofill and authentication

LifeLink should reuse the user's existing browser and operating-system security facilities, not become a credential collector.

- **Passwords:** never import, scrape, store or synchronise website passwords into LifeLink. Use the browser's or OS password manager.
- **Cookies and sessions:** keep them in the browser runtime's normal persistent profile store. Do not copy cookies into LifeLink localStorage, cloud sync or its task database.
- **Autofill:** let the browser or OS password manager provide autofill through its supported UI and permission model. LifeLink must not inspect form values or automate credential submission.
- **Authentication:** use OAuth/PKCE for connected services. For websites, retain the session in the same browser profile where the site and provider permit it.
- **Profile isolation:** use an explicit, persistent profile for the LifeLink desktop browser runtime. Do not silently merge it with the user's normal Edge profile or another app's profile.
- **User controls:** explain which profile is used and provide controls to clear site data or sign out.
- **PWA limits:** a normal web/PWA cannot read protected browser credential stores, arbitrarily access another browser profile, or guarantee cross-profile cookies. A desktop bridge can expose approved discovery metadata, but it must not expose secrets.

Bookmarks and quicklinks are navigation references; they do not contain the corresponding password, cookie, autofill or authentication state. These systems must remain separate.

## 5. Resource Index and Resource Intelligence

Each resource should have a stable internal ID and, where available:

- source application and source profile;
- resource type (bookmark, quicklink, page, document, email, event, file, app launch target, etc.);
- title and canonical URL or provider resource ID;
- folder/collection and parent context;
- created, last-seen and last-visited timestamps;
- permissions and acquisition method;
- optional safe metadata or permitted text summary;
- availability and last-sync state.

Resource Intelligence creates relationships such as:
- same assignment referenced by a course page, email and document;
- an event connected to its agenda and meeting link;
- a recipe connected to its source page and shopping list;
- a project connected to its documents, tasks and relevant websites.

Do not treat a bookmark, website visit or app installation alone as proof that a task exists. Activity candidates need meaningful evidence such as an explicit instruction, deadline, commitment, repeated project context or user confirmation.

## 6. Bubbles: activity containers

A Bubble represents an activity or outcome, not an individual URL or app.

- One Bubble can contain multiple resources.
- One resource can be linked to multiple Bubbles.
- Bubbles can be created from high-confidence activity evidence or proposed for user review when confidence is lower.
- Related discoveries update an existing Bubble instead of creating duplicates.
- The user can rename, merge, split, dismiss or unlink a proposed Bubble.
- AI can manage Apps tiles when enabled: propose or perform user-authorised additions, metadata/icon/title refreshes, category and grouping changes, duplicate merges, source-link updates, availability annotations and stale-source cleanup. AI must preserve the durable tile and its web launch URL when an installation disappears. It must not uninstall native apps, delete browser bookmarks, remove user-owned tiles or discard Bubble/resource associations without explicit confirmation. Provide a visible, reviewable activity log and undo for reversible tile changes.
- Bubbles retain the existing LifeLink task states: open, completed and dismissed, with overdue derived from due dates.
- Due dates require explicit source evidence; browsing timestamps must not become invented deadlines.
- Resource links should open their original resource through the Workspace Runtime.
- Missing or inaccessible resources remain visible with an honest unavailable state.

AI can propose a title, summary, deadline and resource grouping, but all important changes must be explainable and reversible. User edits and explicit decisions take precedence over inferred data.

## 7. Web-first Workspace Runtime

Prefer a resource's official web application when one exists and can be opened safely.

- In the regular PWA, open external sites in a normal browser tab when browser security or framing rules prevent reliable in-app display.
- In LifeLink Desktop, use the persistent WebView2 browser runtime as a top-level web application surface, separate from LifeLink's privileged shell.
- Keep navigation, back/forward, refresh, URL, loading state, permission prompts and close/return controls consistent.
- A discovered PWA, bookmark, quicklink or web-app catalogue entry should resolve to one canonical web-app record and launch URL. When that URL is available, LifeLink Desktop opens the original site directly in its embedded WebView2 workspace; it does not show a separate legacy Apps tile or rebuild the site's interface.
- Installed-PWA metadata (such as its display name, app identity and start URL) is discovery information, not a requirement to launch the separately installed PWA window. LifeLink uses the resolved URL in its own WebView2 surface so the user gets one consistent LifeLink workspace.
- WebView2 should provide normal browser controls and site capabilities, including navigation, back/forward, refresh, loading, popups where safely supported, downloads and permission handling. Website content remains isolated from LifeLink's privileged shell.
- Use a persistent, explicitly managed WebView2 user-data profile for site storage and sign-in within LifeLink. Do not silently copy or promise to reuse cookies or authenticated sessions from Edge or another installed PWA; the user may need to sign in once in LifeLink's WebView2 profile. Keep profile/site-data clearing controls available.
- Native Windows or Android apps remain launchable through supported launch adapters when no suitable web version exists.
- Do not promise universal composition of arbitrary native windows inside LifeLink.
- Do not force external applications through the Native Content renderer.
- The Page Engine is reserved for LifeLink-native pages and permitted semantic reading/checklist experiences. It must not pretend to recreate an application's complete behaviour.
- Website scripts must not receive the privileged LifeLink bridge or direct access to task/account data. Any bridge action must be narrow, validated and user-initiated.

## 7.1 Per-tile launch preference (desktop and web)

Every durable app tile owns its own launch preference. This is not a global device setting.

- **Web:** open the app's canonical official/user-provided URL. In LifeLink Desktop, route it into the original-site WebView2 workspace; in the PWA, use the normal browser handoff.
- **Desktop:** launch the user-selected installed Windows/Android app through its supported native launch adapter. A tile may map to a desktop app even when its web and desktop names differ.
- The user can change the preference at any time from that tile. The primary launch button always follows the currently selected preference.
- A tile with both destinations can switch between them without creating a second tile. Its URL, desktop target, icon, title, placement and Bubble/resource associations remain attached to the same tile.
- The desktop target is an explicit user selection. Do not silently map an unrelated installed program merely because it is the first item in the inventory.
- If the selected desktop app is uninstalled or no longer detected, retain the tile and preference, show the target as unavailable, and offer remapping or Web mode. Never delete the tile or its associations.
- If a tile has no web destination, Web mode is unavailable. If it has no desktop target or the desktop runtime is absent, Desktop mode is unavailable with a clear explanation; do not silently launch a different app.
- Persist preferences per tile in the user's LifeLink data so they survive app rescans and are independent across tiles.
- Discovery of a PWA or Windows app is separate from the user's launch choice. Installed PWA discovery can supply a desktop launch target while the same tile's Web choice continues to open its canonical URL inside LifeLink.

The current Apps implementation adds a per-tile Web/Desktop preference, an explicit desktop target selector, a primary launch button that reflects the saved choice, and a path to add discovered local apps as durable My Apps tiles. Installed Chromium PWA manifest start-URL resolution is now part of native discovery; a resolved URL feeds the tile's Web launch while its desktop launch continues to use the installed shortcut.


## 8. Update Manager and future installer

The web/PWA and installed desktop app have different update mechanisms.

### Web/PWA

GitHub Pages deployment and the service worker deliver web updates. The PWA may detect a new deployed build and notify the user or refresh at a safe point; it must not download and execute arbitrary repository source as an updater.

### Installed desktop application

The current Windows desktop host uses Velopack with the LifeLink GitHub release feed. It checks once for the newest compatible release, stages one update target, reports download progress and readiness, and applies the pending update when the user closes LifeLink. MSI, bundled Setup EXE, portable ZIP and architecture-specific feeds are produced by CI for ARM64, x64 and x86.

Remaining release controls are owner-dependent: code-signing certificate and signing secrets, signed release metadata, and physical installed-device validation of update/rollback. The current implementation must not treat an unsigned branch head or arbitrary repository file as an installable release.

The target release metadata should identify:

- semantic version and release channel (stable/beta);
- supported platform and architecture (including Windows ARM64 and x64);
- minimum supported installed version;
- artifact URL and SHA-256 digest;
- signature metadata and signing-key identity;
- release-notes URL and publication timestamp.

The updater should:
1. Check for compatible releases on a configurable schedule and on demand.
2. Compare installed and available versions.
3. Download to a staging location.
4. Verify the release signature and cryptographic digest before execution.
5. Apply updates atomically with minimal required privileges.
6. Preserve user data and configuration.
7. Verify startup/health after applying the update.
8. Roll back to the last known-good version if installation or startup fails.
9. Record update history and expose automatic-update, channel and restart controls.

Never trust a branch head or an unsigned manifest as an installable release. The updater must not overwrite user data or run an unverified binary.

## 9. Implementation sequence

### Phase A — immediate reliability
- Stabilise disclosure/dropdown controls and their plus/minus indicators.
- Fix weekly chart line visibility and retain the existing daily/weekly/monthly data model.
- Add regression coverage for both issues.

### Phase B — Apps and Resource Index (implemented baseline)
- Stable resource/source records separate durable user-owned app tiles from ephemeral discovery observations.
- Approved Browser Vault bookmarks/history, LifeLink quicklinks, installed-PWA metadata and manual additions reconcile into a searchable Resource Index.
- Deduplication and availability tracking preserve a resource and its Bubble links when a source disappears or is locked.
- Smart Organise uses explicit data-sharing consent, validates the complete AI layout, previews changes, records audit history and provides undo.
- Remaining extension work is limited to additional supported source APIs and broader opt-in quicklink support where a browser exposes safe metadata.

### Phase C — Bubble Engine (implemented baseline)
- Resource Graph relates resources using task, event, Bubble and content evidence; ambiguous matches are reviewable and dismissible.
- High-confidence task activity groups become Bubbles without turning passive browsing into tasks.
- Many-to-many Bubble/resource/event links, duplicate prevention and user-managed create, rename, merge and split controls are implemented.
- User choices persist across automatic reconciliation; task-only and shared resources/events move correctly.

### Phase D — Web-first workspace (implemented Windows baseline)
- Installed Chromium PWAs can resolve a verified manifest start URL; bookmarks, quicklinks and app catalogue entries use the same resource identity where supported.
- LifeLink Desktop opens original sites as top-level embedded WebView2 surfaces and preserves pane/Bubble identity.
- Navigation success updates the active URL and PageProgress controls; a real page change invalidates stale reader/task bindings, while hash-only movement preserves page identity.
- Popup handling, persistent local profile, native launch fallback and existing browser handoff remain in place. Provider policy and site-specific CORS, authentication and DOM limits still apply.
- Remaining acceptance work is interactive validation against real sites, not an attempt to clone every website.

### Phase E — installer and Update Manager (implemented baseline)
- CI publishes architecture-specific ARM64/x64/x86 desktop runtimes, MSI, bundled Setup EXE, portable ZIP and Velopack feeds.
- The Windows host checks the latest compatible GitHub release, downloads/stages the latest target and applies the pending update on exit.
- Signing, owner-controlled release credentials and installed-device rollback acceptance remain outstanding.

## 10. Acceptance criteria

- Apps can be populated from supported sources with explicit, understandable permissions.
- No passwords, cookies, authentication tokens or autofill values are copied into LifeLink's resource database.
- A resource is not automatically treated as a task without meaningful activity evidence.
- Uninstalling a PWA or disconnecting/removing a browser source changes source/availability status only; it does not delete the corresponding LifeLink tile or its web launch URL.
- AI tile management preserves user-owned records and requires confirmation for destructive removal, with reversible changes logged.
- Related resources can be attached to one Bubble without duplication.
- A PWA or web-app resource opens its original launch URL inside LifeLink Desktop's WebView2 workspace; native-only apps use supported native launch adapters.
- The same web app discovered through an installed PWA, bookmark, quicklink and old Apps catalogue entry appears once in the unified Apps inventory.
- Existing task outcomes, calendar anchoring, analytics, checklists and user data remain compatible.
- Weekly and monthly chart lines remain visible after switching periods.
- Disclosure menus open and close without parent/container shrink, and plus/minus indicators remain legible.
- Desktop updates verify signed artifacts and can roll back; the PWA relies on its deployment/service-worker update path.

