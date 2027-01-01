'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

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

function extractStyleBlocks(source, name) {
  // Walk actual HTML raw-text elements. A regex over the whole document also
  // sees "<style>" strings inside JavaScript templates and can mistake nested,
  // malformed style markup for a real element.
  const lower = source.toLowerCase();
  const blocks = [];
  let cursor = 0;
  while (cursor < source.length) {
    const styleStart = lower.indexOf('<style', cursor);
    const scriptStart = lower.indexOf('<script', cursor);
    const commentStart = lower.indexOf('<!--', cursor);
    const candidates = [styleStart, scriptStart, commentStart].filter(index => index >= 0);
    if (!candidates.length) break;
    const next = Math.min(...candidates);
    if (next === commentStart) {
      const commentEnd = lower.indexOf('-->', next + 4);
      assert.ok(commentEnd >= 0, name + ' HTML comments must be closed');
      cursor = commentEnd + 3;
      continue;
    }
    if (next === scriptStart) {
      const scriptOpenEnd = source.indexOf('>', next);
      assert.ok(scriptOpenEnd >= 0, name + ' script opening tags must be closed');
      const scriptClose = lower.indexOf('</script', scriptOpenEnd + 1);
      assert.ok(scriptClose >= 0, name + ' script elements must be closed');
      const scriptCloseEnd = source.indexOf('>', scriptClose);
      assert.ok(scriptCloseEnd >= 0, name + ' script closing tags must be complete');
      cursor = scriptCloseEnd + 1;
      continue;
    }
    const tagEnd = source.indexOf('>', next);
    assert.ok(tagEnd >= 0, name + ' style opening tags must be closed');
    const close = lower.indexOf('</style', tagEnd + 1);
    assert.ok(close >= 0, name + ' style elements must be closed');
    const closeEnd = source.indexOf('>', close);
    assert.ok(closeEnd >= 0, name + ' style closing tags must be complete');
    const css = source.slice(tagEnd + 1, close);
    assert.equal(css.toLowerCase().includes('<style'), false,
      name + ' style elements must not contain nested style markup');
    const tag = source.slice(next, tagEnd + 1);
    const id = tag.match(/\bid=["']([^"']+)["']/i)?.[1] || null;
    blocks.push({ id, css });
    cursor = closeEnd + 1;
  }
  return blocks;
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
const mainStyles = extractStyleBlocks(html, 'index.html');
const popupStyles = extractStyleBlocks(popupHtml, 'browser-extension/popup.html');
assert.ok(mainStyles.length >= 30, 'the main workspace style blocks must remain available');
const styleIds = mainStyles.map(block => block.id).filter(Boolean);
assert.equal(new Set(styleIds).size, styleIds.length, 'actual style element IDs must remain unique');
for (const [index, block] of mainStyles.entries()) assertBalancedCss('index.html style block ' + (index + 1), block.css);
for (const [index, block] of popupStyles.entries()) assertBalancedCss('browser popup style block ' + (index + 1), block.css);

const resourceIndexStyle = mainStyles.find(block => block.id === 'lifelink-resource-index-ui-v1');
assert.ok(resourceIndexStyle, 'Resource Index styles must be a real, separately closed style element');
assert.match(resourceIndexStyle.css, /\.ll-resource-index-card\s*\{[^}]*display:\s*grid/,
  'Resource Index cards must receive their intended grid layout rather than losing it inside a malformed style block');
const aiSidebarFitStyle = mainStyles.find(block => block.id === 'lifelink-ai-sidebar-fit-v1');
assert.ok(aiSidebarFitStyle, 'the narrow-screen AI history rail fit correction must be present');
assert.match(aiSidebarFitStyle.css, /@media\s*\(max-width:\s*760px\)[\s\S]*?#af-side \.af-side-h,\s*#af-list\s*\{\s*min-width:\s*0/,
  'the AI history rail heading and list must be allowed to shrink below their desktop minimum on phones');
assert.match(html, /#island\.google-manager-open\{inset:40px!important/,
  'the expanded Google account manager must keep its full-panel inset even when the floating Island has saved inline coordinates');
assert.match(html, /@media\(max-width:560px\)\{#island\.google-manager-open\{inset:12px!important/,
  'the expanded Google account manager must retain its compact phone inset');

const islandClampMatch = html.match(/function clampLifeLinkIslandPosition\([\s\S]*?\n\}/);
assert.ok(islandClampMatch, 'the floating Island must have a viewport-clamping helper');
const clampIsland = vm.runInNewContext('(' + islandClampMatch[0] + ')');
const floatingIsland = {
  classList: { contains: () => false },
  style: { left: '-900px', top: '9999px', right: 'auto' },
  offsetWidth: 296,
  offsetHeight: 500,
  getBoundingClientRect: () => ({ left: -900, top: 9999, width: 296, height: 500 })
};
assert.equal(clampIsland(floatingIsland, 320, 600), true, 'saved Island coordinates must be clamped to a phone viewport');
assert.equal(floatingIsland.style.left, '12px');
assert.equal(floatingIsland.style.top, '88px');
const expandedManager = {
  classList: { contains: name => name === 'google-manager-open' },
  style: { left: '220px', top: '180px', right: 'auto' },
  offsetWidth: 90,
  offsetHeight: 90,
  getBoundingClientRect: () => ({ left: 220, top: 180, width: 90, height: 90 })
};
assert.equal(clampIsland(expandedManager, 320, 600), false,
  'the expanded Google manager must keep its inset-based full-panel layout rather than being dragged/clamped as a floating card');
assert.match(html, /window\.addEventListener\('resize',\(\)=>clampLifeLinkIslandPosition\(isl\)\)/,
  'a resized desktop or WebView2 viewport must re-clamp a saved floating Island position');
assert.match(html, /isl\.style\.right='auto';[\s\S]*?clampLifeLinkIslandPosition\(isl\)/,
  'pointer dragging must clamp the Island before persisting its position');
assert.match(html, /isl\.classList\.contains\('google-manager-open'\)/,
  'the expanded Google account manager must not enter the draggable floating-card mode');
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
const collaborationHeadRule = collaborationCss.match(/\.ll-collab-head\{([^}]*)\}/)?.[1] || '';
for (const declaration of ['position:relative','top:auto','left:auto','right:auto','bottom:auto','transform:none','width:100%','max-width:none','z-index:auto','border-radius:0']) {
  assert.ok(collaborationHeadRule.replace(/\s/g,'').includes(declaration),
    'Collaboration Mode header must reset the global fixed navigation rule: missing ' + declaration);
}
assert.match(html, /lifelink-collaboration\.css\?v=1\.0\.1/,
  'updated lazy-loaded Collaboration Mode CSS must use a fresh cache key');
assert.ok(collaborationCss.includes('.ll-collab-head>div:first-child{flex:1 1 auto;min-width:0}'),
  'long Collaboration Space names must be allowed to shrink within the header');
assert.ok(collaborationCss.includes('.ll-collab-head h1{font-size:22px;margin:4px 0;min-width:0;overflow-wrap:anywhere}'),
  'long unbroken room names must wrap instead of pushing actions off-screen');
assert.ok(collaborationCss.includes('.ll-collab-head-actions{flex:0 0 auto;min-width:0}'),
  'header actions must retain their own layout space beside long room names');
assert.ok(html.includes('top:80px;right:24px;width:400px;max-height:min(82vh,calc(100vh - 96px));z-index:50;'),
  'the AI Island must cap its height to the viewport remaining below its fixed top offset');
assert.match(popupHtml, /@media\(prefers-color-scheme:dark\)/, 'the browser companion popup must retain its dark appearance');
assert.match(popupHtml, /body\{width:380px/, 'the browser companion popup must retain its supported fixed popup width');
const cacheVersion = worker.match(/const VERSION = "([^"]+)"/)?.[1] || "";
assert.match(cacheVersion, /^v\d+-[a-z0-9-]+$/,
  'the PWA shell must use an explicit versioned cache key.');
assert.notEqual(cacheVersion, "v34-bubble-workspace-refresh",
  'the PWA shell and assets must be refreshed beyond the pre-rendering cache version.');
assert.match(worker, /lifelink-native-overlay\.js/,
  'the multi-overlay coordinator must be part of the offline app shell');
assert.match(nativeOverlay, /lifelink\.nativeOverlayBounds/,
  'the shared overlay module must publish native clipping geometry');
assert.match(nativeOverlay, /doc\.querySelectorAll\('body \*'\)/,
  'the overlay coordinator must inspect nested popup and Island surfaces throughout the document');
assert.match(nativeOverlay, /style\.position === 'absolute'[\s\S]*?zIndex >= 10/,
  'nested positioned popup menus must be included even when they are not fixed body children');
assert.match(nativeOverlay, /\[role="alertdialog"\][\s\S]*?\[data-overlay\]/,
  'semantic prompts and custom popup surfaces must be included in native clipping');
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
assert.match(desktopCode, /private const double AppWorkspaceTopInset = 88d;[\s\S]*?private const double AppWorkspaceBottomInset = 18d;/,
  'WebView2 app pane and rail must share named top/bottom layout insets');
const overlaySize = desktopCode.match(/private void AppOverlayCanvas_SizeChanged\([^)]*\)\s*\{([\s\S]*?)\n    \}/);
assert.ok(overlaySize, 'the Windows desktop overlay resize handler must remain present');
assert.match(overlaySize[1], /AppOverlayCanvas\.ActualHeight - AppWorkspaceTopInset - AppWorkspaceBottomInset/,
  'the Open Windows rail must stop at the same bottom inset as the app pane instead of overflowing the canvas');
