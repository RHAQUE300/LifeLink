# LifeLink Browser Companion 1.5.0

LifeLink Browser Companion connects the LifeLink Browser library to a real browser profile. The same core vault format is used by the Chromium and Firefox packages.

## Packages

- **Chromium package:** Microsoft Edge, Google Chrome and compatible Chromium browsers.
- **Firefox package:** Firefox 128 or later, using the Firefox-specific Manifest V3 background configuration.

The GitHub Actions workflow **Build LifeLink Browser Companions** publishes both ZIP packages as the `LifeLink-Browser-Companions` artifact.

## Install on Edge or Chrome

1. Download the **LifeLink-Browser-Companions** artifact from the latest successful browser-companion workflow.
2. Extract `LifeLink-Browser-Companion-Chromium.zip`.
3. Open `edge://extensions` in Edge or `chrome://extensions` in Chrome.
4. Enable **Developer mode**, choose **Load unpacked**, and select the extracted folder containing `manifest.json`.
5. Open LifeLink and reload the page. The Browser runtime should report the browser companion as connected.
6. Open its extension popup and create a vault or unlock the existing vault.

The same Chromium package can be loaded into compatible Chromium browsers such as Brave, Vivaldi and Opera. API support and permission prompts can vary by browser; LifeLink reports the connected browser name rather than assuming that every installation is Edge.

## Install on Firefox

1. Download and extract `LifeLink-Browser-Companion-Firefox.zip`.
2. Open `about:debugging#/runtime/this-firefox`.
3. Choose **Load Temporary Add-on…** and select the extracted `manifest.json`.
4. Open LifeLink and reload the page.
5. Open the LifeLink extension popup and create or unlock the browser vault.

Firefox uses the Firefox-specific Manifest V3 background configuration. A temporary add-on loaded through `about:debugging` is removed when Firefox restarts; a permanently installed signed build requires publishing/signing it through Mozilla Add-ons.

## Browser features and permissions

LifeLink requests optional browser permissions only when the feature is enabled or used.

- **Bookmarks:** inspect, import, create, update and remove bookmarks.
- **History:** search, import and add history records. Deleting history requires an explicit date range or exact URL.
- **Tabs:** list, open, update and close tabs. Opening a new tab is supported by the browser tabs API; reading or changing existing tabs requires the optional tabs permission.
- **Downloads:** inspect and start/cancel downloads. Downloaded file contents are not imported.
- **Cookies and site access:** requested separately for the website being captured or restored.
- **Autofill:** requests temporary access to the current site and fills visible login fields only after you select the action. It never submits the login form.

## Encrypted vault and transfers

The extension keeps only an encrypted vault snapshot in its own browser storage. The passphrase is not persisted; the derived key remains in the active extension background session. If the browser unloads the background context, unlock the vault again.

The shared vault format uses PBKDF2-SHA256 (310,000 iterations) and AES-256-GCM.

- **Browser → LifeLink:** unlock the extension vault, then use **Import bookmarks and history from connected browser** in LifeLink → Apps → Browser → Browser runtime. The records are merged into the currently unlocked LifeLink vault.
- **LifeLink → Browser:** expand a website in the Browser library and choose **Add bookmark to selected browser** when the connected companion is the selected runtime. This is intentionally site-specific; LifeLink does not bulk-copy unrelated profiles into one browser.
- **Migration-first transfer:** in LifeLink → Apps → Browser → Browser runtime, unlock the companion vault in its popup, refresh its status, then choose **Migrate companion vault into LifeLink**. LifeLink merges the records into the currently signed-in account, checks the exported record count and confirms the records are present. The original companion vault is kept unchanged.
- **Encrypted snapshot transfer:** the popup can export an encrypted JSON snapshot for backup or account/device migration. Importing into an existing extension vault requires that vault to be unlocked and merges records rather than replacing it.
- **Recovery/reset:** when an old companion vault cannot be unlocked or migrated, the popup offers **Reset this browser vault** while the vault is locked. It requires a separate destructive confirmation and deletes only the vault in the currently connected browser profile; it does not delete the LifeLink account vault or other browser profiles. Try migration or export a backup first.
- **Session safety:** migrated cookies remain encrypted in LifeLink. They are not applied to WebView2 automatically; choose **Apply saved session to active WebView2 website** and confirm the transfer explicitly.

Credentials and cookies remain encrypted in the vault. Keep exported files private even when encrypted.

## Windows desktop browser profiles

LifeLink Desktop scans supported Windows browser profile directories for bookmarks and recent history. When it finds a matching browser executable, it exposes **Open in [browser] profile** for that exact profile.

The desktop profile launcher uses an explicit user-data directory and profile folder for Chromium browsers, or an explicit profile path for Firefox-family browsers. It never silently opens a different profile if the selected profile cannot be launched.

Detected profile support includes Microsoft Edge, Google Chrome, Brave, Vivaldi, Chromium, Yandex Browser, Opera, Opera GX, Mozilla Firefox, LibreWolf, Waterfox and Floorp. A profile that can be read but whose browser executable is missing is shown as an import/discovery source, not as launchable.

## Per-website site-data synchronisation

The Browser tab now exposes site-specific **Capture cookies + site storage** and **Restore saved site data** actions. These actions operate only through the connected browser companion and the selected browser profile.

1. Install the 1.5.0 companion and open LifeLink in that same browser.
2. In the extension popup, unlock the companion vault. Enable **Site cookies** and **Site storage and autofill** permissions only when you intend to use those features.
3. Open the target website in a tab in that same browser profile. LifeLink never silently captures an unrelated tab.
4. In LifeLink → Apps → Browser, expand that website and choose **Capture cookies + site storage**. Confirm the origin and data capture.
5. To restore, leave the target origin open in that browser, expand the matching website tile and choose **Restore saved site data**. Review and confirm the cookie and localStorage write before proceeding.

Capture stores compatible cookies and bounded localStorage keys in the encrypted vault. It also records IndexedDB database names and versions, but does not copy IndexedDB object-store contents, service workers, caches or browser-internal databases. Restore writes matching, unexpired cookies and localStorage keys to the same origin in the connected browser profile, then reloads the open tab. It does not sync across unrelated profiles or silently copy secrets into another browser.

Some cookies are device-bound, partitioned, short-lived, browser-protected or server-invalidated and cannot be replayed reliably. Restoring cookies is not a guarantee that a server will accept the session. LifeLink does not bypass a site's authentication or browser security policy. Treat captured site data as sensitive authentication material, keep your LifeLink vault passphrase private and only capture/restore sites and accounts you control.

## Privacy and profile isolation

- Browser profiles remain separate. Site-specific runtime assignments choose one profile; they do not merge its cookies, credentials or history with another profile.
- Native Windows profile discovery imports bookmarks and recent history only. It does not scrape passwords, payment data or protected browser cookie stores.
- The extension bridge accepts requests only from the LifeLink Pages origin and path.
- Browser access is user-initiated and governed by the browser's own permission model. No broad site access is granted automatically.
