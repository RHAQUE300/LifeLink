# LifeLink Main Branch Change Record

This file records user-requested changes merged into `main`. Keep each entry identifiable by date, pull request, and merge commit. Changes should remain in their feature area until the user confirms they work; only then should follow-up cleanup/refactoring consolidate them.

## 2026-12-20 — PR #36
- Removed Home daily/weekly outcome graphs and the associated overall-stats helper line.
- Moved Calendar activities into the Task Outcomes disclosure.
- Made Recents a single-row collapsed disclosure and refreshed it from encrypted WebView2 history.
- Added actual WebView2 viewport JPEG snapshots to Recents.
- Improved one-click personal autofill while preserving the no-submit/no-Enter behavior.
- Queued locked-session WebView2 visits in memory and flushed them to encrypted Vault storage after unlock.
- Merge commit: `c059c9b`.

## 2026-12-20 — PR #37
- Added the native Alt+H Browser History window backed by encrypted Browser Vault history.
- Restored Alt+F / toolbar Fill to the shared Vault website-login workflow; it matches the active site's host and never submits the page.
- Prevented optional post-unlock UI refresh failures from being reported as Vault authentication failures.
- Added profile-island quick settings with a Show more route to full Settings.
- Redesigned Recents: collapsed mode displays seven compact preview tiles in one row; expanded mode displays the current day's snapshots in a vertically scrollable seven-column grid.
- Removed the grey “Recently opened” subtitle and count from Recents.
- Extended the daily Recents collection and snapshot cache limits; prior visits remain in encrypted Browser Vault history.
- Passkey / Windows Hello Vault unlocking remains explicitly out of scope and is not implemented.
- Merge commit: `326a202a3079b5ca7fb130b51c8234532c880afe`.
## 2026-12-20 — PR #38
- Corrected the native Browser History shortcut to Alt+Shift+H; Alt+H no longer opens History.
- Kept the Recents seven-item preview visible in its disclosure summary while expanded and removed the plus/minus indicator.
- Refined coordinated expand/collapse motion for Recents and Task Outcomes, including reduced-motion handling.
- Merge commit: `04df9f944cb0668f416aed3358dea412b1eef8c5`.
## 2026-12-20 — PR #39
- Added the AI-filtered notification island, swipe actions, startup screen, and Supabase account sign-up experience.
- Fixed Recents so the seven-item preview row is not repeated in the expanded grid; the expanded grid begins with item eight.
- Kept Alt+H exclusively for Home and Alt+Shift+H exclusively for native Browser History; the desktop History shortcut now requires exactly Alt+Shift (no Ctrl or Windows modifier).
- Fixed the Browser Vault passphrase dialog so successful unlock/create operations remain successful even if optional profile refresh or library-view rendering fails afterward.
- Merge commit: `2f1d7f86994515790e48722b308aaeee98532b2c`.

## 2026-12-20 — PR #40
- Fixed Recents hover/active/focus styling so the disclosure summary and preview strip stay visually neutral; only the “Recents” heading receives the accent highlight.
- Merge commit: `fbb38f6b838bb772f01c8e6a93c0c5e6a3eb9ac6`.

## 2026-12-20 — PR #41
- Hid the redundant “0 unfinished tasks past their due date” message when there are no overdue unfinished tasks.
- Removed the “Browser vault locked” heading and its explanatory paragraph.
- Moved Unlock, Delete vault, and Complete data reset into a single horizontal action row beside the Profiles title; the row can scroll horizontally on narrow screens.
- These overdue-task, Browser Vault, and Profiles changes apply across the hosted website, installed PWA, and LifeLink Desktop.
- Kept Apps hidden only on the ordinary hosted website; installed PWA and LifeLink Desktop retain Apps.
- Merge commit: `b651fef8ab66efc4cdfdd762fa9cff50e87a37c5`.

## 2026-12-20 — PR #43
- Removed Apps and Recents from the hosted website and installed PWA, including their related feature functionality.
- Retained Apps and Recents in LifeLink Desktop (Windows WebView2 and native macOS).
- Merge commit: `55b0c790c2eefe375153620a5f498df8ad5b6e1e`.

