# LifeLink Browser Companion 1.3.0

LifeLink Browser Companion adds a passphrase-protected encrypted vault to Edge/Chromium and supports two-way transfer with LifeLink Desktop and the LifeLink website.

## Install
1. Open `edge://extensions` and enable Developer mode.
2. Select **Load unpacked** and choose this `browser-extension` folder (the folder containing `manifest.json`).
3. Open the extension popup and create a vault with a strong passphrase.

## Two-way LifeLink sync
The extension and LifeLink Desktop have separate browser profiles. Transfer the encrypted vault snapshot as a file:
- **Edge → LifeLink:** after completing the external sign-in and returning to the destination website in Edge, choose **Capture sign-in return for LifeLink**. Then choose **Export encrypted vault**. In LifeLink Desktop → Apps → Browser runtime, choose **Import encrypted vault file** and enter the extension vault passphrase. LifeLink merges the records into its own encrypted vault, applies compatible site cookies to the open WebView2 website, and navigates to the captured return URL (when it belongs to the same site). LifeLink lets that exact callback URL complete inside WebView2 instead of redirecting it back out to Edge.
- **LifeLink → Edge:** in LifeLink Desktop choose **Export encrypted vault file**. In the extension popup choose **Import encrypted vault**, select the file and enter its passphrase.
- Transfers are encrypted snapshots. The file contains ciphertext, not plaintext credentials or cookie values. Keep the exported file private even though it is encrypted.

## Credentials
- Import a password-manager CSV using **Import credentials CSV**. Supported columns include URL, username, password, name/title and notes.
- Select **Fill current login** on a site you control. The extension requests temporary site access and fills visible username/password fields only after your click. It does not submit the form.
- LifeLink Desktop also offers **Fill login from vault** inside its WebView2 browser. It fills matching visible login fields without submitting the form.
- Credentials are stored inside the AES-256-GCM encrypted vault. The passphrase is not persisted; the derived key remains only in the active extension service-worker session. If the worker suspends, unlock again.

## Cookies and site sessions
- **Capture site cookies** stores cookies for the selected site's domain in the encrypted vault. The extension asks for the cookies permission and that site's host access when you choose the action.
- **Restore site cookies** writes matching cookies into the current Edge profile. This can restore a website session for accounts you control.
- LifeLink Desktop can import the encrypted vault and apply matching cookie records to the active WebView2 website profile, then reload that website. It can also export cookies from the active WebView2 website into its encrypted vault for transfer back to Edge.
- This is a deliberate, user-initiated session handoff. The sign-in page opened in Edge stays in its own profile; after completing sign-in, capture the destination site's cookies, export the encrypted vault, and import it into LifeLink Desktop. LifeLink keeps the original website pane open while the external sign-in is completed.
- Some cookies are device-bound, partitioned, short-lived, browser-protected or server-invalidated and cannot be replayed reliably. Restoring cookies is not a guarantee that a server will accept the session.

## Other browser capabilities
Bookmarks, history, tabs and downloads remain independent optional permissions. Tabs and downloads are operated on demand. Download file contents are not imported.

## Security and permissions
The shared vault format uses PBKDF2-SHA256 (310,000 iterations) and AES-256-GCM. The extension stores only encrypted vault snapshots in extension local storage. LifeLink stores its own encrypted snapshot locally and, when signed in, can sync the encrypted snapshot to its account storage. Bookmarks, history, tabs, downloads, cookies, scripting, activeTab and site access are requested only when the relevant user action is selected; broad site access is not granted automatically.