assert.match(panePosition[1], /const double top = AppWorkspaceTopInset;[\s\S]*?const double bottom = AppWorkspaceBottomInset;/,
  'the pane must use the same insets that constrain the rail');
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
assert.ok(html.includes('function clampLifeLinkIslandPosition(island,viewportWidth=innerWidth,viewportHeight=innerHeight)'),
  'floating AI Island positions must be clamped to the visible viewport');
assert.ok(html.includes("classList?.contains('google-manager-open'))return false;"),
  'the expanded Google manager must remain fixed rather than being dragged as a floating Island');
assert.ok(html.includes("window.addEventListener('resize',()=>clampLifeLinkIslandPosition(isl));"),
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
assert.ok(viewerTheme.includes('var workspaceSurface = new SolidColorBrush(dark ? Color.FromRgb(13, 14, 18) : Colors.White);'),
  'existing WebView2 workspace panes must switch away from white backing surfaces in dark mode');
assert.ok(viewerTheme.includes('foreach (var splitter in BrowserWorkspaceGrid.Children.OfType<GridSplitter>())'),
  'existing workspace splitters must refresh their palette when the theme changes');
assert.ok(desktopCode.includes('Background = new SolidColorBrush(_lastViewerThemeDark == true ? Color.FromRgb(55, 62, 74) : Color.FromRgb(205, 216, 232))'),
  'newly created workspace splitters must use a dark-appropriate divider surface');
assert.ok(desktopCode.includes('var historySurface = new SolidColorBrush(dark ? Color.FromRgb(15, 23, 42) : Color.FromRgb(247, 249, 253));') &&
  desktopCode.includes('var historyCard = new SolidColorBrush(dark ? Color.FromRgb(27, 39, 59) : Colors.White);'),
  'the browsing-history window and its cards must follow the selected native theme');
assert.ok(desktopCode.includes('var dialogSurface = new SolidColorBrush(dark ? Color.FromRgb(24, 27, 34) : Color.FromRgb(247, 249, 253));') &&
  desktopCode.includes('var inputSurface = new SolidColorBrush(dark ? Color.FromRgb(37, 41, 49) : Colors.White);'),
  'the Browser Vault passphrase dialog and password fields must follow the selected native theme');
assert.match(desktopCode, /var dark = _lastViewerThemeDark == true;/,
  'runtime-generated WebView2 app and window cards must use the currently selected palette');
const railResize = desktopCode.match(/private void AppOverlayCanvas_SizeChanged\(object sender, SizeChangedEventArgs e\)\s*\{([\s\S]*?)\n    \}/);
assert.ok(railResize, 'the native overlay resize handler must remain present');
assert.match(railResize[1], /AppOverlayCanvas\.ActualHeight - AppWorkspaceTopInset - AppWorkspaceBottomInset/,
  'the Windows open-window rail must use the shared top and bottom workspace insets');

assert.match(html, /justify-content:space-between;margin-bottom:8px;gap:6px;flex-wrap:wrap[\s\S]*?white-space:nowrap;flex:0 0 auto/,
  'the compact AI Island header must wrap its action group instead of splitting New chat/Open full chat labels across lines');
const sharedIslandStart = html.indexOf('<style id="lifelink-shared-island-webview2-surface-v1">');
const sharedIslandEnd = html.indexOf('</style>', sharedIslandStart);
assert.ok(sharedIslandStart >= 0 && sharedIslandEnd > sharedIslandStart,
  'all top-bar Island modes must continue using the shared structural Island shell');
const sharedIslandCss = html.slice(sharedIslandStart, sharedIslandEnd);
assert.ok(sharedIslandCss.includes('min-width:0') && sharedIslandCss.includes('min-height:0') &&
  sharedIslandCss.includes('overscroll-behavior:contain') && sharedIslandCss.includes('overflow:auto'),
  'the shared Island body must remain shrinkable and independently scrollable');
const nativePopupStart = html.indexOf('<style id="lifelink-native-host-popup-surfaces-v4">');
const nativePopupEnd = html.indexOf('</style>', nativePopupStart);
assert.ok(nativePopupStart >= 0 && nativePopupEnd > nativePopupStart,
  'native popup transparency must be defined by the component-specific surface stylesheet');
const nativeSurfaceCss = html.slice(nativePopupStart, nativePopupEnd);
assert.doesNotMatch(html, /--ll-theme-(?:primary|secondary|tertiary)(?:-rgb)?/,
  'native popup materials must not introduce accent-palette colours into popup surfaces');
assert.ok(nativeSurfaceCss.includes('background:rgba(255,255,255,.10)!important') &&
  nativeSurfaceCss.includes('border-color:rgba(255,255,255,.48)!important'),
  'every light native popup must use the same low-opacity neutral glass so the exact workspace colour beneath remains dominant');
assert.ok(nativeSurfaceCss.includes('background:rgba(12,14,20,.16)!important') &&
  nativeSurfaceCss.includes('border-color:rgba(255,255,255,.16)!important'),
  'every dark native popup must use the same neutral glass while preserving the underlying workspace colour');
assert.ok(nativeSurfaceCss.includes('box-shadow:0 16px 44px rgba(25,38,68,.18),inset 0 1px 0 rgba(255,255,255,.22)!important') &&
  nativeSurfaceCss.includes('box-shadow:0 18px 50px rgba(0,0,0,.40),inset 0 1px 0 rgba(255,255,255,.08)!important'),
  'popup separation must come from consistent elevation and edge definition, not a different fill colour');
for (const selector of ['#modal-card','#island','#island-header','#island-body','#toast','#browser-modal','#ai-full','#pwa-install-notice','.dismiss-reason-picker','.smart-break-panel','.ll-vault-dialog','.focus-workspace-overlay','.task-bubble-switcher','.task-bubble-more-menu','.modal-card','.popup-card','.popover-panel','.dropdown-menu','.context-menu','.modal','.modal-dialog','.popup','.popup-panel','.prompt','.prompt-dialog','.popover','.dialog','.dialog-panel','.menu-panel','.command-menu','.quick-menu','.tooltip-popup','.notification-popup']) {
  assert.ok(nativeSurfaceCss.includes('body.lifelink-native-host ' + selector + '{'),
    'native glass material must be explicitly tailored for ' + selector);
  assert.ok(nativeSurfaceCss.includes('html[data-theme="dark"] body.lifelink-native-host ' + selector + '{'),
    'dark native glass material must be explicitly tailored for ' + selector);
}
for (const selector of ['[role="dialog"]','[role="alertdialog"]','[role="menu"]','[role="listbox"]','[aria-modal="true"]','[popover]','dialog[open]','[data-popup]']) {
  assert.ok(nativeSurfaceCss.includes('body.lifelink-native-host ' + selector + '{'),
    'every semantic popup type must receive the shared neutral glass material: ' + selector);
  assert.ok(nativeSurfaceCss.includes('html[data-theme="dark"] body.lifelink-native-host ' + selector + '{'),
    'every semantic popup type must receive the shared dark neutral glass material: ' + selector);
}
assert.ok(!nativeSurfaceCss.includes('body.lifelink-native-host #modal-card,') &&
  !nativeSurfaceCss.includes('body.lifelink-native-host .popup-card,'),
  'native popup materials must not group unrelated components into one visual rule');
assert.ok(!html.includes('.task-bubble-switcher,.task-bubble-more-menu,.modal-card,.popup-card,') &&
  !html.includes('[role="dialog"],[role="menu"],[popover]{'),
  'unrelated popup components must not share a blanket background rule');
assert.ok(!html.includes('#modal-card,#island,#toast,#browser-modal,#ai-full,#pwa-install-notice,'),
  'different popup types must not inherit one shared blur material');
for (const selector of ['#island-header','#island-body','#ai-full','#toast']) {
  assert.ok(nativeSurfaceCss.includes('body.lifelink-native-host ' + selector +
    '{-webkit-backdrop-filter:none!important;backdrop-filter:none!important;' +
    (selector === '#island' ? 'isolation:auto!important;' : '') +
    'background:rgba(255,255,255,.10)!important;border-color:rgba(255,255,255,.48)!important;'),
    selector + ' must use the same neutral glass fill as every other native popup');
}
assert.ok(!nativeSurfaceCss.includes('backdrop-filter:blur(') &&
  nativeSurfaceCss.includes('backdrop-filter:none!important'),
  'native popup panels must rely on the WPF backdrop blur rather than trying to sample another composition surface');
assert.match(html, /lifeLinkDesktopHostReady=true;[\s\S]*?document\.body\.classList\.add\('lifelink-native-host'\)/,
  'native component-specific materials must activate after the desktop host handshake');
assert.match(html, /window\.__LIFELINK_NATIVE_MAC__===true\|\|typeof window\.chrome\?\.webview\?\.postMessage==='function'\)document\.body\.classList\.add\('lifelink-native-host'\)/,
  'the WebView2 and native Mac hosts must receive their component-specific surface styling');
