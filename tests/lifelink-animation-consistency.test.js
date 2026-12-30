'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.resolve(__dirname, '..');
const read = relative => fs.readFileSync(path.join(root, relative), 'utf8');

const html = read('index.html');
const motion = read('lifelink-motion.css');
const developerCss = read('dev-mode.css');
const collaborationCss = read('lifelink-collaboration.css');
const extensionCss = read('lifelink-extensions.css');
const popupHtml = read('browser-extension/popup.html');
const offlineHtml = read('offline.html');
const serviceWorker = read('service-worker.js');
const desktop = read('desktop/LifeLink.Desktop/MainWindow.xaml.cs');
const desktopMotion = read('desktop/LifeLink.Desktop/LifeLinkMotion.cs');
const desktopXaml = read('desktop/LifeLink.Desktop/MainWindow.xaml');
const macShell = read('macos/LifeLinkMac/LifeLinkMac.swift');
const docs = read('docs/animation-consistency-audit.md');

const cssSources = [html, motion, developerCss, collaborationCss, extensionCss, popupHtml, offlineHtml].join('\n');

assert.match(html, /<link rel="stylesheet" href="\.\/lifelink-motion\.css" id="lifelink-motion-system">/,
  'the main application must load the shared motion stylesheet after its component styles');
assert.match(serviceWorker, /new URL\("lifelink-motion\.css", APP_BASE\)\.href/,
  'the PWA shell must precache the shared motion stylesheet');
assert.match(serviceWorker, /new URL\("lifelink-collaboration.css", APP_BASE\)\.href/,
  'the PWA shell must precache the Collaboration Mode stylesheet with the cache version bump');
assert.match(serviceWorker, /const VERSION = "v29-native-webview-dark-theme"/,
  'the PWA shell cache must be versioned for the motion-system release');

for (const [token, value] of [
  ['--ll-motion-fast', '140ms'],
  ['--ll-motion-normal', '220ms'],
  ['--ll-motion-slow', '340ms'],
  ['--ll-motion-enter', '300ms'],
  ['--ll-motion-exit', '180ms'],
  ['--ll-motion-spinner', '760ms'],
  ['--ll-motion-pulse', '1400ms'],
  ['--ll-motion-attention', '880ms'],
  ['--ll-motion-countdown', '2000ms']
]) {
  assert.match(motion, new RegExp(token + ':\\s*' + value.replace('.', '\\.') + ';'),
    'the shared motion system must define ' + token + ' as ' + value);
}
assert.match(motion, /--ll-motion-ease:\s*cubic-bezier\(\.22, 1, \.36, 1\)/,
  'the shared motion system must define one standard ease-out curve');
assert.match(motion, /--ll-motion-spring:\s*cubic-bezier\(\.18, 1\.25, \.35, 1\)/,
  'the shared motion system must define one shared spring curve');
assert.match(motion, /--ll-motion-linear:\s*linear;/, 'the shared motion system must define linear timing');
assert.match(cssSources, /transition:[^;{}]*var\(--ll-motion-(?:fast|normal|slow)\)/, 'active transitions must use shared duration tokens');
assert.match(cssSources, /animation:[^;{}]*var\(--ll-motion-(?:enter|spinner|pulse|attention|countdown)\)/, 'active keyframe animations must use shared duration tokens');
assert.match(cssSources, /transition-timing-function:\s*var\(--ll-motion-ease\)/, 'feature styles must use shared easing');
assert.match(html, /swipe\.card\.style\.transition='transform var\(--ll-motion-fast\) var\(--ll-motion-ease\)'/, 'runtime notification swipe motion must use shared tokens');
assert.match(popupHtml, /--ll-motion-fast:140ms/, 'browser companion must define the shared motion tokens locally');
assert.doesNotMatch(motion, /body:not\(\.rm\) \*,\s*body:not\(\.rm\) \*::before/,
  'normal motion must not create transitions on every DOM element');
assert.match(motion, /transition-property: transform, box-shadow, background-color,[\s\S]*?border-color, color, opacity, filter !important/,
  'interactive controls must animate only deliberate feedback properties');
assert.match(motion, /body:not\(\.rm\) #island\.dragging\s*\{\s*transition-property: none !important;/,
  'the floating island must remain immediate while being dragged');
assert.match(motion, /body:not\(\.rm\) #island:not\(\.dragging\)[\s\S]*?transition-property: opacity, transform, visibility/,
  'the floating island must use shared motion when opening/closing outside a drag');