## 2026-12-20 — PR #45
- Removed the “An existing encrypted library was found. Your saved records will be kept.” reassurance paragraph from the Browser Data Library unlock prompt.
- Removed passphrase Show/Hide controls from the Browser Vault prompt; passphrase fields remain masked in both unlock and create flows.
- Kept passphrase validation, confirmation, cancel, and unlock/create actions intact.
- Merge commit: `03de941a84e86889f0d13412fab82ca54add1d89`.

## 2026-12-20 — PR #48
- Removed the remaining existing-library purpose line and empty spacer from the Browser Vault unlock prompt; passphrase fields remain masked without Show/Hide controls.
- Routed Alt+Shift+H to LifeLink's built-in Browser Vault unlock prompt in the web app and native Desktop shell, replacing the native WebView2 Browser History shortcut.
- Added animated entry for the Browser Profiles panel and animated profile expansion, respecting reduced-motion preferences.
- Added confirmed per-profile removal from LifeLink's Profiles list and Browser Data Library (public and encrypted); original Edge/Chrome/Firefox browser profiles and source data are not deleted or modified.
- Fixed the Windows Desktop shortcut handler's missing Shift modifier declaration.
- All required checks passed: JavaScript syntax/regression tests, Windows x64/x86/ARM64 builds, and universal macOS app/DMG build.
- Merge commit: `c1a94ae3a866e594b200572b150bf0a75596fd35`.

## 2026-12-21 — PR #49
- Made Browser Profiles panel entry and individual profile expansion animations trigger reliably after mounting; profile removal remains visible while collapsed and requires confirmation without modifying source browser profile data.
- Added stable, side-by-side Show More and Save Profile actions to the Floating Island, and fixed circular clipping of the top-bar profile picture.
- Reformatted pending AI destructive actions into a readable expandable list with an action count/type and an explicit notice that nothing has been deleted or changed yet; corrected misleading AI completion claims.
- Redesigned Smart Break as a substantially larger, centred modal with improved spacing and countdown readability, a dark blurred backdrop, responsive sizing, and reduced-motion support.
- Added regression coverage for the profile, Floating Island, AI confirmation, and Smart Break UI changes.
- All required checks passed: JavaScript regression workflow, Windows Desktop builds, and universal macOS DMG build.
- Merge commit: `3a52265988cda214b7d63bdebdb3f74c3bcf2bf3`.

## 2026-12-21 — PR #47
- Removed the duplicate Show more button beside Save Profile in the Account & Profile Floating Island action row.
- Retained the original header Show more control and the Save Profile action.
- Updated regression coverage to assert the original header control remains and the duplicate is absent.
- All required checks passed: JavaScript syntax/regression tests, Windows x64/x86/ARM64 builds, and universal macOS app/DMG build.
- Merge commit: `0c36999953f58f8b58ee3d791726d31dd7dfe068`.


## 2026-12-21 — Smart Break, Browser Profile Delete and notification swipe polish
- Increased Smart Break contrast and prominence with a stronger dimmed backdrop, an opaque light/dark panel, higher stacking order, clearer typography, and a larger countdown; retained responsive centring on phones.
- Renamed the Browser Profiles action to **Delete** and restyled it as a compact, consistently aligned destructive-action pill.
- Updated notification gestures so cards track the full horizontal swipe and animate completely off-screen in either direction before dismissing or toggling read/unread.
- Added regression assertions for Smart Break contrast, the Delete action, and full-distance bidirectional notification swipes.
- Restyled Recents and Quick Links as matching rectangular tile grids, with centred titles, balanced vertical padding, consistent title sizing, and responsive sizing; retained Quick Link removal controls.

