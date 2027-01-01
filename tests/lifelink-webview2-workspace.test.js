const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const vm = require('node:vm');

const root = path.resolve(__dirname, '..');
const xaml = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/MainWindow.xaml'), 'utf8');
const host = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/MainWindow.xaml.cs'), 'utf8');
const app = fs.readFileSync(path.join(root, 'index.html'), 'utf8');
const readme = fs.readFileSync(path.join(root, 'desktop/README.md'), 'utf8');
const nativeOverlay = fs.readFileSync(path.join(root, 'lifelink-native-overlay.js'), 'utf8');

assert.match(host, /LifeLinkView\.DefaultBackgroundColor = System\.Drawing\.Color\.FromArgb\(0, 0, 0, 0\);/,
  'the LifeLink shell must expose alpha only for its clipped native popup composition layer');
assert.match(host, /AppPane\.Effect = new BlurEffect[\s\S]*?Radius = 18[\s\S]*?KernelType = KernelType\.Gaussian/,
  'native popup surfaces must blur the independent WebView2 workspace behind the clipped transparent shell');
assert.match(host, /void ClearOverlay\(\)[\s\S]*?AppPane\.Effect = null;/,
  'the native backdrop blur must be removed when the final popup closes');
assert.match(host, /document\.documentElement\.classList\.add\('lifelink-native-overlay-active'\)/,
  'native transparency must activate only after the desktop confirms an underlying workspace overlay is visible');
assert.match(host, /document\.documentElement\.classList\.remove\('lifelink-native-overlay-active'\)/,
  'native transparency must be disabled as soon as the overlay host is hidden or the final popup closes');
