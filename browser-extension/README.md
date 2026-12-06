# LifeLink Browser Companion 1.3.0

LifeLink Browser Companion adds an encrypted, passphrase-gated vault to Edge/Chromium and connects it to the encrypted vault inside LifeLink.

## Install
1. Open `edge://extensions` and enable Developer mode.
2. Select **Load unpacked** and choose this `browser-extension` folder (the folder containing `manifest.json`).
3. Open the extension popup and create a vault with a strong passphrase.
4. Open LifeLink → Apps → Browser runtime. Unlock/create the LifeLink vault there too.
5. Use **Import from extension** or **Send to extension** to transfer records. Both vaults must be unlocked.

## Encrypted vault contents
- Bookmarks and history records.
- Login credentials imported from a password-manager CSV (URL, username, password, notes).
- Site cookies captured on demand for a site you specify.
- The vault uses PBKDF2-SHA256 (310,000 iterations) and AES-256-GCM. The passphrase is not persisted; the derived key exists only in the active extension service-worker session. If the worker suspends, unlock again.
- The extension stores only the encrypted snapshot in extension local storage. LifeLink stores its own encrypted snapshot locally and, when signed in, can sync the encrypted snapshot to its account storage.

## Credentials
- Import a CSV exported by a password manager using the popup's **Import credentials CSV** action.
- Select **Fill current login** on a site you control. LifeLink requests temporary site access and fills visible username/password fields only after your click. It does not submit the form.
- Saved credential records can be transferred to/from LifeLink using the Apps → Browser runtime vault controls.

## Cookies and sessions
- Select **Capture site cookies** to encrypt cookies for the current or entered site into the vault.
- Select **Restore site cookies** to write matching saved cookies into the active browser profile for that site.
- Each action asks for the optional cookies permission and site-specific host access first. Cookie restoration can restore an authenticated session for that site, so only do this on accounts and profiles you own.
- Some cookies are device-bound, partitioned, short-lived, browser-protected or server-invalidated and cannot be replayed reliably. Capturing a cookie does not guarantee a session will remain valid.
- Cookie values are never displayed in the popup credential list. The vault is locked until the passphrase is entered; service-worker suspension locks it again.

## Other browser capabilities
Bookmarks, history, tabs and downloads remain independent optional permissions. Tabs and downloads are operated on demand. Download file contents are not imported.

## Sign-in
The desktop WebView2 browser keeps its own profile. The Edge extension vault can capture and restore Edge cookies within Edge, and its encrypted records can sync with LifeLink. Cross-profile WebView2 session injection needs a desktop-side authenticated handoff; the extension does not silently copy live cookies into another browser profile.

## Permissions and privacy
The extension requests only storage at install. Bookmarks, history, tabs, downloads, cookies, scripting, activeTab and per-site access are requested only when the user chooses the relevant feature. No broad host permission is granted automatically.