## 2026-12-21 — PR #52: Windows installers and portable fallbacks
- Added direct per-machine MSI installers for Windows x64, x86, and ARM64.
- Retained separate architecture-specific portable ZIP packages as recovery/alternative downloads; these contain portable application builds, not installer bundles.
- Added a universal macOS DMG installer and a separate ZIP containing the portable `LifeLink.app` bundle.
- Kept architecture-specific Velopack update channels and unique package versions so Windows architecture assets do not collide in a shared release.
- Added CI artifact publishing and regression coverage for all installer and portable package variants.
- **Ongoing release requirement:** every new LifeLink release/change that updates distributable desktop builds must publish both the recommended installers and their matching portable ZIP alternatives for every supported platform/architecture. Do not remove either format.
- All required checks passed: Windows x64/x86/ARM64 packaging, JavaScript regression tests, and universal macOS DMG/portable ZIP build.
- Merge commit: `15380168999d8b63ca7dfa26e77e314f7796f088`.


## 2026-12-21 — PR #54: Unified Microsoft 365 connection
- Replaced five separate new Microsoft connector choices with one Composio-managed Microsoft 365 authorisation; Outlook, Calendar, To Do, OneDrive, Excel, Teams and SharePoint access now use the unified toolkit where the signed-in account and granted Microsoft permissions support them.
- Kept pre-existing legacy Outlook, OneDrive, Excel and Teams connections visible and individually disconnectable; new connections use only the unified `microsoft_365` toolkit and avoid creating another active unified connection.
- Updated Composio auth-config and connected-account lifecycle calls to API v3, while tool execution uses API v3.1.
- Updated the AI organiser to collect Outlook mail/calendar, Microsoft To Do tasks, OneDrive files, Excel workbook data, Teams chats and Teams channel messages through Microsoft 365 toolkit actions.
- Added regression tests for the unified connection, tool mappings, provider-specific pagination, and CI execution.
- All required checks passed: JavaScript regression/syntax tests, Windows x64/x86/ARM64 package builds and artifact uploads, and universal macOS DMG/portable ZIP build.
- Merge commit: `e5ae6f7bb7e1c6567beb316583242402dda61d02`.
- **Remaining integration work:** this PR establishes the single Microsoft connection and LifeLink's Microsoft data-collection path. Continuous bidirectional synchronisation and conflict-safe write-back for LifeLink records are not yet implemented; they remain a separate sync-engine phase. The existing Supabase Microsoft identity sign-in flow is also unchanged. Google AI and Google OAuth credentials were not modified.


## 2026-12-21 — PR #55: Bidirectional Microsoft To Do and Outlook Calendar sync
- Added two-way Microsoft To Do task synchronisation with LifeLink tasks, including imports, creates, updates, completion, deletion queues, account-scoped IDs, conflict handling, and suppression of dismissed remote tasks.
- Added two-way Outlook Calendar event synchronisation, preserving all-day and multi-day event details and duration, resolving concurrent edits, and retaining local copies when remote records are deleted.
- Added periodic background sync, Settings controls, explicit confirmation before bulk-uploading existing LifeLink tasks or events, and regression tests.
- Respects LifeLink's 25-active-task limit; overflow remains in Microsoft To Do.
- All required PR checks passed: JavaScript regression workflow, Windows Desktop build, and macOS DMG/portable ZIP build.
- Merge commit: `53b37c7a0451bf10ce205ee6e4ef7db59628b683`.


## 2026-12-29 — PR #149: Windows ARM64 workspace, Bubble links and Microsoft sync hardening
- Hardened WebView2 snapshot capture and decode sizing, preserved the three-pane L layout, and removed the phantom fourth pane.
- Kept website links, task resources and Calendar event/meeting links associated with their Task Bubbles; normal clicks open independent LifeLink WebView2 panes and Ctrl+Shift-click is the explicit external-browser gesture.
- Preserved Google/Outlook Calendar link metadata and corrected Microsoft To Do deletion propagation.
- Kept continuous two-way Microsoft synchronisation scoped to To Do and Outlook Calendar rather than implying every Microsoft 365 service is fully mirrored.
- All required Windows and JavaScript checks passed.
- Merge commit: `8b5fd1e19095db749b2cf7d95f9247f3447f0ccc`.

