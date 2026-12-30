# LifeLink Browser Companion 1.6.2

LifeLink Browser Companion is a read-only, account-linked importer. It scans the browser profile that owns the extension and silently synchronises supported browser records into that LifeLink account's encrypted Browser Data Library.

## Install on Edge or Chrome

1. Download the **LifeLink-Browser-Companions** artifact from the latest successful browser-companion workflow.
2. Extract `LifeLink-Browser-Companion-Chromium.zip`.
3. Open `edge://extensions` in Microsoft Edge or `chrome://extensions` in Google Chrome.
4. Enable **Developer mode**, choose **Load unpacked**, and select the extracted folder containing `manifest.json`.
5. Open the extension popup and sign in with the LifeLink account email and password.
6. Enter the same Browser Data Library passphrase used by LifeLink. The extension uses it to locate and unlock that account's encrypted library.
7. Approve the read-only browser permissions and HTTP/HTTPS site access requested by the extension. New Tab quicklinks are a separate optional permission; enable them later from the extension status panel only if you want browser-provided New Tab suggestions imported.

The account password is exchanged with Supabase authentication and is not persisted. The extension retains the account refresh session in that browser profile. The Browser Data Library passphrase is kept in extension session storage, not persistent storage. After Edge restarts, the extension asks only for the library passphrase; it does not require the account password again unless the account session expires or is revoked.

## Automatic import behaviour

- The importer starts after the account is connected and the Browser Data Library is unlocked.
- It reads all supported data exposed by permissions already granted. New Tab quicklinks use a separate optional `topSites` permission, so the initial setup does not silently widen browsing-metadata access.
- While the authenticated background WebSocket is connected, the extension scans and synchronises changes on a 10-second interval. Data is merged into the account's existing encrypted vault; unchanged records are not re-written.
- When the WebSocket cannot be maintained, Chrome's minimum 30-second alarm interval is used as a recovery fallback. The ten-second interval requires the updated LifeLink Cloudflare Worker endpoint `/api/browser-sync/keepalive` to be deployed.
- The popup shows sync status and statistics only: account, profile, last successful sync, next expected sync, records scanned, category counts and errors.
- LifeLink silently merges updated encrypted vault snapshots in the background while the app is open. Sync completion never rebuilds the Browser page or changes focus or scroll position.
- Each Edge profile is an isolated browser data store. Install and connect the Companion separately in each profile you want to import. An extension instance cannot read another Edge profile's private cookie store.

## Imported browser data

The Companion imports data exposed by the browser's public read APIs:

- **Bookmarks:** bookmark tree and folder paths.
- **New Tab quicklinks (optional):** browser-provided frequently visited sites, and Firefox pinned New Tab sites where supported. These are saved in the `New Tab Quicklinks` folder using the encrypted bookmark record format. Chrome's public `topSites` API does not expose user-customised shortcut tiles, so those are not claimed as imported ([Chrome API](https://developer.chrome.com/docs/extensions/reference/api/topSites), [Firefox API](https://developer.mozilla.org/en-US/docs/Mozilla/Add-ons/WebExtensions/API/topSites/get)).
- **History:** HTTP/HTTPS visit URLs, titles, timestamps and visit counts (up to 50,000 results per scan).
- **Cookies:** values and cookie attributes exposed by `chrome.cookies`, including HttpOnly cookies. The browser's `cookies` permission and host access are required.
- **Partitioned cookies:** partition contexts associated with open top-level tabs are queried using the browser's partition-key API. Closed/inactive top-level partition contexts cannot be exhaustively enumerated through the public API.
- **Downloads:** download metadata and URL references (up to 1,000 results per scan). Downloaded file contents are not read.
- **Open tabs:** current HTTP/HTTPS tab URLs, titles and basic state. The current tab snapshot replaces the prior snapshot for that extension profile.

Chrome's public `topSites` API returns frequently visited New Tab sites but excludes user-customised shortcut tiles. Firefox can include pinned New Tab sites through its `topSites` API. Browser-specific custom tiles not exposed through these APIs are not imported. The public Edge extension API does not expose saved browser passwords, browser autofill profiles or payment-card records. LifeLink Desktop's native importer may separately import certain profile records when the operating system/browser provides a supported decrypting path. App-Bound v20 protected values are not decrypted or bypassed by this extension.

## Security and profile isolation

- Source browser data is read-only. The Companion does not create, change, restore or delete source bookmarks, history, cookies, downloads or tabs.
- Cookies are read from Edge's authorised cookie API. The Companion does not extract App-Bound Encryption keys or read protected profile databases to defeat browser security.
- Imported records remain in the shared LifeLink vault format: PBKDF2-SHA256 (310,000 iterations) and AES-256-GCM.
- Only the encrypted Browser Data Library snapshot is written to the LifeLink account. Per-profile sync statistics are stored separately and contain counts/timestamps, not cookie values.
- The website never automatically applies imported cookies to a site or transfers a browser session into WebView2.
- The Companion exposes its account/import operations only to its own trusted extension popup. It does not inject a message bridge into LifeLink pages.
- Browser profiles remain separate. The Companion labels each extension installation with a stable, profile-local identifier.

## Firefox

The Firefox package is included for build parity, but the automatic ten-second WebSocket keepalive and partition-key coverage are primarily validated against Chromium/Edge APIs. Firefox installs through `about:debugging#/runtime/this-firefox`; temporary add-ons are removed when Firefox restarts. Do not assume identical runtime behaviour on Firefox until separately tested.



## Deleted Browser Vaults

When the Browser Vault is deleted or reset in the LifeLink Browser tab, the account workspace receives a deletion timestamp. The Companion checks this marker before importing, stops its scheduled background sync, and clears its in-memory passphrase when it finds a deleted vault. Reconnect it only after creating a new Browser Vault in LifeLink. Original browser profiles remain unchanged; the extension is read-only.