assert.match(app, /html\.lifelink-native-overlay-active body\{[\s\S]*?background:transparent!important/,
  'the shell page must become transparent only during native overlay composition');
const popupBackdropStart = app.indexOf('<style id="lifelink-native-popup-backdrop-v1">');
const popupBackdropEnd = app.indexOf('</style>', popupBackdropStart);
assert.ok(popupBackdropStart >= 0 && popupBackdropEnd > popupBackdropStart,
  'the app must retain a distinct backdrop/scrim material for modal transitions');
const popupBackdrop = app.slice(popupBackdropStart, popupBackdropEnd);
for (const selector of ['#modal-backdrop','.smart-break-backdrop','.ll-vault-dialog-backdrop']) {
  assert.ok(popupBackdrop.includes(selector), 'modal backdrop treatment must cover ' + selector);
}
assert.ok(popupBackdrop.includes('background:rgba(32,46,76,.30)') &&
  popupBackdrop.includes('backdrop-filter:blur(16px) saturate(1.25)'),
  'modal scrims must retain their separate dimming and backdrop blur');
const nativeSurfaceStart = app.indexOf('<style id="lifelink-native-host-popup-surfaces-v4">');
const nativeSurfaceEnd = app.indexOf('</style>', nativeSurfaceStart);
assert.ok(nativeSurfaceStart >= 0 && nativeSurfaceEnd > nativeSurfaceStart,
  'native popup surfaces must use the component-specific material contract');
const nativeSurface = app.slice(nativeSurfaceStart, nativeSurfaceEnd);
assert.ok(nativeSurface.includes('background:rgba(255,255,255,.10)!important') &&
  nativeSurface.includes('background:rgba(12,14,20,.16)!important'),
  'native WebView2 popups must reveal the actual workspace colour beneath one shared neutral glass material');
assert.doesNotMatch(nativeSurface, /--ll-theme-(?:primary|secondary|tertiary)-rgb/,
  'native popup materials must not tint surfaces with unrelated palette accent colours');
for (const selector of ['#modal-card','#island','#island-header','#island-body','#toast','#browser-modal','#ai-full','#pwa-install-notice','.dismiss-reason-picker','.smart-break-panel','.ll-vault-dialog','.focus-workspace-overlay','.task-bubble-switcher','.task-bubble-more-menu','.modal-card','.popup-card','.popover-panel','.dropdown-menu','.context-menu','.modal','.modal-dialog','.popup','.popup-panel','.prompt','.prompt-dialog','.popover','.dialog','.dialog-panel','.menu-panel','.command-menu','.quick-menu','.tooltip-popup','.notification-popup']) {
  assert.ok(nativeSurface.includes('body.lifelink-native-host ' + selector + '{'),
    'native surface treatment must be individually defined for ' + selector);
  assert.ok(nativeSurface.includes('html[data-theme="dark"] body.lifelink-native-host ' + selector + '{'),
    'dark native surface treatment must be individually defined for ' + selector);
}
assert.ok(nativeSurface.includes('body.lifelink-native-host #island-header{-webkit-backdrop-filter:none!important;backdrop-filter:none!important;background:rgba(255,255,255,.10)!important') &&
  nativeSurface.includes('body.lifelink-native-host #island-body{-webkit-backdrop-filter:none!important;backdrop-filter:none!important;background:rgba(255,255,255,.10)!important'),
  'the shared Island header and body must use the same neutral glass fill as every other popup surface');
assert.ok(nativeSurface.includes('body.lifelink-native-host #ai-full{-webkit-backdrop-filter:none!important;backdrop-filter:none!important;background:rgba(255,255,255,.10)!important') &&
  nativeSurface.includes('body.lifelink-native-host #toast{-webkit-backdrop-filter:none!important;backdrop-filter:none!important;background:rgba(255,255,255,.10)!important'),
  'the full AI window and toast must use the same neutral glass fill as every other popup');
for (const selector of ['[role="dialog"]','[role="alertdialog"]','[role="menu"]','[role="listbox"]','[aria-modal="true"]','[popover]','dialog[open]','[data-popup]']) {
  assert.ok(nativeSurface.includes('body.lifelink-native-host ' + selector + '{') &&
    nativeSurface.includes('html[data-theme="dark"] body.lifelink-native-host ' + selector + '{'),
    'all semantic popup surfaces must receive the shared neutral material in both themes: ' + selector);
}
const paneBackgroundSet = host.indexOf('view.DefaultBackgroundColor = System.Drawing.Color.White;');
const paneInitialize = host.indexOf('await view.EnsureCoreWebView2Async(_environment)', paneBackgroundSet);
assert.ok(paneBackgroundSet >= 0 && paneInitialize > paneBackgroundSet,
  'every Bubble and ordinary WebView2 pane must receive an opaque backing color before controller initialization');

assert.match(host, /_initialDeviceInventoryTask = Task\.Run\(\(\) => LocalAppLauncher\.Load\(_appDataDirectory\)\)/,
  'initial Windows app discovery must start in the background without delaying WebView2 startup');
assert.match(host, /await Task\.WhenAll\(browserProfilesTask, initialInventoryTask\)/,
  'the native hostReady handshake must await the background inventory and browser-profile scans concurrently');
assert.match(host, /private async Task LoadDeviceInventoryAsync\(bool notifyHost\)[\s\S]*?Task\.Run\(\(\) => LocalAppLauncher\.Load\(_appDataDirectory\)\)/,
  'PowerShell, registry and PWA inventory scans must run on a worker thread');
assert.match(host, /case "lifelink\.refreshDeviceInventory":[\s\S]*?_ = RefreshDeviceInventoryAsync\(\);/,
  'the Apps refresh bridge must not perform device inventory scans synchronously on the WebView2 dispatcher');


assert.match(host, /iconDataUri = app\.IconDataUri, startUrl = app\.StartUrl/,
  'the native hostReady payload must expose the discovered installed-PWA start URL to the Apps catalogue and Resource Index');

assert.match(xaml, /x:Name="LifeLinkView"/, 'the LifeLink shell WebView2 must remain mounted');
assert.match(xaml, /x:Name="AppView"/, 'the primary website WebView2 must remain mounted');
assert.match(xaml, /x:Name="BrowserWorkspaceGrid"[^>]*AllowDrop="True"[^>]*DragOver="WorkspaceGrid_DragOver"[^>]*Drop="WorkspaceGrid_Drop"/,
  'the native workspace must accept app and pane drops');
assert.match(xaml, /x:Name="AppRailPanel"/, 'the scrollable app rail must exist');
assert.match(xaml, /CornerRadius="28" ClipToBounds="True"/, 'the WebView2 pane must have visibly rounded outer corners');
assert.match(xaml, /x:Name="AppDockLauncherButton"[^>]*Click="ToggleAppDock_Click"/, 'the Read button position must be replaced by the custom app dock launcher');
assert.match(xaml, /x:Name="AppDockPanel" Width="640" Height="560"/, 'the app dock must size dynamically as a tall half-window launcher');
assert.doesNotMatch(xaml, /x:Name="AppDockBlurImage"|BlurEffect|DropShadowEffect/, 'the app dock must retain its translucent tint without expensive live blur or shadow effects');
assert.match(xaml, /Background="#BFEAF0F8"/, 'the app dock must retain a translucent glass tint');
assert.match(xaml, /x:Name="AppDockItems" ItemWidth="140" ItemHeight="144"/, 'the app launcher must use a visual tile grid');
assert.match(xaml, /TranslateTransform Y="-22"/, 'the app launcher must have an upward-origin entrance animation');
assert.match(host, /private void AppDockItem_PreviewMouseMove/, 'app tiles must support drag gestures');
assert.match(host, /_suppressNextAppDockClick = true/, 'a completed drag must suppress the synthetic button click');
assert.match(host, /showAsSingleWindow: true/, 'a normal app click must open one full-size independent window');
assert.match(host, /_workspaceShowOnlyActivePane = false/, 'a deliberate app drop must switch into split-screen layout');
assert.match(host, /visiblePanes =\s*_workspaceShowOnlyActivePane/, 'single-window launches must display only the active pane');
assert.match(host, /new DataObject\(WorkspaceAppDragFormat, appId\)/, 'dragging an app tile must create a split-screen drop payload');
assert.match(host, /private void SetAppDockVisible\(bool visible\)/, 'the app launcher must animate open and closed');
assert.match(host, /https:\/\/www\.google\.com\/s2\/favicons\?domain_url=/, 'app tiles must show app imagery via site icons');
assert.doesNotMatch(xaml, /x:Name="ReadPageButton"/, 'the Read button must be removed from the WebView2 toolbar');

assert.match(xaml, /x:Name="AppHomeBar"[^>]*Visibility="Collapsed"/, 'the duplicate native home strip must stay hidden so the real homepage header remains the only header');
assert.match(xaml, /x:Name="BrowserWorkspaceGrid" Margin="0"/, 'WebView2 content must begin directly beneath the visible homepage header without a fake titlebar gap');
assert.match(xaml, /x:Key="OpenWindowCardButton"/, 'Open Windows cards must use the rounded card template');
assert.match(xaml, /CornerRadius="28" Background="#DDF2F5FA"/, 'the Open Windows rail must use softer outer corners');
assert.match(xaml, /x:Name="AppHomeBar"/, 'the revealable LifeLink top bar must exist');
assert.doesNotMatch(app, /native-bottom-dock-toggle/, 'the redundant arrow toggle must be removed from the LifeLink header');
assert.match(xaml, /x:Name="ToggleBottomBarButton" Grid.Column="1"/, 'the WebView2 header eye control must be centred');
assert.match(xaml, /x:Name="ToggleBottomBarEyeSlash"/, 'the centred eye control must reflect dock visibility');
assert.match(host, /ToggleBottomBarEyeSlash\.Visibility = visible \? Visibility\.Visible : Visibility\.Collapsed/,
  'the eye glyph must track the compact bottom dock state');
assert.match(host, /Canvas\.SetLeft\(AppHomeBar, Math\.Max\(8, \(width - AppHomeBar\.Width\) \/ 2\)\)/,
  'the WebView2 header capsule must be horizontally centred');
assert.match(host, /case "lifelink\.toggleBottomBar":/, 'the homepage dock toggle must reach the native overlay through the desktop bridge');
assert.match(xaml, /x:Name="AppBottomBar"[^>]*IsHitTestVisible="False"[^>]*Visibility="Collapsed"/,
  'the bottom bar overlay must start hidden and become interactive only when revealed');
assert.match(host, /private void SetBottomBarVisible\(bool visible\)/, 'the bottom dock must animate into and out of view');
assert.match(host, /var duration = LifeLinkMotion\.Slow/, 'the bottom dock must use the shared native motion duration');
const bottomBarStart = host.indexOf('private void SetBottomBarVisible(bool visible)');
const bottomBarEnd = host.indexOf('private void BottomBarApps_Click', bottomBarStart);
const bottomBarMotion = host.slice(bottomBarStart, bottomBarEnd);
assert.match(bottomBarMotion, /var transition = \+\+_bottomBarAnimationVersion/);
assert.match(bottomBarMotion, /var currentY = motion\.Y/);
assert.match(bottomBarMotion, /motion\.BeginAnimation\(TranslateTransform\.YProperty, null\)/);
assert.match(bottomBarMotion, /AppBottomBar\.BeginAnimation\(UIElement\.OpacityProperty, null\)/);
assert.match(bottomBarMotion, /From = currentY/);
assert.match(bottomBarMotion, /transition != _bottomBarAnimationVersion/,
  'a stale hide animation must never collapse a newly shown bottom bar');
assert.match(host, /AppBottomBar.IsHitTestVisible = true/, 'the revealed bottom dock must be interactive above WebView2');
assert.doesNotMatch(xaml, /App(?:Toolbar|Dock|Rail|HomeBar|BottomBar)BlurImage|BlurEffect|DropShadowEffect/,
  'native browser overlays must not create expensive blur images or WPF drop shadows');

assert.match(host, /private const int MaxWorkspacePanes = 16;/, 'the native workspace must support a larger live-window set for Bubble resources');
assert.match(host, /new WebView2CompositionControl\s*\{/, 'split panes must create independent WebView2 controls');
assert.match(host, /private async Task<WorkspacePane> CreateWorkspacePaneAsync/, 'pane creation must initialize independent controls');
assert.match(host, /private WorkspacePane CreateWorkspacePaneShell/, 'native workspace panes must have a dedicated content shell');
const paneShell = host.slice(host.indexOf('private WorkspacePane CreateWorkspacePaneShell'), host.indexOf('private async Task<WorkspacePane> CreateWorkspacePaneAsync'));
assert.doesNotMatch(paneShell, /Close this website window|close\.Click|header\.Children\.Add/, 'each website pane must not create a second window titlebar or close strip');
assert.match(paneShell, /CornerRadius = new CornerRadius\(18\)/, 'website pane clipping must remain softly rounded');
assert.match(host, /private const double AppWorkspaceTopInset = 88d;/, 'the WebView2 pane must retain the shared 88px gap below the LifeLink homepage header');
assert.match(host, /const double top = AppWorkspaceTopInset;/, 'WebView2 pane and Open Windows rail positioning must use the same top inset');
assert.match(host, /frame\.MouseMove \+= WorkspacePaneHeader_MouseMove/, 'pane drag-to-arrange must remain available without a separate titlebar');
assert.match(host, /private void CloseWorkspacePane\(WorkspacePane pane\)/, 'each pane must have an independent close path');
assert.match(host, /private void ConfigureAppView\(WorkspacePane pane\)/, 'navigation must be configured per pane');
assert.match(host, /private async void HandlePopupRequest\(WorkspacePane pane, CoreWebView2NewWindowRequestedEventArgs args\)/, 'popup requests must be handled asynchronously with a WebView2 deferral');
assert.match(host, /var popupPane = await CreateWorkspacePaneAsync\([\s\S]*?target\.AbsoluteUri[\s\S]*?args\.NewWindow = popupCore/, 'website popup URLs must create independent WebView2 panes rather than replacing the current page');
assert.match(host, /Grid\.SetRowSpan\(pane\.Frame, rowSpan\)/, 'pane layout must support a pane spanning an adjacent row');
assert.match(host, /Grid\.SetColumnSpan\(pane\.Frame, columnSpan\)/, 'pane layout must support a pane spanning an adjacent column');
assert.match(host, /visiblePanes\.Count == 3[\s\S]*?PlaceWorkspacePane\(visiblePanes\[0\], 0, 0, 3, 1\)/, 'three panes must use a complete L-shaped layout with no phantom fourth cell');
assert.match(host, /isLastUnpairedPane[\s\S]*?isLastUnpairedPane \? 3 : 1/, 'odd layouts with four or more panes must span the final pane across both columns');
assert.match(host, /openInNewPane = root\.TryGetProperty\("openInNewPane"/, 'the native bridge must distinguish a new pane from the active-pane navigation path');
assert.match(host, /args\.GetDeferral\(\)/, 'about:blank popups must wait for their new browser surface to initialise');
assert.match(host, /args\.NewWindow = popupCore/, 'script-created blank popup documents must stay inside the LifeLink workspace window');
assert.match(host, /SetToolbarVisible\(true\)/, 'the native browser toolbar must remain available after a pane is activated');
assert.match(host, /_toolbarHideTimer = new\(\) \{ Interval = TimeSpan\.FromMilliseconds\(5000\) \}/, 'the browser toolbar must not disappear immediately after navigation controls are used');
assert.match(readme, /Script-created `about:blank` popup documents use an initialized WebView2 surface inside the LifeLink window/, 'desktop documentation must describe in-window popup handling');
assert.match(host, /private void App_NavigationStarting\(WorkspacePane pane, CoreWebView2NavigationStartingEventArgs e\)/,
  'navigation interception must preserve pane identity');
assert.match(host, /ActiveAppCore\?\.GoBack\(\)|ActiveAppCore!\.GoBack\(\)/,
  'Back must target the active pane');
assert.match(host, /ActiveAppCore\.GoForward\(\)/, 'Forward must target the active pane');
assert.match(host, /ActiveAppCore\?\.Reload\(\)/, 'Refresh must target the active pane');
assert.match(host, /private void ImportWorkspaceAppCatalog\(JsonElement message\)/,
  'the app rail must load the LifeLink app catalog');
assert.match(host, /existing\.IsMyApp = false/, 'the native dock must remove apps no longer in My Apps');
assert.match(host, /entry\.IsMyApp = isMyApp/, 'the native dock must distinguish My Apps from recent websites');
assert.match(host, /Where\(app => app\.IsMyApp/, 'the dock must list My Apps only');
assert.match(host, /createNewPane: true/, 'dock launches must create independent WebView2 windows');
assert.match(host, /frame\.Clip = new RectangleGeometry\(frameRect, 24, 24\)/, 'each website window must clip its content to curved corners');
assert.match(host, /view\.Clip = new RectangleGeometry\(viewRect, 24, 24\)/, 'the WebView2 surface itself must be clipped to the rounded pane shape');
assert.match(host, /AppRailPanel\.Clip = new RectangleGeometry/, 'the Open Windows rail must be clipped to its rounded outer corners');
assert.match(host, /AppBottomBar\.Clip = new RectangleGeometry/, 'the bottom navigation overlay must be clipped to its rounded shape');
assert.match(host, /AppDockPanel\.Clip = new RectangleGeometry/, 'the My Apps dock must be clipped to its rounded shape');
assert.match(host, /AppDockPanel.Width = Math.Max\(360, \(AppPane.Width - 36\) \/ 2\)/, 'the app dock must occupy the left half of the WebView2 workspace');
assert.match(host, /AppDockPanel.Height = Math.Max\(300, AppPane.Height - 94\)/, 'the app dock must extend through the available workspace height');
assert.doesNotMatch(host, /SetLocalizedBlurCrop|RefreshLocalizedBackdropAsync|CaptureWorkspacePaneSnapshotAsync/, 'native overlay layout must not capture and crop WebView2 screenshots');

assert.match(xaml, /Content="⊞  Apps" Click="BottomBarApps_Click"/, 'the compact bottom dock must expose only the Apps launcher');
assert.match(xaml, /Content="⌄" Click="BottomBarHide_Click"/, 'the compact bottom dock must expose its Hide control');
assert.doesNotMatch(xaml, /Content="☑  To Do"|Content="▦  Calendar"|Content="✎  Notes"|Content="↺  Recovery"/,
  'the WebView2 bottom dock must not expose the full LifeLink navigation set');
assert.match(host, /private void BottomBarApps_Click/, 'Apps must open the My Apps overlay from the compact bottom dock');
assert.match(host, /private void BottomBarHide_Click/, 'Hide must retract the compact bottom dock');
assert.ok(host.includes("control && e.Key == Key.W"), 'Ctrl+W must remain handled by the native workspace');
assert.ok(host.includes("public bool IsBubbleWindow { get; set; }"), 'Bubble windows must carry an explicit identity separate from normal WebView2 panes');
assert.ok(host.includes("public string BubbleId { get; set; } = \"\";"), 'Bubble panes must retain the owning Bubble identifier');
assert.ok(app.includes("bubbleWindow:selectedApp.bubbleWindow===true"), 'Bubble context must be sent through the JavaScript/native WebView2 bridge');
assert.ok(host.includes("bubbleWindow || openInNewPane") &&
  host.includes("createNewPane: true") &&
  host.includes("isBubbleWindow: bubbleWindow") &&
  host.includes('bubbleId: bubbleWindow ? bubbleId : ""'),
  'Bubble launches and explicitly requested links must create a separate persistent switcher pane with Bubble identity');
const bubbleCloseStart = host.indexOf("if (control && e.Key == Key.W)");
const bubbleCloseEnd = host.indexOf("if (e.Key == Key.Escape)", bubbleCloseStart);
const bubbleClose = host.slice(bubbleCloseStart, bubbleCloseEnd);
assert.ok(bubbleClose.includes("if (activePane?.IsBubbleWindow == true)") &&
  bubbleClose.includes("CloseWorkspacePane(activePane)") &&
  bubbleClose.includes("Bubble windows are persistent switcher entries"),
  'Ctrl+Shift+W must close one active Bubble window while Ctrl+W is swallowed for Bubble panes');
assert.ok(host.includes("popupPane.IsBubbleWindow = pane.IsBubbleWindow"),
  'script-created popups must inherit Bubble identity only from Bubble parent panes');
assert.ok(host.includes("historyIsBubbleWindow") && host.includes("bubble-history:") && host.includes("createNewPane: true"),
  'history opened from a Bubble must create a new window-switcher entry');
assert.match(host, /ActiveAppCore\?\.Navigate\(target\.AbsoluteUri\)/,
  'standalone browser history must retain its existing in-place navigation path');
assert.match(host, /control && e\.Key == Key\.W[\s\S]*?if \(shift\)[\s\S]*?CloseWorkspacePane\(pane, returnToHomeWhenEmpty: false\)/,
  'Ctrl+Shift+W must close all WebView2 panes');
assert.match(host, /AppView\.CoreWebView2\?\.Navigate\("about:blank"\)/,
  'closing the final primary pane must clear its reused WebView2 control so it cannot resurrect');

assert.match(host, /private void BottomBarNavigation_Click/, 'native bottom navigation must return to the selected LifeLink section');
assert.match(app, /source:'my-apps'/, 'the LifeLink app shelf must explicitly identify My Apps entries');
assert.match(app, /lifeLinkPublishDesktopAppCatalog\(\)/, 'My Apps changes must refresh the native app dock');
assert.match(app, /Native WebView2 is the only desktop website surface/, 'the legacy reader overlay must not appear behind native WebView2');

assert.match(host, /private double GetWorkspaceAppPriority\(WorkspaceAppEntry app\)/,
  'app ordering must use observed usage and active context');
assert.match(host, /_workspaceSplitHorizontally = side is "left" or "right"/,
  'two-pane orientation must follow the app drop side');
assert.match(host, /SystemParameters\.MinimumHorizontalDragDistance/,
  'pane sorting must use a deliberate drag threshold');
assert.match(host, /_appRailDragStartPoint/,
  'dragging app entries must require a deliberate movement before opening a split');
assert.match(host, /SuppressAppRailClickAfterDrop\(\)/,
  'dropping an app must not also trigger a click launch into the active pane');
assert.match(host, /SendRecentWebsiteSnapshotAsync\(core, current\.AbsoluteUri, core\.DocumentTitle\)/,
  'the optional recent-website snapshot feature must remain separate from the side-rail rendering path');
assert.doesNotMatch(host, /new CroppedBitmap\(_lifeLinkBackdrop, new Int32Rect/,
  'the native overlay must not capture and crop the full LifeLink page for visual blur');
assert.doesNotMatch(host, /AppOverlayScrim\.Visibility\s*=\s*Visibility\.Visible/,
  'the full-screen dim scrim must not be shown');

assert.match(host, /case "lifelink\.openWebWorkspace":/, 'the native task-workspace bridge must be handled');
assert.match(host, /case "lifelink\.webAppCatalog":/, 'the native app-rail catalog bridge must be handled');
assert.match(app, /type:"lifelink\.openWebWorkspace"/, 'Task Bubble Focus workspace must launch native WebView2 panes');
assert.match(app, /openInNewPane:true/, 'saved and newly added links must open in their own native WebView2 pane');
assert.match(app, /openInNewPane:selectedApp\.openInNewPane===true/, 'the desktop bridge must carry new-pane intent for all saved links');
assert.match(app, /type:'lifelink\.webAppCatalog'/, 'My Apps and Recents must populate the native rail');

// Single-click launches must select the single-pane presentation before the
// workspace grid is rebuilt; otherwise an existing pane flashes into split mode.
const openAppStart = host.indexOf('private async Task<bool> OpenWebAppAsync(');
const openAppEnd = host.indexOf('private async void OpenWebApp(', openAppStart);
const openAppSource = host.slice(openAppStart, openAppEnd);
assert.ok(openAppSource.indexOf('_workspacePaneCreationGate.WaitAsync()') < openAppSource.indexOf('var existingBubblePane = isBubbleWindow') &&
  openAppSource.indexOf('var existingBubblePane = isBubbleWindow') < openAppSource.indexOf('CreateWorkspacePaneAsync('),
  'Bubble pane deduplication must be rechecked inside the serialized creation gate to prevent simultaneous duplicate requests');
const bubbleRegistration = openAppSource.indexOf('pane.BubbleResourceUrl = target.AbsoluteUri');
const creationGateRelease = openAppSource.indexOf('_workspacePaneCreationGate.Release()');
assert.ok(bubbleRegistration >= 0 && creationGateRelease > bubbleRegistration &&
  openAppSource.indexOf('pane.IsBubbleWindow = true') < creationGateRelease,
  'a newly created Bubble pane must publish its Bubble ID and canonical resource URL before the creation gate is released, so a simultaneous request can deduplicate it');
assert.ok(openAppSource.includes('if (reusedExistingBubblePane)') &&
  openAppSource.includes('PostBubblePaneState("lifelink.bubblePaneOpened", bubbleId, target.AbsoluteUri)'),
  'a concurrent duplicate Bubble request must focus and acknowledge the existing pane without navigating it again');

assert.ok(openAppSource.indexOf('_workspaceShowOnlyActivePane = showAsSingleWindow') <
  openAppSource.indexOf('CreateWorkspacePaneAsync('),
  'single-click mode must be applied before a new pane triggers its first layout');
assert.match(host, /UnlockBrowserVaultAboveWorkspaceAsync\(shell\)/,
  'Fill must invoke the existing LifeLink vault modal above the open website');
assert.match(host, /private async Task<bool> UnlockBrowserVaultAboveWorkspaceAsync/,
  'the native host must temporarily layer only the built-in vault modal over the workspace');
assert.match(host, /LifeLinkView\.Clip = new RectangleGeometry/,
  'the LifeLink shell must be clipped so its unlock dialog, not its whole page, overlays WebView2');
assert.match(host, /return await AwaitBrowserVaultUnlockAsync\(shell\)/,
  'vault unlock must await the actual in-page modal result instead of interpreting an unawaited script Promise');
assert.match(xaml, /VerticalScrollBarVisibility="Hidden"/,
  'native dock and rail scrolling must not show visible scrollbars');
assert.match(app, /lifelink-global-scrollbar-suppression/,
  'the LifeLink interface must hide scrollbar chrome globally while retaining scroll behavior');
assert.match(host, /AddScriptToExecuteOnDocumentCreatedAsync/,
  'external WebView2 websites must also hide scrollbar chrome without disabling scrolling');
assert.match(host, /new GridSplitter/,
  'split layouts must expose draggable native splitters so users can resize panes');
assert.match(host, /GridResizeBehavior\.PreviousAndNext/,
  'splitters must resize the adjacent panes together rather than distort the whole workspace');
assert.match(host, /MinWidth = splitter \? 8 : 180/,
  'side-by-side panes must retain a useful minimum width while resizing');
assert.match(host, /MinHeight = splitter \? 8 : 150/,
  'stacked panes must retain a useful minimum height while resizing');
assert.match(host, /pane\.Frame\.Margin = _workspacePanes\.Count > 1/,
  'split panes must have a consistent gutter instead of touching edge-to-edge');
assert.doesNotMatch(host, /CaptureWorkspacePaneSnapshotAsync|RefreshLocalizedBackdropAsync|UpdateLocalizedBlurImages/,
  'side-rail snapshots and full-page backdrop captures must not run during browser navigation');
assert.doesNotMatch(xaml, /BlurEffect|DropShadowEffect|App(?:Toolbar|Dock|Rail|HomeBar|BottomBar)BlurImage/,
  'native browser chrome must avoid expensive live-blur and screenshot effects');
assert.match(host, /lifelink-native-render-performance/,
  'the LifeLink WebView2 document must receive its native rendering-performance stylesheet');
assert.match(host, /backdrop-filter:blur\(3px\)/,
  'the native LifeLink shell must use a low-cost glass blur without flattening third-party sites');
assert.match(host, /private bool _recentSnapshotsEnabled = false;/,
  'WebView2 screenshot capture must be opt-in so multi-pane browsing is not slowed by default');
assert.match(host, /args\.IsSuccess && ReferenceEquals\(pane, _activeWorkspacePane\) && _recentSnapshotsEnabled/,
  'only the active pane may capture an explicitly enabled Recents snapshot');
assert.match(app, /dockChildrenObserver\.observe\(dockContent,\{childList:true\}\)/,
  'Apps navigation inserted after the native handshake must trigger a fresh dock-width measurement');
const bubbleOpenStart = host.indexOf('private async Task<bool> OpenWebAppAsync(');
const bubbleOpenEnd = host.indexOf('private async void OpenWebApp(', bubbleOpenStart);
const bubbleOpenSource = host.slice(bubbleOpenStart, bubbleOpenEnd);
const shellRedirect = bubbleOpenSource.indexOf('if (IsLifeLinkShellUri(target))');
assert.ok(shellRedirect >= 0 && bubbleOpenSource.indexOf('lifelink.bubblePaneOpenFailed', shellRedirect) < bubbleOpenSource.indexOf('ReturnToLifeLink(target.AbsoluteUri)', shellRedirect),
  'LifeLink-internal Bubble URLs must clear their pending pane state instead of remaining permanently pending');

assert.match(app, /lifeLinkBubbleOpenedPageSet/,
  'Task Bubble automatic pane opening must be tracked per Bubble to prevent refresh duplicates');
assert.match(app, /lifeLinkOpenTaskBubblePagesAutomatically\(bubbleId,title,pages\)/,
  'opening a Task Bubble page must automatically launch its linked resources into native WebView2 panes');
assert.match(app, /openInNewPane:true/,
  'automatically opened Bubble resources must each request a new WebView2 pane');
assert.match(host, /existingBubblePane = bubbleWindow && !string\.IsNullOrWhiteSpace\(bubbleId\)/,
  'the native host must deduplicate a Bubble resource already represented in the side rail');
assert.match(app, /S\?\.p\?\.recentSnapshotsEnabled!==true/,
  'Recents snapshots must remain disabled unless the user explicitly enables them');

assert.match(app, /<script src="\.\/lifelink-native-overlay\.js"><\/script>/,
  'the shared native-overlay coordinator must load with the LifeLink shell');
assert.match(nativeOverlay, /doc\.querySelectorAll\('body \*'\)/,
  'the compositor must discover nested Island, prompt and menu surfaces throughout the document');
assert.match(nativeOverlay, /style\.position === 'absolute'[\s\S]*?zIndex >= 10/,
  'nested absolute popup panels must be included alongside fixed LifeLink overlays');
assert.match(nativeOverlay, /\[role="alertdialog"\][\s\S]*?\[data-overlay\]/,
  'semantic dialogs and custom prompt surfaces must be discoverable without feature-specific IDs');
assert.match(nativeOverlay, /style\.position === 'fixed'[\s\S]*?zIndex >= 40/,
  'only fixed overlays above the shell stacking threshold may be raised above native browser panes');
assert.match(nativeOverlay, /getAnimations\(\)/,
  'native overlay geometry must stay synchronized during CSS transitions');
assert.match(host, /case "lifelink\.nativeOverlayBounds":/,
  'the native host must accept the shared overlay-bounds message');
assert.match(host, /ApplyLifeLinkNativeOverlayBounds\(root\)/,
  'all active LifeLink overlays must be composed above WebView2 panes');
assert.match(host, /private void ApplyLifeLinkNativeOverlayBounds/,
  'the WPF host must validate and apply overlay geometry');
assert.match(host, /new GeometryGroup/,
  'multiple independent overlay regions must be composited without exposing the whole LifeLink page');
assert.match(host, /overlayClip\.Children\.Add\(new RectangleGeometry/,
  'the native clip must include every visible overlay region');
assert.match(host, /window\.LifeLinkNativeOverlay\?\.start\?\.\(\)/,
  'the WebView2 host must start the shared overlay coordinator after navigation');
assert.match(host, /RefreshLifeLinkNativeOverlayBounds\(\)/,
  'an already-open overlay must be restored above WebView2 when the workspace opens');
assert.doesNotMatch(host, /lifelink\.islandOverlayBounds|ApplyLifeLinkIslandOverlayBounds/,
  'the single-island-only overlay path must be removed');
const storageMaintenance = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/WebView2StorageMaintenance.cs'), 'utf8');
assert.match(storageMaintenance, /^using System\.IO;/, 'the storage-maintenance helper must import file-system APIs explicitly');
assert.match(storageMaintenance, /TimeSpan\.FromDays\(7\)/, 'WebView2 maintenance must run no more frequently than every seven days');
assert.match(storageMaintenance, /TimeSpan\.FromDays\(90\)/, 'browsing history retention must be 90 days');
assert.match(storageMaintenance, /TimeSpan\.FromMinutes\(5\)/, 'automatic cleanup must wait for at least five minutes of system inactivity');
assert.match(storageMaintenance, /CoreWebView2BrowsingDataKinds\.DiskCache/, 'maintenance must clear only disposable WebView2 disk cache');
assert.match(storageMaintenance, /CoreWebView2BrowsingDataKinds\.BrowsingHistory/, 'maintenance must prune old browsing history');
assert.doesNotMatch(storageMaintenance, /CoreWebView2BrowsingDataKinds\.(?:AllProfile|AllSite|AllDomStorage|ServiceWorkers|CacheStorage|IndexedDb|LocalStorage|Cookies|PasswordAutosave)/,
  'maintenance must never clear service workers, site storage, cookies, or saved credentials');
assert.match(storageMaintenance, /GetLastInputInfo/, 'maintenance must use Windows input-idle detection');
assert.match(storageMaintenance, /MeasureProfileStorage/, 'maintenance must report the actual profile cache and persistent-storage footprint before and after cleanup');
assert.match(storageMaintenance, /Service Worker CacheStorage/, 'diagnostics must distinguish service-worker CacheStorage from script cache and database files');
assert.match(storageMaintenance, /Service Worker ScriptCache/, 'diagnostics must report the service-worker script cache separately');
assert.match(host, /MeasureProfileStorage\(profile\.ProfilePath\)/, 'the native host must log storage measurements without deleting protected stores');
assert.match(host, /AppOverlayCanvas\.Visibility == Visibility\.Visible/, 'maintenance must wait until the user closes the active WebView2 workspace');
assert.match(host, /RunScheduledWebViewMaintenanceAsync/, 'the native WebView2 host must execute scheduled maintenance');
assert.match(host, /_webViewMaintenanceTimer\.Start\(\)/, 'maintenance scheduler must start after the WebView2 profile is initialized');
assert.match(host, /_webViewMaintenanceTimer\.Stop\(\)/, 'maintenance scheduler must stop when the desktop window closes');

assert.match(app, /function renderFocusWorkspace\(titleText,items,bubbleId=''/,
  'Focus workspace must carry the owning Bubble identity to the native host');
assert.match(app, /bubbleId:String\(bubbleId\|\|''\)/,
  'the native Focus workspace request must include its Bubble identity');
assert.match(app, /renderFocusWorkspace\(group\.source,taskBubblePageItems\(group\.tasks,resources,events\),key\)/,
  'opening a Task Bubble must send its actual group key to the native workspace');
assert.match(host, /var isBubbleWorkspace = !string\.IsNullOrWhiteSpace\(bubbleId\)/,
  'the native host must recognise Bubble workspaces');
assert.match(host, /isBubbleWindow: isBubbleWorkspace/,
  'every page opened from a Bubble Focus workspace must be identified as a Bubble pane');
assert.match(host, /if \(isBubbleWorkspace\) SetAppRailVisible\(true\)/,
  'the side rail must become visible when a Bubble workspace opens');
assert.match(host, /if \(isBubbleWindow\) SetAppRailVisible\(true\)/,
  'opening an individual Bubble link must reveal the live WebView2 side rail');


assert.doesNotMatch(host, /SnapshotImage|SnapshotCapturedUtc|IsCapturingSnapshot/,
  'the live-window switcher must not capture thumbnail images from each WebView2 surface');


assert.match(host, /GroupBy\(pane => pane\.BubbleId, StringComparer\.Ordinal\)/,
  'open Bubble panes must be grouped by their owning Bubble identity');
assert.match(host, /AddAppRailSectionHeading\(bubbleName, groupPanes\.Length, isBubble: true\)/,
  'the side pane must label each Bubble group and show its open-link count');
assert.match(host, /CreateAppRailPaneButton\(pane\)/,
  'every open Bubble link must be represented by a selectable side-pane entry');
assert.match(host, /public string BubbleName \{ get; set; \} = "";/,
  'each WebView2 pane must retain the friendly Bubble name as well as its stable ID');
assert.match(host, /bubbleName: isBubbleWorkspace \? bubbleName : ""/,
  'Focus workspace pages must inherit their Bubble name');
assert.match(host, /popupPane\.BubbleName = pane\.IsBubbleWindow \? pane\.BubbleName : ""/,
  'popup tabs opened from Bubble links must remain inside the same Bubble group');
assert.ok(host.includes("private bool HasOpenBubblePanes => _workspacePanes.Any(pane =>"),
  'the side rail must detect when Bubble panes are still open');
assert.ok(host.includes("if (HasOpenBubblePanes) return;") &&
  host.includes("if (HasOpenBubblePanes && _appRailVisible)"),
  'the Bubble link side rail must stay visible while Bubble panes remain open');
assert.ok(host.includes("if (visible) _appRailHideTimer.Stop();"),
  'reopening an already-visible Bubble rail must cancel an old hide timer');



const bubbleLinkStart = app.indexOf('taskBubbleOpenLink:()=>');
const bubbleLinkEnd = app.indexOf('bubbleOpenEvent:', bubbleLinkStart);
const bubbleLinkSource = app.slice(bubbleLinkStart, bubbleLinkEnd);
assert.ok(bubbleLinkStart >= 0 && bubbleLinkEnd > bubbleLinkStart,
  'the individual Task Bubble link click handler must remain directly testable');
assert.ok(bubbleLinkSource.includes('openInNewPane:true') &&
  bubbleLinkSource.includes('bubbleWindow:!!bubbleId') &&
  bubbleLinkSource.includes('bubbleId,bubbleName:'),
  'clicking an individual Bubble link must open a separate native pane with its owning Bubble identity');
assert.ok(bubbleLinkSource.includes('openExternal:!!(clickEvent?.ctrlKey&&clickEvent?.shiftKey)'),
  'Ctrl+Shift-click must remain the explicit system-browser override for a Bubble link');
assert.ok(host.includes('ActivateWorkspacePane(existingBubblePane)') &&
  host.includes('SetAppRailVisible(true)'),
  'reopening an already-open Bubble URL must activate its pane and keep the grouped side rail visible');

const focusWorkspaceStart = host.indexOf('private async Task OpenWebWorkspaceAsync(JsonElement message)');
const focusWorkspaceEnd = host.indexOf('private void ConfigureAppView(WorkspacePane pane)', focusWorkspaceStart);
const focusWorkspaceSource = host.slice(focusWorkspaceStart, focusWorkspaceEnd);
assert.ok(focusWorkspaceStart >= 0 && focusWorkspaceEnd > focusWorkspaceStart,
  'the Focus workspace implementation must remain directly testable');
assert.ok(!focusWorkspaceSource.includes('_workspacePanes.Remove(oldPane)'),
  'opening another Focus workspace must not close unrelated WebView2 windows');
assert.ok(focusWorkspaceSource.includes('_workspaceShowOnlyActivePane = false'),
  'opening a multi-page Focus workspace must reveal all retained panes');
assert.ok(focusWorkspaceSource.includes('pane.BubbleId, bubbleId') &&
  focusWorkspaceSource.includes('pane.Url, page.Url'),
  'an already-open pane for the same Bubble URL must be recognised and reused');
assert.ok(focusWorkspaceSource.includes('ActivateWorkspacePane(existingBubblePane)'),
  'opening a Focus workspace must activate an existing matching Bubble pane rather than duplicate it');
assert.ok(focusWorkspaceSource.includes('createNewPane: createNewPane'),
  'only missing Focus workspace resources should create additional panes without replacing the active page');
assert.ok(focusWorkspaceSource.includes('firstBubblePane ??= existingBubblePane'),
  'the first requested Bubble link must remain the selected pane after the workspace is assembled');


assert.match(host, /core\.NotificationReceived \+= \(_, args\) => HandleWebNotificationReceived\(args,[\s\S]*?_workspacePanes\.FirstOrDefault\(pane => ReferenceEquals\(pane\.View\.CoreWebView2, core\)\)\)/,
  'the reused primary WebView2 control must resolve its active pane dynamically while retaining one notification handler');
assert.match(host, /if \(!ReferenceEquals\(pane\.View, AppView\)\)[\s\S]*?core\.NotificationReceived \+= \(_, args\) => HandleWebNotificationReceived\(args, pane\)/,
  'only additional independent website panes may install a pane-bound notification handler; the primary view must not subscribe twice');
assert.ok(!/core\.NotificationReceived \+= \(_, args\) => HandleWebNotificationReceived\(args, null\)/.test(host),
  'the primary WebView2 notification handler must not permanently lose pane identity after navigation');
assert.match(host, /args\.Handled = true[\s\S]*?PostWebNotificationMessage/,
  'handled website notifications must be suppressed from WebView2 default popups and routed to LifeLink');
assert.match(host, /notification\.ReportShown\(\)/,
  'the native host must acknowledge notifications after forwarding them to LifeLink');
assert.match(host, /notification\.Timestamp > DateTime\.MinValue[\s\S]*?ToUnixTimeMilliseconds\(\)/,
  'WebView2 DateTime notification timestamps must be converted safely for LifeLink history.');
assert.match(host, /notification\.CloseRequested/,
  'website-initiated notification.close() must remove the corresponding LifeLink notification');
assert.match(host, /case "lifelink\.webNotificationAction":/,
  'LifeLink notification interactions must reach the originating WebView2 notification object');
assert.match(host, /pending\.Notification\.ReportClicked\(\)/,
  'opening a website notification must dispatch its click event back to the originating page');
assert.match(host, /pending\.Notification\.ReportClosed\(\)/,
  'dismissing a website notification must dispatch its close event back to the originating page');
assert.match(host, /core\.PermissionRequested \+= App_PermissionRequested/,
  'the LifeLink shell must use native website permission handling for notification permission requests');


// Native pane lifecycle must be authoritative: a bridge post is only a request,
// not proof that WebView2 created the pane. Closed/failed panes must be eligible
// for automatic reopening the next time their Task Bubble is visited.
assert.match(app, /function lifeLinkBubblePendingPageSet\(bubbleId\)/);
assert.match(app, /pending\.add\(url\);count\+\+/);
assert.match(app, /lifelink\.bubblePaneOpened[\s\S]*?opened\.add\(safe\)/);
assert.match(app, /lifelink\.bubblePaneClosed[\s\S]*?opened\.delete\(safe\)/);
assert.ok(app.includes("else if(message.type==='lifelink.bubblePaneClosed'){pending.delete(safe);opened.delete(safe);closed.add(safe)}"),
  'a user-closed Bubble pane must not be reopened by an unrelated rerender');
assert.ok(app.includes('closed.has(url)'),
  'automatic Bubble opening must respect deliberate closes during the current route visit');
assert.ok(app.includes("window.addEventListener('hashchange',()=>{window.__lifelinkBubbleClosedPages=new Map()})"),
  'leaving and re-entering a Bubble route must allow its linked panes to reopen');
assert.match(host, /PostBubblePaneState\("lifelink\.bubblePaneOpened", bubbleId, target\.AbsoluteUri\)/);
assert.match(host, /PostBubblePaneState\("lifelink\.bubblePaneOpenFailed", bubbleId, target\.AbsoluteUri\)/);
assert.ok(host.includes('SemaphoreSlim _workspacePaneCreationGate') &&
  host.includes('await _workspacePaneCreationGate.WaitAsync()') &&
  host.includes('_workspacePaneCreationGate.Release()'),
  'burst-opened Bubble resources must create WebView2 panes serially to prevent activation and primary-view races');
assert.match(host, /PostBubblePaneState\("lifelink\.bubblePaneClosed", pane\.BubbleId, pane\.BubbleResourceUrl\)/);
assert.ok(host.includes('public string BubbleResourceUrl { get; set; } = "";'),
  'the native pane must retain its original Bubble resource URL separately from redirect destinations');
assert.ok(host.includes('pane.BubbleResourceUrl, page.Url'),
  're-entering a Bubble must reuse a pane even when the website redirected to another URL');
assert.ok(host.includes('pane.BubbleResourceUrl, targetUrl'),
  'individual Bubble link opens must deduplicate against the original URL after redirects');
// Closing a website pane must also retire its pending Notification API objects
// so stale notification cards cannot point at disposed WebView2 instances.
assert.match(host, /CloseWebNotificationsForPane\(pane\)/);
assert.match(host, /PostWebNotificationMessage\(new \{ type = "lifelink\.webNotificationDetached", id = entry\.Key \}\)/);

console.log('WebView2 workspace, multi-overlay compositor and storage-maintenance regressions passed.');


// Closing the browser must also clear the last-site fallback used by Vault autofill.
const closeBrowserStart = app.indexOf('function closeBrowser(){');
const closeBrowserEnd = app.indexOf('\nfunction archiveTaskOutcome', closeBrowserStart);
assert.ok(closeBrowserStart >= 0 && closeBrowserEnd > closeBrowserStart,
  'the production browser close handler must remain directly testable');
assert.match(app.slice(closeBrowserStart, closeBrowserEnd),
  /activeBrowserApp=null;lifeLinkDesktopWebsiteUrl=''/,
  'closing the browser must clear its current-site identity so Vault autofill cannot target a stale website');

// Exercise the actual desktop-navigation message handler. Successful in-app
// navigation must move Page Progress to the current URL, without creating tasks.
// Same-document hash changes retain the current reader; real page changes clear
// the old reader snapshot. Failed navigation must not overwrite the last good URL.
const desktopHandlerStart = app.indexOf('function lifeLinkDesktopMessage(event){');
const desktopHandlerEnd = app.indexOf('\n(function connectLifeLinkDesktopHost()', desktopHandlerStart);
assert.ok(desktopHandlerStart >= 0 && desktopHandlerEnd > desktopHandlerStart,
  'the production desktop message handler must remain independently testable');
const navigationNodes = {
  'browser-url': { value: 'https://example.test/guide' },
  'browser-status': { textContent: '' },
  'lpe-native-view': { style: { display: 'none' }, innerHTML: '' }
};
let navigationHistory = 0, navigationTabs = 0, navigationRecents = 0, progressRefreshes = 0;
const navigationContext = {
  location: { href: 'https://lifelink.example/' },
  URL,
  activeBrowserApp: { kind: 'web', url: 'https://example.test/guide' },
  activeLPEModel: { strategy: 'native', finalUrl: 'https://example.test/guide', steps: [] },
  lpeFetchToken: 10,
  lifeLinkDesktopWebsiteUrl: '',
  lpeSafePageUrl: value => { try { const url = new URL(String(value)); return ['http:','https:'].includes(url.protocol) ? url.href : ''; } catch { return ''; } },
  lpePageProgressKey: value => { try { const url = new URL(String(value)); if (!['http:','https:'].includes(url.protocol)) return ''; url.hash=''; return url.href; } catch { return ''; } },
  lifeLinkBrowserRecordHistory: () => { navigationHistory++; },
  lifeLinkBrowserRecordActiveTab: () => { navigationTabs++; },
  recentSafeUrl: value => { try { const url = new URL(String(value)); return ['http:','https:'].includes(url.protocol) ? url.href : ''; } catch { return ''; } },
  recordRecentlyOpened: () => { navigationRecents++; },
  lpeRenderProgressPanel: () => { progressRefreshes++; },
  $: selector => navigationNodes[String(selector||'').replace(/^#/,'')] || null,
  esc: value => String(value).replace(/[&<>"]/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c])),
  console,
};
vm.createContext(navigationContext);
vm.runInContext(app.slice(desktopHandlerStart, desktopHandlerEnd) + '\nglobalThis.dispatchDesktopMessage=lifeLinkDesktopMessage;', navigationContext);
navigationContext.dispatchDesktopMessage({ data: {
  type: 'lifelink.websiteNavigation', url: 'https://example.test/guide/next', title: 'Next guide', succeeded: true
}});
assert.equal(navigationContext.activeBrowserApp.url, 'https://example.test/guide/next');
assert.equal(navigationNodes['browser-url'].value, 'https://example.test/guide/next');
assert.equal(navigationContext.lifeLinkDesktopWebsiteUrl, 'https://example.test/guide/next', 'the Browser Vault autofill site identity must follow successful navigation');
assert.equal(navigationContext.activeLPEModel, null, 'a different page must not retain the previous page-reader model');
assert.equal(navigationContext.lpeFetchToken, 11, 'in-flight old-page reads must be invalidated after navigation');
assert.equal(progressRefreshes, 1, 'Page Progress controls must rebind to the newly active page');
assert.equal(navigationHistory, 1);
assert.equal(navigationTabs, 1);
assert.equal(navigationRecents, 1);
assert.equal(navigationContext.S, undefined, 'navigation itself must not create or mutate task records');

navigationContext.activeLPEModel = { strategy: 'native', finalUrl: 'https://example.test/guide/next', steps: [] };
navigationContext.dispatchDesktopMessage({ data: {
  type: 'lifelink.websiteNavigation', url: 'https://example.test/guide/next#section-two', title: 'Next guide', succeeded: true
}});
assert.ok(navigationContext.activeLPEModel, 'in-page hash navigation must preserve the same document reader');
assert.equal(navigationContext.lpeFetchToken, 11, 'hash-only movement must not invalidate the current document');
assert.equal(navigationContext.activeBrowserApp.url, 'https://example.test/guide/next#section-two');

const lastGoodUrl = navigationContext.activeBrowserApp.url;
const lastGoodDesktopUrl = navigationContext.lifeLinkDesktopWebsiteUrl;
navigationContext.dispatchDesktopMessage({ data: {
  type: 'lifelink.websiteNavigation', url: 'https://example.test/unavailable', title: 'Unavailable', succeeded: false
}});
assert.equal(navigationContext.activeBrowserApp.url, lastGoodUrl, 'failed navigation must not replace the current Page Progress identity');
assert.equal(navigationContext.lifeLinkDesktopWebsiteUrl, lastGoodDesktopUrl, 'failed navigation must not change the Browser Vault autofill site identity');
assert.equal(navigationHistory, 2, 'failed navigation must not become browser history');
assert.match(navigationNodes['browser-status'].textContent, /failed/i);

assert.match(app, /if\(S\?\.loggedIn\)refreshRecentOpenCard\(\);/,
  'Home Recents must refresh after the native desktop host handshake');
assert.match(app, /if\(quickLinks&&markup\)quickLinks\.insertAdjacentHTML\('beforebegin',markup\)/,
  'Recents must be inserted into an already-rendered Home page when host readiness arrives late');
const disclosureAlignmentStart = app.indexOf('<style id="lifelink-left-aligned-disclosures-v1">');
const disclosureAlignmentEnd = app.indexOf('</style>', disclosureAlignmentStart);
assert.ok(disclosureAlignmentStart >= 0 && disclosureAlignmentEnd > disclosureAlignmentStart,
  'the global left-aligned disclosure rule must be present');
const disclosureAlignment = app.slice(disclosureAlignmentStart, disclosureAlignmentEnd);
assert.ok(disclosureAlignment.includes('details:not(.task-outcomes-disclosure):not(.recent-open-disclosure)>summary') &&
  disclosureAlignment.includes('text-align:left!important') &&
  disclosureAlignment.includes('.todo-section-bar'),
  'plus/minus dropdown and accordion headings must remain left-aligned');

const canonicalDisclosureStart = app.indexOf('<style id="lifelink-todo-canonical-disclosures-v1">');
const canonicalDisclosureEnd = app.indexOf('</style>', canonicalDisclosureStart);
assert.ok(canonicalDisclosureStart >= 0 && canonicalDisclosureEnd > canonicalDisclosureStart,
  'the To Do canonical disclosure styling must be present globally');
const canonicalDisclosureCss = app.slice(canonicalDisclosureStart, canonicalDisclosureEnd);
for (const selector of [
  'details:has(>summary):not(.task-outcomes-disclosure):not(.recent-open-disclosure)',
  'details:not(.task-outcomes-disclosure):not(.recent-open-disclosure)>summary::after',
  'details:not(.task-outcomes-disclosure):not(.recent-open-disclosure)[open]>summary::after',
  'details:has(>summary):not(.task-outcomes-disclosure):not(.recent-open-disclosure):not([open])',
  '.bub-group-toggle', '.bub-group-chevron', '.todo-section-chevron',
  '.todo-event-group-chevron', '.todo-section-bar', '.todo-event-group-bar'
]) {
  assert.ok(canonicalDisclosureCss.includes(selector),
    'full-card disclosure styling must cover ' + selector);
}
assert.ok(canonicalDisclosureCss.includes('padding:13px 15px!important') &&
  canonicalDisclosureCss.includes('margin:0 0 0 auto!important') &&
  canonicalDisclosureCss.includes('background:transparent!important') &&
  canonicalDisclosureCss.includes('.bub-group,.todo-section,.todo-event-group') &&
  canonicalDisclosureCss.includes('text-align:left!important'),
  'disclosure headers must preserve To Do geometry while allowing the full card to carry hover shading');
assert.ok(canonicalDisclosureCss.includes('background:rgba(120,130,150,.065)!important') &&
  canonicalDisclosureCss.includes('.bub-group.is-collapsed') &&
  canonicalDisclosureCss.includes('.todo-section.is-collapsed') &&
  canonicalDisclosureCss.includes('.todo-event-group.is-collapsed') &&
  canonicalDisclosureCss.includes('background:rgba(120,130,150,.09)!important'),
  'collapsed and actively pressed disclosure cards must use a subtle full-card grey shade');
assert.ok(!canonicalDisclosureCss.includes('79,124,255') &&
  canonicalDisclosureCss.includes('.bub-group-toggle:hover{background:transparent!important}') &&
  canonicalDisclosureCss.includes('background:transparent!important'),
  'disclosure cards must not use blue hover shading and their headers must remain transparent');
assert.ok(!disclosureAlignment.includes('.recent-open-summary') &&
  !disclosureAlignment.includes('.task-outcomes-summary') &&
  !canonicalDisclosureCss.includes('details.task-outcomes-disclosure') &&
  !canonicalDisclosureCss.includes('details.recent-open-disclosure'),
  'Home Task Outcomes and Recents must remain excluded from the disclosure styling changes');

const startupStyleStart = app.indexOf('<style id="lifelink-startup-auth-notifications">');
const startupStyleEnd = app.indexOf('</style>', startupStyleStart);
assert.ok(startupStyleStart >= 0 && startupStyleEnd > startupStyleStart,
  'the startup screen must retain its dedicated style block');
const startupCss = app.slice(startupStyleStart, startupStyleEnd);
assert.ok(startupCss.includes('@keyframes llStartupIndicatorTravel') &&
  startupCss.includes('animation:llStartupIndicatorTravel 1.15s linear infinite!important') &&
  startupCss.includes('transform:translate3d(-110%,0,0)') &&
  startupCss.includes('transform:translate3d(285%,0,0)'),
  'the startup loading indicator must continuously travel across the track while startup work is pending');
assert.ok(startupCss.includes('@media(prefers-reduced-motion:reduce)') &&
  startupCss.includes('body.rm .ll-startup-track i#ll-startup-progress') &&
  startupCss.includes('animation:none!important'),
  'the startup indicator must provide a stable reduced-motion state without hiding the loading signal');