## 2026-12-29 — PR #151: Unified personal Microsoft 365 account connection
- Added one Microsoft **Add account** entry point and an account-type picker for Personal, School or work, and Family-managed accounts.
- Added one unified Composio Microsoft 365 connection for personal consumer accounts with delegated Graph scopes; existing work/school and family-managed paths remain separate and multiple accounts can coexist.
- Prevented the personal account's AI-organiser scan from attempting organisation-only Teams resources.
- Documented supported-service boundaries: continuous two-way sync remains Microsoft To Do and Outlook Calendar; other services are available only where their APIs, tools and account entitlements permit.
- JavaScript regressions and Windows x64, x86 and ARM64 packaging checks passed.
- Merge commit: `f4ff857933131e5c2b278df09501cb66cee42b31`.

## 2026-12-29 — PR #152: WebView2 responsiveness, Task Bubble panes and Apps navigation
- Restored Apps navigation after the native host capability handshake and when entering the signed-in workspace.
- Carried the owning Bubble ID through Focus workspace requests so all opened WebView2 panes retain the correct Bubble association.
- Revealed the Open Windows side rail when a Bubble workspace or Bubble link opens.
- Reduced backdrop and pane snapshot capture frequency/size; updated only the affected snapshot image instead of rebuilding the full side rail.
- JavaScript regression checks and Windows x64, x86 and ARM64 packaging checks passed.
- Merge commit: `247e35a986ed18720a03c734887effaa5d085b38`.


## 2026-12-30 — Personal Microsoft Contacts and OneNote AI context
- Added account-scoped Microsoft Graph ingestion for Outlook Contacts and OneNote pages through the unified Microsoft 365 connection.
- Added support for opaque OData continuation URLs and kept the deep scan bounded to 50 contact summaries and 10 recently modified OneNote page bodies.
- Contact context includes only display name, role, company and last-modified time; email addresses, phone numbers and personal contact notes are not copied into AI context.
- OneNote HTML is sanitised before it is added as AI context. Both sources remain read-only context, not local two-way sync.
- Added mocked regression coverage and wired it into JavaScript CI and Windows release validation.


## 2026-12-30 — PR #153: Windows installer regression coverage and completion status
- Replaced the stale VPN-era Windows updater test with regression coverage for the current Velopack/WiX installer, background agent, updater and x64/x86/ARM64 package matrix.
- Added the regression to the normal JavaScript workflow and Windows release validation.
- Removed obsolete WireGuard-era installer tests, VPN motion selectors and stale installer/audit references.
- Refreshed the implementation plan with current feature boundaries and explicit physical-device/provider validation gates.
- The final PR JavaScript and Windows architecture checks passed; mainline Windows x64/x86/ARM64 package build passed after merge.
- Merge commit: `b7afe94a35da23130d97b9dd59b88acb6d650ed3`.

## 2026-12-30 — PR #155: Task Bubble WebView2 grouping and native navigation
- Rebased the final Bubble/WebView2 performance and navigation changes onto the current mainline after PR #154's base moved.
- Kept Bubble identity attached to native panes, ensured the Open Windows rail appears for Bubble workspaces, and retained the capture-free native dock/overlay design.
- Corrected a stale WebView2 regression assertion to match the no-thumbnail, no-WPF-drop-shadow overlay design.
- JavaScript regressions and Windows x64/x86/ARM64 package checks passed.
- Merge commit: `7726ad68601185a1dd4996e31f3c42ab48c3b242`.

## 2026-12-30 — PR #156: Personal Microsoft Contacts and OneNote AI context
- Added account-scoped Microsoft Graph collection for Outlook Contacts and OneNote pages through the unified personal Microsoft 365 connection.
- Added opaque OData continuation URL support and bounded deep scans: up to 50 contact summaries and up to 10 recently modified OneNote page bodies.
- Contact context excludes email addresses, phone numbers and personal contact notes; OneNote HTML is sanitised before becoming AI context.
- Added mocked regression coverage for pagination, account isolation, privacy minimisation, recent-page selection and content sanitisation.
- Contacts and OneNote remain read-only AI context sources, not local two-way sync; continuous mirroring remains To Do and Outlook Calendar.
- JavaScript workflow passed 52 steps on the final PR head; mainline Windows x64/x86/ARM64 package build and Pages deployment passed after merge.
- Merge commit: `07def46bb1ff9ab52623d1b76849ae90e8fe8bac`.

