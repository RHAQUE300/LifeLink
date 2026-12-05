# LifeLink Browser Runtime

The extension connects the LifeLink workspace to the active Edge or Chromium profile.

## Install in Microsoft Edge

1. Open the Extensions page in Edge.
2. Enable Developer mode.
3. Choose **Load unpacked** and select this `browser-extension` folder from the LifeLink repository.
4. Open LifeLink and go to Apps → On this device.
5. Open the LifeLink extension popup and grant the browser permissions you want to use.
6. Use **Connect browser**, then **Sync from Edge** or **Sync to Edge**.

The extension supports bookmark and history import, bookmark creation/update/removal, history addition/removal, tab listing/opening/closing and download listing/starting/cancelling. LifeLink opens sign-in pages in the existing browser profile so the browser's own password manager and active session can be used.

Passwords, cookie values, payment secrets and authentication tokens are never returned to LifeLink. They remain under the browser's control. The extension requests bookmark, history, tab and download permissions only after the user enables them from its popup.

The first release performs explicit, additive two-way transfer for bookmarks and history. It also exposes browser-native tab and download operations to LifeLink on demand. It does not automatically propagate deletions or overwrite conflicts. Review changes in the browser before removing data.