assert.match(html, /function openIsland\(mode\)[\s\S]*?isl\.classList\.add\('open'\)/,
  'AI, notifications, settings, account and Google panels must continue to share the same Island shell');


const microsoftWorkspace = fs.readFileSync('lifelink-microsoft-workspace.js', 'utf8');
assert.doesNotMatch(html,/AI suggestions are previewed before applying|Only app names, categories and short descriptions are shared; app URLs, credentials and connected account contents are excluded|Events sync directly with your primary Google Calendar|Connect Google in Settings to sync your calendar|Syncs with Notes tab|The crawler must index public pages before searches can return results|Review and edit the suggested checklist before adding it to Page Progress|When enabled, LifeLink finishes the linked task only after every checklist step is ticked and you reach the bottom|Events sync directly with your primary Google Calendar|password recovery is not enabled in this website preview/,
  'the main app must not render muted explanatory copy in Apps, Search, sync or Page Engine');
assert.doesNotMatch(microsoftWorkspace,/Connect an active Microsoft 365 account to use Contacts and OneNote|Choose Contacts or OneNote to manage information in this Microsoft account|Changes are written directly to the selected Microsoft account\. LifeLink does not create a second, unsynchronised copy|Replace content edits the page body as plain text/,
  'Microsoft workspace surfaces must not render muted helper explanations');
assert.ok(microsoftWorkspace.includes('Replace as plain text') && microsoftWorkspace.includes('No contacts found in this Microsoft account.'),
  'Microsoft workspace actions and concise empty states must remain');
assert.ok(html.includes('id="ll-vault-dialog-error"') && html.includes('id="lifelink-desktop-update-status"') &&
  html.includes('Loading Google accounts…'),
  'removing helper paragraphs must preserve actionable errors, connection states and status feedback');

console.log('LifeLink rendering consistency, responsive AI Island, native theme, CSS integrity, and desktop layout regressions passed.');
