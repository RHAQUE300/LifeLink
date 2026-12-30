'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');

const html = fs.readFileSync('index.html', 'utf8');
const devCss = fs.readFileSync('dev-mode.css', 'utf8');
const collaborationCss = fs.readFileSync('lifelink-collaboration.css', 'utf8');
const extensionCss = fs.readFileSync('lifelink-extensions.css', 'utf8');
const motionCss = fs.readFileSync('lifelink-motion.css', 'utf8');
const popupHtml = fs.readFileSync('browser-extension/popup.html', 'utf8');
const worker = fs.readFileSync('service-worker.js', 'utf8');
const checkWorkflow = fs.readFileSync('.github/workflows/check-lifelink-js.yml', 'utf8');
const offlineHtml = fs.readFileSync('offline.html', 'utf8');
const desktopXaml = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml', 'utf8');
const desktopCode = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml.cs', 'utf8');
const nativeOverlay = fs.readFileSync('lifelink-native-overlay.js', 'utf8');
const macShell = fs.readFileSync('macos/LifeLinkMac/LifeLinkMac.swift', 'utf8');

const renderStyleMatch = html.match(/<style id="lifelink-rendering-consistency-v1">([\s\S]*?)<\/style>/);
assert.ok(renderStyleMatch, 'the shared rendering-consistency overrides must be present');
const renderCss = renderStyleMatch[1];
const rootTokens = renderCss.match(/:root\s*\{([^}]*)\}/)?.[1] || '';
const darkTokens = renderCss.match(/\[data-theme=dark\]\s*\{([^}]*)\}/)?.[1] || '';
for (const token of ['--tx:var(--ink)', '--t:var(--ink)', '--muted:var(--mut)', '--bg:#eef3fb', '--red:#c43f50']) {
  assert.ok(rootTokens.includes(token), 'light mode must define semantic token ' + token);
}
for (const token of ['--tx:var(--ink)', '--t:var(--ink)', '--muted:var(--mut)', '--bg:#000000', '--red:#ff7b88']) {
  assert.ok(darkTokens.includes(token), 'dark mode must override semantic token ' + token);
}
assert.match(html, /b\.style\.setProperty\('--bg',dk\?'#000000':B\[3\]\)/,
  'the focus workspace background token must follow the selected light palette or dark theme');

assert.match(renderCss, /@media\(max-width:760px\)[\s\S]*?grid-template-columns:repeat\(auto-fit,minmax\(min\(100%,104px\),1fr\)\)!important/,
  'Recents and Quick Links must reflow to readable auto-fit tiles on narrow screens');
assert.match(renderCss, /@media\(max-width:480px\)[\s\S]*?recent-open-strip[^}]*gap:6px/,
  'small phones must keep consistent spacing between dashboard tiles');
assert.match(html, /class="calendar-horizontal-scroll"><div class="cal">/,
  'the native calendar must use a scrollable seven-day viewport on narrow screens');
assert.match(html, /class="google-calendar-scroll"><div class="google-calendar-grid">/,
  'the Google Calendar month grid must use a scrollable seven-day viewport on narrow screens');
