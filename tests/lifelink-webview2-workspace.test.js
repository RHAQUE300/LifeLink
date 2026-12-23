const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');

const root = path.resolve(__dirname, '..');
const xaml = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/MainWindow.xaml'), 'utf8');
const host = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/MainWindow.xaml.cs'), 'utf8');
const app = fs.readFileSync(path.join(root, 'index.html'), 'utf8');

assert.match(xaml, /x:Name="LifeLinkView"/, 'the LifeLink shell WebView2 must remain mounted');
assert.match(xaml, /x:Name="AppView"/, 'the primary website WebView2 must remain mounted');
assert.match(xaml, /x:Name="BrowserWorkspaceGrid"[^>]*AllowDrop="True"[^>]*DragOver="WorkspaceGrid_DragOver"[^>]*Drop="WorkspaceGrid_Drop"/,
  'the native workspace must accept app and pane drops');
assert.match(xaml, /x:Name="AppRailPanel"/, 'the scrollable app rail must exist');
assert.match(xaml, /x:Name="AppHomeBar"[^>]*Visibility="Collapsed"/, 'the duplicate native home strip must stay hidden so the real homepage header remains the only header');
assert.match(xaml, /x:Name="BrowserWorkspaceGrid" Margin="0"/, 'WebView2 content must begin directly beneath the visible homepage header without a fake titlebar gap');
assert.match(xaml, /x:Key="OpenWindowCardButton"/, 'Open Windows cards must use the rounded card template');
assert.match(xaml, /CornerRadius="28" Background="#DDF2F5FA"/, 'the Open Windows rail must use softer outer corners');
assert.match(xaml, /x:Name="AppHomeBar"/, 'the revealable LifeLink top bar must exist');
assert.match(xaml, /Click="ToggleBottomBar_Click"/, 'the top bar must expose the bottom-bar toggle');
assert.match(xaml, /x:Name="AppBottomBar"[^>]*IsHitTestVisible="False"[^>]*Visibility="Collapsed"/,
  'the bottom bar overlay must allow interaction with the real LifeLink bar underneath');
assert.match(xaml, /x:Name="AppBottomBarBlurImage"/, 'the bottom overlay must use its own localized blur crop');
assert.match(xaml, /x:Name="AppRailBlurImage"/, 'the rail must use its own localized blur crop');
assert.match(xaml, /x:Name="AppToolbarBlurImage"/, 'the toolbar must use a localized blur crop');
assert.match(xaml, /<Grid\.ColumnDefinitions>[\s\S]*?<Image x:Name="AppToolbarBlurImage"/,
  'toolbar grid property elements must be declared before visual children');

assert.match(host, /private const int MaxWorkspacePanes = 4;/, 'the native workspace pane cap must be explicit');
assert.match(host, /new WebView2CompositionControl\s*\{/, 'split panes must create independent WebView2 controls');
assert.match(host, /private async Task<WorkspacePane> CreateWorkspacePaneAsync/, 'pane creation must initialize independent controls');
assert.match(host, /private WorkspacePane CreateWorkspacePaneShell/, 'native workspace panes must have a dedicated content shell');
const paneShell = host.slice(host.indexOf('private WorkspacePane CreateWorkspacePaneShell'), host.indexOf('private async Task<WorkspacePane> CreateWorkspacePaneAsync'));
assert.doesNotMatch(paneShell, /Close this website window|close\.Click|header\.Children\.Add/, 'each website pane must not create a second window titlebar or close strip');
assert.match(paneShell, /CornerRadius = new CornerRadius\(18\)/, 'website pane clipping must remain softly rounded');
assert.match(host, /const double top = 76;/, 'the WebView2 pane must sit below the actual LifeLink homepage header');
assert.match(host, /frame\.MouseMove \+= WorkspacePaneHeader_MouseMove/, 'pane drag-to-arrange must remain available without a separate titlebar');
assert.match(host, /private void CloseWorkspacePane\(WorkspacePane pane\)/, 'each pane must have an independent close path');
assert.match(host, /private void ConfigureAppView\(WorkspacePane pane\)/, 'navigation must be configured per pane');
assert.match(host, /private void App_NavigationStarting\(WorkspacePane pane, CoreWebView2NavigationStartingEventArgs e\)/,
  'navigation interception must preserve pane identity');
assert.match(host, /ActiveAppCore\?\.GoBack\(\)|ActiveAppCore!\.GoBack\(\)/,
  'Back must target the active pane');
assert.match(host, /ActiveAppCore\.GoForward\(\)/, 'Forward must target the active pane');
assert.match(host, /ActiveAppCore\?\.Reload\(\)/, 'Refresh must target the active pane');
assert.match(host, /private void ImportWorkspaceAppCatalog\(JsonElement message\)/,
  'the app rail must load the LifeLink app catalog');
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
assert.match(host, /CapturePreviewAsync\(CoreWebView2CapturePreviewImageFormat\.Png/,
  'local backdrop crops must be captured from the LifeLink view');
assert.match(host, /new CroppedBitmap\(_lifeLinkBackdrop, new Int32Rect/,
  'overlay blur must use localized image crops');
assert.doesNotMatch(host, /AppOverlayScrim\.Visibility\s*=\s*Visibility\.Visible/,
  'the full-screen dim scrim must not be shown');

assert.match(host, /case "lifelink\.openWebWorkspace":/, 'the native task-workspace bridge must be handled');
assert.match(host, /case "lifelink\.webAppCatalog":/, 'the native app-rail catalog bridge must be handled');
assert.match(app, /type:"lifelink\.openWebWorkspace"/, 'Task Bubble Focus workspace must launch native WebView2 panes');
assert.match(app, /type:'lifelink\.webAppCatalog'/, 'My Apps and Recents must populate the native rail');

console.log('WebView2 workspace structure and bridge regression checks passed.');