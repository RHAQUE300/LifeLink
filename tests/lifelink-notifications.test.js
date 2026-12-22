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
assert.match(styles, /\.ll-notif-swipe-shell\.is-revealing \.ll-notif-action,\.ll-notif-swipe-shell\.is-swiped \.ll-notif-action\{opacity:1!important;pointer-events:auto!important\}/,
  "swipe action icons must appear only during or after an active swipe.");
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
assert.match(swipe, /const reveal=dx<0\?-132:132/,
  "swipes must expose the full action area rather than leaving the icon clipped.");
assert.match(swipe, /swipe\.shell\.dataset\.swipeAction=deleteSwipe\?'delete':'read'/,
  "a swipe to the left must reveal the glasses read/unread action.");
assert.match(swipe, /event\.preventDefault\(\)/,
  "horizontal swipes must cancel browser gesture handling once the gesture is recognised.");
assert.doesNotMatch(swipe, /setPointerCapture/,
  "swiping must not capture the pointer on the card, which can steal clicks from the revealed action buttons.");
assert.match(swipe, /data-notif-action/,
  "the revealed actions must still use the delegated action handler.");
assert.match(swipe, /delete shell\.dataset\.swipeAction/,
  "closing another card must clear stale swipe state.");

console.log("Notification panel close, translucency, icon and swipe regression tests passed.");