assert.match(renderCss, /@media\(max-width:620px\)\{\s*\.calendar-horizontal-scroll \.cal,\.google-calendar-scroll \.google-calendar-grid\{min-width:560px\}/,
  'both seven-day calendars must preserve readable minimum day-column widths on phones');
assert.match(html, /function recentlyOpenedHtml\(expanded=false\)/,
  'the responsive preview styles must continue to target the native desktop Recents UI');
assert.match(html, /name="viewport" content="width=device-width,initial-scale=1"/,
  'the main app shell must keep a device-width viewport');

function extractStyleBlocks(source) {
  return [...source.matchAll(/<style\b[^>]*>([\s\S]*?)<\/style\s*>/gi)].map(match => match[1]);
}
function assertBalancedCss(name, css) {
  let depth = 0, quote = '', escaped = false, comment = false, minDepth = 0;
  for (let i = 0; i < css.length; i++) {
    const ch = css[i], next = css[i + 1];
    if (comment) { if (ch === '*' && next === '/') { comment = false; i++; } continue; }
    if (quote) {
      if (escaped) { escaped = false; continue; }
      if (ch === '\\') { escaped = true; continue; }
      if (ch === quote) quote = '';
      continue;
    }
    if (ch === '/' && next === '*') { comment = true; i++; continue; }
    if (ch === '"' || ch === "'") { quote = ch; continue; }
    if (ch === '{') depth++;
    if (ch === '}') { depth--; minDepth = Math.min(minDepth, depth); }
  }
  assert.equal(depth, 0, name + ' CSS braces must be balanced');
  assert.ok(minDepth >= 0, name + ' CSS must not close a block before it opens');
  assert.equal(quote, '', name + ' CSS strings must be closed');
  assert.equal(comment, false, name + ' CSS comments must be closed');
}
const mainStyles = extractStyleBlocks(html);
const popupStyles = extractStyleBlocks(popupHtml);
assert.ok(mainStyles.length >= 30, 'the main workspace style blocks must remain available');
const styleIds = [...html.matchAll(/<style\b[^>]*\bid=["']([^"']+)["'][^>]*>/gi)].map(match => match[1]);
assert.equal(new Set(styleIds).size, styleIds.length, 'style element IDs must remain unique');
for (const [index, css] of mainStyles.entries()) assertBalancedCss('index.html style block ' + (index + 1), css);
for (const [index, css] of popupStyles.entries()) assertBalancedCss('browser popup style block ' + (index + 1), css);
assertBalancedCss('Developer Mode', devCss);
assertBalancedCss('Collaboration Mode', collaborationCss);
assertBalancedCss('Extension feature styles', extensionCss);
assertBalancedCss('LifeLink Motion System', motionCss);

const inlineStyles = [...html.matchAll(/\bstyle=["']([^"']*)["']/gi)].map(match => match[1]).join('\n');
const allCss = [html, popupHtml, devCss, collaborationCss, extensionCss, motionCss, inlineStyles].join('\n');
const declarationSources = [html, popupHtml, allCss].join('\n');
const declared = new Set([...declarationSources.matchAll(/--([\w-]+)\s*:/g)].map(match => match[1]));
const dynamic = new Set([...html.matchAll(/setProperty\(\s*['"]--([\w-]+)/g)].map(match => match[1]));
const unresolved = [...new Set([...allCss.matchAll(/var\(\s*--([\w-]+)([^)]*)\)/g)]
  .filter(match => !declared.has(match[1]) && !dynamic.has(match[1]) && !match[2].trim().startsWith(','))
  .map(match => match[1]))];
assert.deepEqual(unresolved, [], 'every CSS custom property must be defined, set dynamically, or have an explicit fallback');

assert.match(devCss, /@media\(max-width:900px\)/, 'Developer Mode must retain its compact/tablet layout');
assert.match(devCss, /@media\(max-width:620px\)/, 'Developer Mode must retain its phone layout');
assert.match(collaborationCss, /@media\(max-width:900px\)/, 'Collaboration Mode must collapse its side panel at tablet widths');
assert.match(collaborationCss, /@media\(max-width:620px\)/, 'Collaboration Mode must stack its workspace cards on phones');
assert.match(popupHtml, /@media\(prefers-color-scheme:dark\)/, 'the browser companion popup must retain its dark appearance');
assert.match(popupHtml, /body\{width:380px/, 'the browser companion popup must retain its supported fixed popup width');
assert.match(worker, /const VERSION = "v27-visual-consistency-audit"/,
  'the PWA shell and assets must be refreshed when the rendering layer changes');
assert.match(worker, /lifelink-native-overlay\.js/,
  'the multi-overlay coordinator must be part of the offline app shell');
assert.match(nativeOverlay, /lifelink\.nativeOverlayBounds/,
  'the shared overlay module must publish native clipping geometry');
assert.match(nativeOverlay, /style\.position !== 'fixed'/,
  'the overlay coordinator must ignore ordinary page content');
assert.match(checkWorkflow, /node tests\/lifelink-rendering-consistency\.test\.js/,
  'the rendering audit regression test must run in the JavaScript CI workflow');
assert.match(checkWorkflow, /node tests\/lifelink-macos-shell\.test\.js/,
  'the macOS shell regression test must run in the JavaScript CI workflow');
assert.match(offlineHtml, /width:min\(520px,100%\)/, 'the offline shell must keep its card within the viewport');

const panePosition = desktopCode.match(/private void PositionAppPane\(bool center\)\s*\{([\s\S]*?)\n    \}/);
assert.ok(panePosition, 'the Windows desktop app-pane layout routine must remain present');
assert.match(panePosition[1], /AppPane\.Width = Math\.Max\(520, width - left - right\)/,
  'the Windows desktop app pane must size from the available canvas width');
assert.match(panePosition[1], /AppPane\.Height = Math\.Max\(360, height - top - bottom\)/,
  'the Windows desktop app pane must size from the available canvas height');
assert.match(desktopXaml, /SizeChanged="AppOverlayCanvas_SizeChanged"/,
  'Windows desktop overlays must recalculate when the window size changes');
assert.match(macShell, /NSSize\(width: 760, height: 560\)/,
  'the macOS shell must preserve its supported minimum window size');


const visualAuditStyles = html.match(/<style id="lifelink-visual-audit-v1">([\s\S]*?)<\/style>/);
assert.ok(visualAuditStyles, 'the focused responsive AI header overrides must be present');
assert.match(visualAuditStyles[1], /@media\(max-width:620px\)[\s\S]*?#af-head[\s\S]*?display:grid/,
  'the full-screen AI header must use a bounded two-row layout on narrow screens');
assert.match(visualAuditStyles[1], /#af-head>#af-model[\s\S]*?min-width:0/,
  'the AI model selector must shrink within the available phone width');
assert.match(html, /function setIslandViewportPosition\(island,left,top\)/,
  'floating AI Island movement must be constrained to the visible viewport');
assert.match(html, /function constrainIslandToViewport\(\)/,
  'saved AI Island positions must be re-constrained after viewport changes');
assert.match(html, /classList\.contains\('google-manager-open'\)\)return/,
  'the maximised Google manager must not be moved by the floating-island drag handler');
assert.match(html, /window\.addEventListener\('resize',[\s\S]*?constrainIslandToViewport\(\)/,
  'a resized window must bring a previously positioned AI Island back into view');
for (const name of [
  'AppToolbarBackdrop','AppDockBackdrop','AppRailBackdrop','AppHomeBackdrop','AppBottomBackdrop',
  'AppDockTitle','AppDockSubtitle','AppRailTitle','AppRailSubtitle','AppHomeBrand',
  'AppDockCloseButton','AppHomeReturnButton','BottomBarAppsButton','BottomBarHideButton',
  'ToggleBottomBarEyePupil'
]) assert.match(desktopXaml, new RegExp('x:Name="' + name + '"'),
  'the native ' + name + ' visual must be directly themeable');
const themeStart = desktopCode.indexOf('private void ApplyViewerTheme(bool dark)');
const themeEnd = desktopCode.indexOf('private void UpdateNavigationButtons()', themeStart);
assert.ok(themeStart >= 0 && themeEnd > themeStart, 'the native WebView2 theme method must remain independently testable');
const viewerTheme = desktopCode.slice(themeStart, themeEnd);
for (const property of [
  'AppDockPanel.Background','AppDockBackdrop.Background','AppRailPanel.Background','AppRailBackdrop.Background',
  'AppHomeBar.Background','AppHomeBackdrop.Background','AppBottomBar.Background','AppBottomBackdrop.Background',
  'AppDockTitle.Foreground','AppRailTitle.Foreground','AppHomeBrand.Foreground','RefreshAppRail();','RefreshAppDock();'
]) assert.ok(viewerTheme.includes(property), 'native light/dark theme must update ' + property);
assert.match(viewerTheme, /Background = new SolidColorBrush\(dark[\s\S]*?Color\.FromRgb\(9, 10, 13\)/,
  'the native desktop window background must follow dark mode');
assert.match(desktopCode, /var dark = _lastViewerThemeDark == true;/,
  'runtime-generated WebView2 app and window cards must use the currently selected palette');
const railResize = desktopCode.match(/private void AppOverlayCanvas_SizeChanged\(object sender, SizeChangedEventArgs e\)\s*\{([\s\S]*?)\n    \}/);
assert.ok(railResize, 'the native overlay resize handler must remain present');
assert.match(railResize[1], /AppOverlayCanvas\.ActualHeight - 106/,
  'the Windows open-window rail must preserve its 88px top and 18px bottom spacing');

console.log('LifeLink rendering consistency, responsive AI Island, native theme, CSS integrity, and desktop layout regressions passed.');
