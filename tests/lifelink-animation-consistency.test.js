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
assert.match(serviceWorker, /const VERSION = "v17-animation-system"/,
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


assert.ok(motion.includes('--ll-motion-linear: linear;'),
  'the shared motion system must define a linear cadence for spinners and countdowns');
assert.ok(motion.includes('--ll-motion-pulse-ease: ease-in-out;'),
  'repeating status signals must use one shared pulse easing curve');
assert.ok(motion.includes('--ll-motion-stagger: 40ms;'),
  'the first stagger step must use the shared 40 ms interval');
assert.ok(motion.includes('--ll-motion-stagger-double: 80ms;'),
  'the second stagger step must use the shared 80 ms interval');
assert.ok(motion.includes('#lifelink-motion-cascade#lifelink-motion-cascade#lifelink-motion-cascade'),
  'the global motion guard must outrank embedded component styles that appear after the head stylesheet');
assert.ok(motion.includes('transition-duration: var(--ll-motion-normal) !important;') &&
  motion.includes('animation-duration: var(--ll-motion-enter) !important;'),
  'existing transitions and keyframe animations must receive shared default timing');
assert.ok(motion.includes('input, select, textarea') &&
  motion.includes('transition-duration: var(--ll-motion-fast) !important;'),
  'form controls and compact feedback must retain the shared fast duration');
assert.ok(motion.includes('#ai-full:not(.morphing)') &&
  motion.includes('transition-duration: var(--ll-motion-slow) !important;'),
  'large panels and disclosures must use the shared slow duration');
assert.ok(motion.includes('.browser-spinner, .smart-break-loading i') &&
  motion.includes('animation-duration: var(--ll-motion-spinner) !important;'),
  'all loading spinners must use the shared spinner cadence');
assert.ok(motion.includes('.ai-live-pulse, .ll-connector-pulse') &&
  motion.includes('animation-duration: var(--ll-motion-pulse) !important;'),
  'all ongoing status signals must use the shared pulse cadence');
assert.ok(motion.includes('.dismiss-reason-timer i') &&
  motion.includes('animation-duration: var(--ll-motion-countdown) !important;'),
  'countdown animation must retain the actual two-second countdown duration');
assert.doesNotMatch(motion, /transition-property:\s*all/i,
  'the global normaliser must not create transitions on elements that did not opt into motion');
assert.doesNotMatch(html, /\.animate\s*\(/,
  'the app must not introduce Web Animations API calls that bypass the shared CSS policy');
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
assert.match(motion, /#al \.ll-app-tile::details-content,[\s\S]*?transition-duration: var\(--ll-motion-slow\)/,
  'App drawer disclosure expansion must use the shared slow motion token');
assert.match(html, /details\.task-calendar-disclosure,details\.task-outcomes-disclosure[\s\S]*?transition:block-size var\(--ll-motion-slow/,
  'Task and calendar disclosure panels must use the shared slow motion token');
assert.match(motion, /\.browser-spinner, \.smart-break-loading i[\s\S]*?--ll-motion-spinner/,
  'busy indicators must use the shared spinner cadence');
assert.match(motion, /\.ai-live-pulse, \.ll-connector-pulse[\s\S]*?--ll-motion-pulse/,
  'ongoing status indicators must use the shared pulse cadence');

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
