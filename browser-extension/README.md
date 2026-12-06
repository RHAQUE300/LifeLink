# LifeLink Browser Companion

The extension connects LifeLink to the active Edge/Chromium profile using separate optional permissions. Its popup uses a LifeLink-matched light/dark interface.

## Install
1. Open `edge://extensions`, enable Developer mode.
2. Choose **Load unpacked** and select this `browser-extension` folder (the folder containing `manifest.json`).
3. Open LifeLink → Apps → On this device.
4. Open the extension popup and enable only the permissions you want.
5. Use **Connect browser**, then **Sync from Edge** or **Sync to Edge**.

## Current import and sync scope
- **Bookmarks:** imports bookmark URLs, titles and folder names into the encrypted LifeLink browser vault; sync-to-Edge adds missing bookmarks.
- **History:** imports up to 5,000 recent search results into the encrypted vault; sync-to-Edge adds missing URLs to browser history.
- **Tabs:** lists, opens, updates and closes tabs on demand. Tabs are not bulk-imported into the vault.
- **Downloads:** reads download metadata and can start/cancel downloads on demand. Downloaded file contents are not imported.
- **Sign-in:** the desktop WebView2 viewer detects common sign-in URLs and password-based login forms, then opens that page in the Windows default browser so its own password manager can assist. The WebView2 website view returns to LifeLink. Login cookies and sessions are not copied back into WebView2; a site must support a normal external OAuth/native-app callback for a true session handoff.

The first release is additive and explicit. It does not automatically propagate deletions or resolve conflicting edits.

## Credentials and private data
LifeLink intentionally does not extract or sync saved passwords, cookies, session tokens, passkeys, autofill addresses, identity profiles or payment-card details. Copying these secrets into another app would create a second credential store and expose live account sessions if that store or its encryption key were compromised.

Instead, credentials remain in Edge. LifeLink opens the site in the existing profile; Edge performs autofill locally. To manage saved passwords, use `edge://wallet/passwords`. To manage personal/payment autofill, use Edge Settings → Profiles.

The extension does not request the `cookies` permission, broad host access or password-manager database access. Chromium deliberately does not expose saved passwords through the standard extension APIs. Cookie access would require additional permissions and would expose live session credentials; it is not a safe workaround.

## Permissions
Bookmarks, history, tabs and downloads are independently optional. Toggle them in the extension popup to grant or revoke access.