assert.match(motion, /body:not\(\.rm\) #ai-full:not\(\.morphing\)[\s\S]*?transition-property: opacity, transform, border-radius, visibility/,
  'the AI overlay must use shared motion without interfering with its morph controller');
assert.match(motion, /body:not\(\.rm\) #af-side[\s\S]*?transition-property: width, opacity, border-right-color/,
  'the AI conversation rail must use shared motion for collapse and expansion');
assert.match(motion, /body\.rm\s*,\s*body\.rm \*,\s*body\.rm \*::before,\s*body\.rm \*::after/,
  'LifeLink reduced-motion preference must stop transitions and animations, including pseudo-elements');
assert.match(motion, /@media\s*\(prefers-reduced-motion:\s*reduce\)/,
  'the operating-system reduced-motion preference must be supported');
assert.match(motion, /body\.rm #ll-collab-root,[\s\S]*?opacity: 1 !important;[\s\S]*?transform: none !important;/,
  'LifeLink reduced motion must leave Collaboration Mode visible without its entrance keyframe');
assert.match(motion, /@media \(prefers-reduced-motion: reduce\) \{[\s\S]*?#ll-collab-root, \.ll-collab-chooser, #ll-collab-shell \{[\s\S]*?opacity: 1 !important;/,
  'OS reduced motion must leave Collaboration Mode visible without its entrance keyframe');
assert.match(motion, /html, body, \*, \*::before, \*::after\s*\{[\s\S]*?animation:\s*none\s*!important;[\s\S]*?transition:\s*none\s*!important;[\s\S]*?scroll-behavior:\s*auto\s*!important;/,
  'OS reduced motion must disable animation, transitions and smooth scrolling globally');
assert.match(html, /lifelink-disclosure-stability-v1[\s\S]*?details::details-content[\s\S]*?block-size:auto!important/,
  'all native disclosures must retain intrinsic height rather than interpolate layout height');
assert.doesNotMatch(html, /details::details-content[\s\S]{0,500}transition:[^;{}]*(?:block-size|height)/i,
  'native disclosure transitions must never animate layout height');
assert.match(html, /details::details-content\s*\{[\s\S]*?opacity:0;[\s\S]*?transform:translateY\(-4px\);[\s\S]*?content-visibility:hidden;[\s\S]*?opacity var\(--ll-motion-enter\)[\s\S]*?transform var\(--ll-motion-enter\)[\s\S]*?content-visibility var\(--ll-motion-enter\) allow-discrete/i,
  'native disclosures must fade and slide closed using the same duration and easing as opening');
assert.match(html, /details\[open\]::details-content\s*\{[\s\S]*?opacity:1;[\s\S]*?transform:translateY\(0\);[\s\S]*?content-visibility:visible;[\s\S]*?opacity var\(--ll-motion-enter\)[\s\S]*?transform var\(--ll-motion-enter\)[\s\S]*?content-visibility var\(--ll-motion-enter\) allow-discrete/i,
  'native disclosures must fade and slide open with the shared entrance timing');
assert.doesNotMatch(html, /llDetailsContentEnter/,
  'native disclosure motion must use reversible transitions rather than an opening-only keyframe');
assert.doesNotMatch(html, /details::details-content\s*\{[^}]*block-size:0!important/,
  'native disclosure bodies must never be forced to zero height by component overrides');
assert.doesNotMatch(html, /interpolate-size:\s*allow-keywords/i,
  'native disclosure height interpolation must stay disabled until browser layout is stable');
assert.doesNotMatch(motion, /::details-content[\s\S]{0,240}block-size/i,
  'the shared motion stylesheet must not reintroduce disclosure height animation');
assert.doesNotMatch(html, /var\(--ll-motion-(?:slow|normal),var\(--ll-motion-/,
  'dropdown CSS must not contain malformed nested motion-token fallbacks');
assert.match(motion, /\.browser-spinner, \.smart-break-loading i[\s\S]*?--ll-motion-spinner/,
  'busy indicators must use the shared spinner cadence');
assert.match(motion, /\.ai-live-pulse, \.ll-connector-pulse[\s\S]*?--ll-motion-pulse/,
  'ongoing status indicators must use the shared pulse cadence');


assert.match(motion, /body:not\(\.rm\) :is\(\s*button, \.btn, \.ib, \.dk, \.ll-app-drawer-tab,[\s\S]*?\):not\(:disabled\):active\s*\{\s*transform:\s*scale\(\.975\) !important;/,
  'buttons and icon controls must have a deliberate press response');
assert.match(motion, /body:not\(\.rm\) input\[type="checkbox"\]:checked[\s\S]*?animation:\s*llChoiceSelect/,
  'checkboxes and radio buttons must acknowledge selection with control-specific motion');
assert.match(motion, /body:not\(\.rm\) \.quick-link-tile\s*\{[\s\S]*?transition-property:\s*transform, box-shadow, border-color, background-color/,
  'Quick Links must animate their lift and surface feedback');
assert.match(motion, /body:not\(\.rm\) main\.in :is\([\s\S]*?\.todo-section, \.todo-event-group, \.bub-group, \.todo-event-single[\s\S]*?animation:\s*llCardArrive[\s\S]*?!important/,
  'task sections must animate on route entry without replaying on routine data refreshes');
assert.match(motion, /body:not\(\.rm\) #browser-modal\s*\{[\s\S]*?transform:\s*translateY\(9px\) scale\(\.992\)[\s\S]*?transition-property:\s*opacity, transform, visibility/,
  'the Browser workspace must use a reversible fade-and-lift modal transition');
assert.match(motion, /body:not\(\.rm\) #notification-install-slot #pwa-install-notice:not\(\[hidden\]\)\s*\{[\s\S]*?animation:\s*llInlineNoticeEnter/,
  'the embedded install notice must have its own inline entrance');
assert.match(motion, /body:not\(\.rm\) #island\.open \.ll-notification-island-list[\s\S]*?animation:\s*llNotificationEnter/,
  'notification cards must enter with an edge-specific motion');
assert.match(motion, /body:not\(\.rm\) \.ll-app-drawer-tab\.is-active > span[\s\S]*?animation:\s*llTabActivate/,
  'the active app-drawer destination must acknowledge selection');
assert.match(motion, /@keyframes llFeaturePanelEnter[\s\S]*?@keyframes llInlineNoticeEnter[\s\S]*?@keyframes llNotificationEnter[\s\S]*?@keyframes llStateAcknowledge/,
  'feature panels, inline notices, notifications and successful states must use distinct keyframes');
assert.match(motion, /body:not\(\.rm\) :is\(\.todo-task-item, \.todo-event-occurrence\)\.is-done[\s\S]*?animation:\s*llStateAcknowledge/,
  'task completion must animate the completion indicator rather than the entire row');
assert.match(motion, /body:not\(\.rm\) :is\(\.dragging, \.is-dragging, \.resizing\)\s*\{\s*transition-property:\s*none !important;/,
  'direct pointer manipulation must remain immediate');
assert.match(motion, /body\.rm,[\s\S]*?animation:\s*none !important;[\s\S]*?transition:\s*none !important;/,
  'the LifeLink reduced-motion preference must still suppress every animation and transition');

function extractKeyframes(source) {
  return [...source.matchAll(/@(?:-webkit-)?keyframes\s+([\w-]+)/g)].map(match => match[1]);
}
function extractAnimationReferences(source) {
  return [...source.matchAll(/(?:^|[;{}])\s*animation(?:-name)?\s*:\s*([\w-]+)/gm)]
    .map(match => match[1])
    .filter(name => !['none', 'initial', 'inherit', 'unset', 'revert'].includes(name));
}
const keyframes = extractKeyframes(cssSources);
const definitions = new Set(keyframes);
assert.equal(definitions.size, keyframes.length, 'all CSS keyframe names must be unique across app and companion surfaces');
const missingKeyframes = [...new Set(extractAnimationReferences(cssSources).filter(name => !definitions.has(name)))];
assert.deepEqual(missingKeyframes, [], 'every named animation referenced by the app must have a matching @keyframes definition');
const animationNames = [...new Set(extractAnimationReferences(cssSources))];
const unusedKeyframes = [...definitions].filter(name => !animationNames.includes(name));
assert.deepEqual(unusedKeyframes, [], 'every declared keyframe must be used by an actual animation');

for (const [name, source] of [
  ['Developer Mode', developerCss],
  ['Collaboration Mode', collaborationCss],
  ['Browser companion popup', popupHtml],
  ['Offline shell', offlineHtml]
]) {
  assert.match(source, /prefers-reduced-motion:\s*reduce/,
    name + ' must honour the operating-system reduced-motion preference');
}
assert.match(popupHtml, /\*::before,\*::after\{animation:none!important;transition:none!important;/,
  'the browser companion popup must disable pseudo-element motion too');
assert.match(offlineHtml, /\.btn\{transition:transform var\(--ll-motion-fast\)/,
  'the offline recovery action must use the common interaction timing');

assert.match(html, /b\.classList\.toggle\('rm',p\.motion=='reduced'\)/,
  'the LifeLink appearance preference must continue to control the reduced-motion body class');
assert.match(html, /type:'lifelink\.motionPreferences',reduced:S\?\.p\?\.motion==='reduced'/,
  'the native desktop host must receive the saved motion preference on connection');
assert.match(html, /type:'lifelink\.motionPreferences',reduced:p\.motion==='reduced'/,
  'motion preference changes must be sent to the native desktop host immediately');

assert.match(desktop, /case "lifelink\.motionPreferences":[\s\S]*?LifeLinkMotion\.SetUserReducedMotion/,
  'the Windows host must apply the LifeLink motion preference');
assert.doesNotMatch(desktop, /SystemParameters\.ClientAreaAnimation\s*\?/,
  'native overlay animations must not define independent duration/accessibility rules');
assert.match(desktop, /LifeLinkMotion\.(?:Fast|Normal|Slow|Enter|Exit)/,
  'all native overlay animation categories must use the shared motion helper');
const doubleAnimations = [...desktop.matchAll(/new DoubleAnimation\s*\{/g)];
assert.ok(doubleAnimations.length >= 8, 'the current native overlay animation set must remain covered');
for (const match of doubleAnimations) {
  const initializer = desktop.slice(match.index, Math.min(desktop.length, match.index + 420));
  assert.match(initializer, /Duration\s*=\s*(?:duration|hideDuration|slideDuration|LifeLinkMotion\.)/,
    'every WPF DoubleAnimation must use an explicit shared duration');
  assert.match(initializer, /EasingFunction\s*=\s*LifeLinkMotion\.Easing/,
    'every WPF DoubleAnimation must use the shared easing policy');
}

const bottomBarStart = desktop.indexOf('private void SetBottomBarVisible(bool visible)');
const bottomBarEnd = desktop.indexOf('private void BottomBarApps_Click', bottomBarStart);
const bottomBarMotion = desktop.slice(bottomBarStart, bottomBarEnd);
assert.ok(bottomBarMotion.includes("var transition = ++_bottomBarAnimationVersion"),
  'bottom bar transitions must have a generation token so stale hide completions cannot win');
assert.ok(bottomBarMotion.includes("var currentY = motion.Y"));
assert.ok(bottomBarMotion.includes("var currentOpacity = AppBottomBar.Opacity"));
assert.ok(bottomBarMotion.includes("motion.BeginAnimation(TranslateTransform.YProperty, null)") &&
  bottomBarMotion.includes("AppBottomBar.BeginAnimation(UIElement.OpacityProperty, null)"),
  'reversing a bottom bar transition must stop the previous animation clock');
assert.ok(bottomBarMotion.includes("From = currentY"),
  'show and hide animations must retarget from the current visible position');
assert.ok(bottomBarMotion.includes("transition != _bottomBarAnimationVersion"),
  'an old hide callback must not collapse the bar after it has been shown again');
assert.match(desktopMotion, /!SystemParameters\.ClientAreaAnimation/,
  'Windows system animation accessibility settings must disable native motion');
assert.match(desktopMotion, /SetUserReducedMotion/,
  'Windows native animation policy must accept LifeLink user preferences');
assert.match(desktopMotion, /Fast => Duration\(140\)/,
  'native fast motion must align with the web motion tokens');
assert.match(desktopMotion, /Normal => Duration\(220\)/,
  'native normal motion must align with the web motion tokens');
assert.match(desktopMotion, /Enter => Duration\(300\)/,
  'native enter motion must remain brief and consistent');
assert.match(desktopXaml, /x:Name="AppOverlayCanvas"/,
  'the native overlay surface governed by the shared motion policy must remain present');

assert.match(macShell, /WKWebView/,
  'the macOS desktop shell must continue to use the shared web workspace surface');
assert.match(docs, /macOS[\s\S]*prefers-reduced-motion/,
  'the audit documentation must record how macOS receives reduced-motion behaviour');

console.log('LifeLink animation definitions, motion tokens, reduced-motion paths, companion surfaces and native animation policy passed.');
