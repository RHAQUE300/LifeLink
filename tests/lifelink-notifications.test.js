const fs = require("node:fs");
const assert = require("node:assert/strict");

const html = fs.readFileSync("index.html", "utf8");
const styles = html.slice(
  html.indexOf('<style id="lifelink-notification-swipe-fix-v2">'),
  html.indexOf("</style>", html.indexOf('<style id="lifelink-notification-swipe-fix-v2">')) + 8
);
assert.ok(styles.includes("background:var(--g)!important"),
  "notification cards must follow LifeLink's configured glass/transparency alpha.");
assert.ok(styles.includes("blur(var(--bl,18px))"),
  "notification cards must follow LifeLink's configured glass blur.");
assert.match(styles, /\.ll-notif-swipe-delete,\.ll-notif-swipe-read\{background:rgba\(120,130,150,\.13\)!important\}/,
  "both swipe action wells must use a neutral, non-blue background.");
assert.match(styles, /\.ll-notif-action\{opacity:0!important;pointer-events:none!important/,
  "swipe action icons must be completely hidden before a swipe.");
assert.match(styles, /\.ll-notif-swipe-shell\.is-revealing \.ll-notif-action\{opacity:1!important;pointer-events:none!important\}/,
  "swipe action icons must be visible only while actively swiping and must not require a second click.");
assert.match(styles, /\.ll-notification-island-list \.ll-notif-type\{display:inline-flex/,
  "notification island cards must use the compact pill-style category label.");
assert.doesNotMatch(styles, /background:#fff!important/,
  "notification cards must not be forced to opaque white.");
assert.doesNotMatch(html, /lifelink-notification-opaque-swipe-fix/,
  "the previous opaque override must be removed.");

const cardStart = html.indexOf("function notificationCard(n)");
const cardEnd = html.indexOf("function notificationIsSystem", cardStart);
assert.ok(cardStart >= 0 && cardEnd > cardStart, "notificationCard must exist.");
const card = html.slice(cardStart, cardEnd);
assert.match(card, /data-notif-action="delete"/, "the delete action must remain in the card markup.");
assert.match(card, /M3 6h18/, "the delete action must retain its bin SVG.");
assert.match(card, /data-notif-action="read"/, "the read/unread action must remain in the card markup.");
assert.match(card, /<circle cx="6" cy="12" r="3"\/><circle cx="18" cy="12" r="3"\/>/,
  "the read/unread swipe action must use the requested glasses icon.");
assert.match(card, /<svg viewBox="0 0 24 24"/, "swipe actions must retain their SVG icons.");

const openStart = html.indexOf("function openIsland(mode){");
const openEnd = html.indexOf("function refreshIsland()", openStart);
assert.ok(openStart >= 0 && openEnd > openStart, "openIsland must exist.");
const openIsland = html.slice(openStart, openEnd);
assert.match(openIsland, /if\(closeButton\)closeButton\.style\.display='inline-block'/,
  "the notifications panel close button must stay visible when useful notifications exist.");
assert.doesNotMatch(openIsland, /islandMode==='notifications'[^;]*return/,
  "a useful notification must not prevent switching away from the panel.");

const closeStart = html.indexOf("function closeIsland(force=false){");
const closeEnd = html.indexOf("function dismissNotif", closeStart);
assert.ok(closeStart >= 0 && closeEnd > closeStart, "closeIsland must exist.");
const closeIsland = html.slice(closeStart, closeEnd);
assert.doesNotMatch(closeIsland, /islandMode==='notifications'[^;]*return/,
  "a useful notification must not block closing the panel.");

const swipeStart = html.indexOf("let notificationSwipe=null;");
const swipeEnd = html.indexOf("let lifeLinkLastOutcomeSoundAt", swipeStart);
assert.ok(swipeStart >= 0 && swipeEnd > swipeStart, "notification pointer gesture handlers must exist.");
const swipe = html.slice(swipeStart, swipeEnd);
for (const eventName of ["pointerdown", "pointermove", "pointerup", "pointercancel"]) {
  assert.ok(swipe.includes("addEventListener('" + eventName + "'"),
    "notification swipe handling must include " + eventName + ".");
}
assert.match(swipe, /const deleteSwipe=dx>0/,
  "a swipe to the right must reveal the delete action.");
assert.match(swipe, /swipe\.shell\.classList\.add\('is-revealing'\)/,
  "action icons must appear as the card is actively swiped.");
assert.match(swipe, /applyNotificationSwipeAction\(deleteSwipe\?'delete':'read',swipe\.id\)/,
  "releasing a completed swipe must immediately perform delete or read/unread without a second click.");
assert.doesNotMatch(swipe, /swipe\.shell\.classList\.add\('is-swiped'\)/,
  "completed swipes must not leave action buttons visible or overlapping the next card.");
assert.match(swipe, /swipe\.shell\.classList\.remove\('is-swiped','is-revealing'\)/,
  "the swipe action wells must be hidden immediately after the gesture ends.");
assert.match(swipe, /event\.preventDefault\(\)/,
  "horizontal swipes must cancel browser gesture handling once the gesture is recognised.");
assert.doesNotMatch(swipe, /setPointerCapture/,
  "swiping must not capture the pointer on the card, which can steal clicks from the revealed action buttons.");
assert.match(swipe, /applyNotificationSwipeAction/,
  "the swipe gesture must dispatch its action directly.");
assert.match(swipe, /delete swipe\.shell\.dataset\.swipeAction/,
  "closing another card must clear stale swipe state.");


const gmailOpenStart = html.indexOf("function openGmailNotificationInMyApps(messageId)");
const gmailOpenEnd = html.indexOf("function appShelfRecords()", gmailOpenStart);
assert.ok(gmailOpenStart >= 0 && gmailOpenEnd > gmailOpenStart,
  "Gmail notifications must resolve the Gmail tile from My Apps.");
const gmailOpen = html.slice(gmailOpenStart, gmailOpenEnd);
assert.match(gmailOpen, /appShelfRecords\(\)\.find\(item=>String\(item\.id\)\.toLowerCase\(\)==='google:gmail'/,
  "Gmail notifications must target the configured Gmail My Apps tile.");
assert.match(gmailOpen, /openBrowser\(url,\{\.\.\.app,url\}\)/,
  "Gmail notifications must open through the My Apps tile destination.");
assert.doesNotMatch(gmailOpen, /openGoogleService/,
  "Gmail notifications must not open the rebuilt Gmail interface.");
assert.match(html, /gmailto:\(\)=>openGmailNotificationInMyApps\(i\)/,
  "the notification Open action must route Gmail messages through My Apps.");
assert.match(html, /if\(String\(i\)==='google:gmail'\)openGmailNotificationInMyApps\(\)/,
  "the Gmail My Apps tile must use its real website destination rather than the rebuilt interface.");
assert.match(html, /async function openGoogleService\(serviceId\)\{\s*if\(serviceId==='gmail'\)\{?openGmailNotificationInMyApps\(\)/,
  "every Gmail service entry point must route to the My Apps tile, bypassing the rebuilt Gmail interface.");

const fingerprintStart = html.indexOf("function notificationTextFingerprint(n)");
const fingerprintEnd = html.indexOf("function notificationStableKey", fingerprintStart);
assert.ok(fingerprintStart >= 0 && fingerprintEnd > fingerprintStart, "notification fingerprint must exist.");
const fingerprint = html.slice(fingerprintStart, fingerprintEnd);
assert.match(fingerprint, /notificationProvider\(n\)/, "equivalent notifications from different providers must share a normalised source family.");
assert.match(fingerprint, /normalize\('NFKC'\)/, "notification text fingerprints must normalise Unicode variants.");

const calendarStart = html.indexOf("function calendarNotificationCompilationKey(");
const calendarEnd = html.indexOf("function notificationCompilationKey", calendarStart);
const calendar = html.slice(calendarStart, calendarEnd);
assert.match(calendar, /cleanTime='all-day'/, "all-day calendar events must have a stable compilation identity.");

const senderStart = html.indexOf("function notificationSender(n)");
const senderEnd = html.indexOf("function notificationEventType", senderStart);
const sender = html.slice(senderStart, senderEnd);
assert.match(sender, /match\?match\[0\]/, "learned sender rules must key on the extracted email address when available.");
assert.match(html, /notificationProvider\(n\),notificationSender\(n\),notificationEventType\(n\)/,
  "learned rules must use a stable provider identity rather than merged display labels.");

assert.match(html, /notificationTombstones\[key\]=Date\.now\(\)\+45\*86400000/,
  "Dismiss All must tombstone notification identities to prevent them immediately reappearing.");
assert.match(html, /recordNotificationFeedback\(n,'dismiss'\)/,
  "Dismiss All must train notification filtering preferences.");

assert.match(html, /function alertUsefulNotification\(n\)\{if\(!n\|\|n\.alertedAsUseful\|\|!notificationIsUseful\(n\)\)return;/,
  "the floating notification alert must respect the final Useful filter, including learned rules.");


assert.match(html, /function lifeLinkDetachWebNotification\(message\)/,
  "closing a WebView2 pane must detach its notification callback without deleting its LifeLink history card.");
assert.match(html, /notification\.webViewNotificationId='';[\s\S]*?notification\.webViewPaneId='';/,
  "detached website notification cards must retain their saved page URL but stop targeting a disposed native pane.");
assert.match(html, /message\.type==='lifelink\.webNotificationDetached'[\s\S]*?lifeLinkDetachWebNotification\(message\)/,
  "native pane disposal must preserve the notification in LifeLink while removing the stale native callback identity.");
assert.match(html, /function lifeLinkReceiveWebNotification\(message\)/,
  "native WebView2 notifications must be converted into LifeLink notification records.");
assert.match(html, /type:'Websites',connector:host,notificationType:title/,
  "website alerts must retain their source website and original notification title.");
assert.match(html, /webViewNotificationId:id/,
  "website notification records must retain the native callback identity.");
assert.match(html, /pushLifeLinkNotification\(notification,'webview:'\+id\)/,
  "each native notification event must receive a unique LifeLink identity so re-used website tags do not suppress future alerts.");
assert.match(html, /if\(!notificationIsSystem\(n\)&&n\.webViewNotification!==true\)setTimeout\(\(\)=>classifyNotificationsWithAI\(\)/,
  "raw website notification contents must not be sent to the AI classifier automatically.");
assert.match(html, /notificationIsUseful\(n\)\|\|n\.webViewNotification===true/,
  "website notifications must appear in the LifeLink notification island without AI classification.");
assert.match(html, /type:'lifelink\.webNotificationAction'[\s\S]*?action:'close'/,
  "dismissing a website notification must close its native WebView2 notification.");
assert.match(html, /action:'click'\}\)\)return/,
  "opening a website notification must activate its original WebView2 pane rather than opening a duplicate browser.");
assert.match(html, /\['All','Tasks','Messages','Websites','Education','Files','Calendar'\]/,
  "website notifications must have their own Activity filter.");
assert.match(html, /function showDesktopNotification\(notification\)\{\s*if\(lifeLinkDesktopHostReady\)return;/,
  "LifeLink Desktop must not create duplicate OS popups for notifications already in its own UI.");

console.log("Notification panel, duplicate suppression, learned filtering, Gmail routing and swipe regression tests passed.");