## 2026-12-30 — PR #157: Stable Page Progress step identity
- Fixed checklist refreshes to match previous progress by normalised step text and section instead of array index.
- Reordered steps now retain their own stable IDs, checked state and completion timestamps; new or materially changed steps start unchecked.
- Added regression coverage for reorder, insertion and modified step text; wired it into JavaScript CI and Windows release validation.
- JavaScript workflow passed 53 steps; Windows x64, x86 and ARM64 package builds and artifact uploads all passed.
- Merge commit: `39a03ec4d63ea45ab65df73301235830a9793d17`.


## 2026-12-30 — PR #159: Resource Index, Page Engine, AI app management and Windows WebView2 reliability
- Added the first-class Resource Index with stable identities, non-destructive source reconciliation, approved Browser Vault sources, LifeLink quicklinks and installed-PWA metadata.
- Added explainable Resource Graph relationships and user-managed Task Bubble creation, rename, split and merge workflows.
- Hardened Page Engine identity and progress binding; low-confidence extraction remains reviewable rather than silently creating tasks.
- Added consent-gated Smart Organise with preview, history and undo, plus account-scoped Microsoft Contacts and OneNote management surfaces.
- Fixed Windows WebView2 pane lifecycle, Bubble identity, native notifications, installed-PWA start URL handoff and asynchronous app inventory loading.
- JavaScript regression, Windows x64/x86/ARM64 build matrix and Windows release workflow all passed on the merge commit.
- Merge commit: `bf93aac751a72e719481b25eb2627f282d7f762d`.

## 2026-12-30 — PR #160: Route-specific Bubble identities and Microsoft sync correctness
- Preserved route-style URL fragments as distinct Resource Index and Task Bubble identities while removing ordinary anchors and credential-bearing fragments.
- Migrated legacy base-URL task ownership so separate routed pages no longer collapse into one Bubble; orphaned legacy resources are prevented from reattaching.
- Corrected Microsoft To Do due-date conversion for UTC timestamps in the user's local calendar date, preserved date-only midnight values, and repaired untouched dates previously imported with the wrong date.
- Preserved existing Microsoft To Do in-progress status during local edits and used provider modification timestamps from successful Microsoft To Do and Outlook Calendar pushes when available.
- Added behavioural regression tests for route-fragment ownership, URL sanitisation, time-zone conversion, date repair, cleared dates, status preservation and subsequent remote edits.
- Full JavaScript syntax/regression workflow passed on the PR head and again after merge. The post-merge Windows release workflow is tracked separately in `docs/IMPLEMENTATION_PLAN.md`.
- Merge commit: `ed4208035f82d9cc4664337ec0678115e30b538f`.


## 2026-12-30 — PR #167: Repository-wide UI layout and rendering consistency
- Repaired a missing closing `</style>` boundary that caused the Resource Index component stylesheet to be swallowed by the preceding Task Bubble style block.
- Fixed mobile AI history rail children retaining a desktop minimum width that clipped the drawer on narrow phones.
- Clamped saved/dragged floating AI Island coordinates to the current viewport, including after resize, so the panel remains reachable.
- Prevented persisted floating Island inline coordinates and drag behaviour from overriding the expanded Google account manager's full-panel desktop and mobile insets.
- Aligned the Windows WebView2 Open Windows rail and edge-zone height with the same 88px top and 18px bottom insets used by the app pane, removing an 8px canvas overflow.
- Reworked rendering style validation to parse real HTML style elements rather than matching style-like text inside scripts; added checks for style boundaries/IDs, CSS balance, AI drawer/Island geometry, and native WebView2 pane/rail bounds.
- JavaScript regression workflow passed all 58 steps. Windows x64, x86 and ARM64 desktop publish/package/upload jobs all passed.
- Merge commit: `14d84145365ba8f0262c475a8f2ab6e79d1ff2bc`.
