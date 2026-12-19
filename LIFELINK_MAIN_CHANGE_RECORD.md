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
