# LifeLink completion audit — 30 December 2026

## Scope

Repository audited: [RHAQUE300/LifeLink](https://github.com/RHAQUE300/LifeLink), default branch `main`.

The audit checks the current mainline, open pull requests, the active Apps/WebView2 work, implementation-plan boundaries, and the older feature branches most likely to contain forgotten changes.

## Current consolidation

**One open implementation PR:** [#159 — Restore Apps and improve Windows WebView2 responsiveness](https://github.com/RHAQUE300/LifeLink/pull/159).

The PR consolidates the current user-reported Windows desktop regressions:

- Restore and correctly size the desktop-only Apps navigation item after the native bridge becomes ready, login completes, or the item is inserted/removed.
- Restore an already-open Task Bubble route when the native desktop bridge handshake completes.
- Open linked Bubble websites and calendar resources in independent WebView2 panes on entry.
- Carry the Bubble ID and display name through each opened pane so the Open Windows side rail groups windows under the right Bubble.
- Make an individual Bubble-link click create a distinct WebView2 pane. Re-activate an existing matching pane rather than making duplicates.
- Preserve unrelated open WebView2 windows when another Focus workspace is opened; reuse already-open pages for the same Bubble.
- Keep the Bubble side rail visible while Bubble panes remain open.
- Reduce rendering overhead by making Recents screenshots opt-in, limiting snapshots to the active pane, and reducing native shell blur.
- Capture WebView2 non-persistent website notifications from the LifeLink shell and independent website panes, route them into the LifeLink notification centre and Activity page, and return click/close events to the source page.
- Keep the offline PWA shell cache aligned with the new shared Resource Index module and preserve source identities during resource reconciliation.
- Add focused regression assertions for Apps sizing, automatic and manual Bubble navigation, pane preservation, notification forwarding, Resource Index source reconciliation, deduplication, and performance defaults.

WebView2's `NotificationReceived` event covers non-persistent notifications. Persistent service-worker notifications and custom in-page website banners are not guaranteed to be exposed through this API; this boundary is documented and remains a separate support item.

The PR remains separate from `main` until merged. Its live GitHub Actions status is authoritative for the exact current head.

## Already implemented on main — do not duplicate

- The built-in VPN feature and its dependencies were removed in PR #148.
- The native Apps navigation restoration and earlier WebView2 responsiveness improvements were merged in PR #152.
- Task Bubble detail pages and grouped resource links were added in PR #147.
- Bubble-aware WebView2 panes, calendar/resource association and related sync fixes were implemented across PRs #149 and #155.
- The personal Microsoft 365 connection foundation was implemented in PR #151.
- Bounded Microsoft Contacts and OneNote AI context was implemented in PR #156.
- Stable Page Progress step identity was fixed in PR #157.
- Installer/updater regression coverage and mainline status were refreshed in PR #153 and PR #158.

These merged changes are part of the current baseline and are not candidates for reimplementation merely because older branches still exist.

## Older branches reviewed

The historical Vault, browser-runtime, notification, animation, Google/Microsoft sync and ARM64 workspace branches were compared with current `main`. They are substantially behind or diverged from main and overlap changes already merged through later PRs. They must not be merged or cherry-picked wholesale. The current PR #159 is the appropriate up-to-date branch for the outstanding Apps and WebView2 corrections.

## Work that remains outside this PR's remotely verifiable scope

These items are real product or release gates, not evidence that the current code changes were forgotten:

1. **Surface Pro 11 acceptance:** install the ARM64 build and test sustained WebView2 responsiveness, navigation, three-pane layout, Bubble auto-open/grouping, popup handling, app launch, permissions and session persistence on the actual device. GitHub CI cannot emulate its GPU/compositor or user input latency.
2. **Live Microsoft consumer OAuth:** complete consent with a real personal Microsoft account and verify the provider endpoints under the permissions actually granted. Credentials and interactive consent are not available to CI.
3. **Microsoft service parity:** continuous two-way sync is currently scoped to Microsoft To Do and Outlook Calendar. Contacts and OneNote are bounded, read-only AI context sources; adding write-back needs user-facing service surfaces and explicit conflict, deletion, throttling and recovery behaviour.
4. **Page Engine depth:** richer navigation-to-Page-Progress action binding and browser-driven interaction coverage remain planned. Do not claim arbitrary sites can be cloned or that inaccessible cross-origin content can be read.
5. **Windows signing:** a LifeLink code-signing certificate and owner-controlled signing secret are required. CI cannot manufacture or safely assume those credentials.
6. **macOS:** deferred until Windows desktop acceptance, consistent with the recorded project priority.

Provider CORS, framing, authentication and permission rules remain platform/security boundaries. No paid proxy, remote browser, or new paid API should be introduced to work around them.

## Acceptance and release discipline

- Keep PR #159 as the single implementation bundle for the current Apps/Bubble/WebView2 fixes.
- Require the latest-head JavaScript workflow and Windows x64, ARM64 and x86 package matrix to pass before treating the PR as CI-ready.
- Do not describe CI package success as Surface Pro acceptance or live-provider validation.
- After merge, update `LIFELINK_MAIN_CHANGE_RECORD.md` with the merge SHA and PR summary; do not write an unmerged change into the mainline history.
