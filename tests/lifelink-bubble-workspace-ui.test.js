const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.join(__dirname, '..');
const html = fs.readFileSync(path.join(root, 'index.html'), 'utf8');
const worker = fs.readFileSync(path.join(root, 'service-worker.js'), 'utf8');
const engine = fs.readFileSync(path.join(root, 'lifelink-bubble-engine.js'), 'utf8');
const moduleSource = fs.readFileSync(path.join(root, 'lifelink-bubble-workspace.js'), 'utf8');
const homeStart = html.indexOf('function bubbleGroup(group,index){');
const homeEnd = html.indexOf('function taskAiLogHtml(task){', homeStart);
const pageStart = html.indexOf('function renderTaskBubblePage(taskId){');
const pageEnd = html.indexOf('function openTaskFocusWorkspace(', pageStart);
assert.ok(homeStart >= 0 && homeEnd > homeStart, 'Home Bubble cards must have an independently testable renderer');
assert.ok(pageStart >= 0 && pageEnd > pageStart, 'Home and WebView2 must share the same expanded Bubble route renderer');
const home = html.slice(homeStart, homeEnd);
const statsStart = html.indexOf('function taskStatsHtml(){');
const statsEnd = html.indexOf("\ndocument.addEventListener('toggle'", statsStart);
assert.ok(statsStart >= 0 && statsEnd > statsStart, 'Home task statistics must expose the active Bubble accordion renderer.');
const homeStats = html.slice(statsStart, statsEnd);
assert.ok(homeStats.includes('class="todo-section') && homeStats.includes('data-a="todoSection" data-i="bubbles"'),
  'Home Active task bubbles must use the same accordion section and button control as the To Do page');
assert.ok(homeStats.includes('todo-section-body task-bubbles-content'),
  'Home must keep all existing Bubble cards, suggestions, bookmarks and New task action inside the shared section body');
const page = html.slice(pageStart, pageEnd);
const scriptOrder = [
  html.indexOf('<script src="./lifelink-bubble-workspace.js"></script>'),
  html.indexOf('<script src="./lifelink-bubble-engine.js"></script>')
];
assert.ok(scriptOrder[0] >= 0 && scriptOrder[0] < scriptOrder[1],
  'Bubble workspace helpers must load before the Bubble engine can trigger an initial render');

assert.ok(home.includes('Linked Resources:'), 'Home Bubble cards must label the shared Linked Resources container');
assert.ok(!home.includes('bub-task-row') && !home.includes('task-bubble-task-list'), 'Home must not append the superseded task-row renderer beneath the definitive Bubble card');
assert.ok(home.includes('bubblecollapse'), 'The Home Bubble header must toggle expansion and collapse');
const homeHeaderStyles = Array.from(html.matchAll(/\.bub-group-head-row\{([^}]*)\}/g), match => match[1]);
const cleanHomeHeaderStyle = homeHeaderStyles.find(style => /cursor:pointer/.test(style) && /border:0!important/.test(style));
assert.ok(cleanHomeHeaderStyle, 'Home Bubble must retain a clickable header without a separate annotation border');
assert.doesNotMatch(cleanHomeHeaderStyle, /border[^;]*(?:dotted|dashed)/i, 'Home Bubble must not display annotation-style dotted or dashed region boundaries');
assert.ok(html.includes('position:absolute!important'), 'Switch Tasks must overlap the right edge of the expanded workspace on desktop');
assert.ok(html.includes('.task-bubble-page-head{') && html.includes('position:static!important;top:auto!important;left:auto!important;transform:none!important;'), 'Expanded Bubble header must be isolated from the global fixed navigation header styles');
assert.ok(html.includes('.task-bubble-resource-panel>header{') && html.includes('width:auto!important;max-width:none!important;z-index:auto!important;'), 'Resource panel headers must remain in normal document flow');
assert.ok(html.includes('.bubble-home-linked{display:grid;grid-template-columns:minmax(0,1fr)'),
  'Home Links and Calendar Events must stack in one shared Linked Resources container');
for (const feature of [
  'bubble-home-linked', 'bubble-home-panel', 'bubble-home-actions',
  'bubbleCompleteGroup', 'bubbleDismissGroup', 'bubbleAIOrganise',
  'bubbleLinkEvent', 'Focus workspace'
]) assert.ok(home.includes(feature), 'Home Bubble view must provide ' + feature);

for (const feature of [
  'task-bubble-layout', 'task-bubble-progress-track', 'task-bubble-progress-fill',
  'task-bubble-notes-toolbar', 'bubble-note-body', 'note-ink-canvas',
  'task-bubble-resources-grid', 'Links &amp; Apps', 'Calendar',
  'task-bubble-switcher', 'Switch Tasks', 'bubbleUndoGroup',
  'bubbleCompleteGroup', 'bubbleDismissGroup'
]) assert.ok(page.includes(feature), 'Expanded Bubble must provide ' + feature);
assert.ok(!page.includes('Tasks in this Bubble') && !page.includes('task-bubble-task-row'), 'Expanded Bubble must not render the superseded standalone task list');
assert.ok(!html.includes('task-bubble-task-row'), 'The obsolete task-row component must have no remaining stylesheet rules or render paths');

for (const action of [
  'bubbleCompleteGroup:()=>lifeLinkBubbleCompleteGroup',
  'bubbleDismissGroup:()=>lifeLinkBubbleDismissGroup',
  'bubbleUndoGroup:()=>lifeLinkBubbleUndoGroup',
  'bubbleAIOrganise:()=>lifeLinkBubbleAIOrganise',
  'bubbleToggleItem:()=>',
  'bubbleReplaceResource:()=>',
  'bubbleReplaceEvent:()=>',
  'bubbleNoteMode:()=>'
]) assert.ok(html.includes(action), 'Bubble controls must have a live action handler: ' + action);

assert.match(moduleSource, /function progress\(/, 'the shared module must compute Bubble progress');
assert.match(moduleSource, /function ensureNote\(/, 'Bubble notes must be created and reused through shared state');
assert.match(moduleSource, /function recordUndo\(/, 'group actions must capture an undo snapshot');
assert.ok(html.includes("function lifeLinkBubbleDeleteUndoTask(taskId,bubbleId)"),
  "dismissed tasks must have an explicit permanent-delete path");
assert.ok(html.includes("bubbleDeleteUndoTask:()=>lifeLinkBubbleDeleteUndoTask"),
  "archived Home and expanded task rows must expose permanent deletion");
assert.ok(html.includes("lifeLinkBubblePrepareProviderUndo(snapshot,entry.outcome)"),
  "Undo must prepare provider-specific task restoration before queueing the restored task");
assert.ok(html.includes("Keep Google pendingDeletes intact") && html.includes("Preserve Microsoft pendingDeletes as well"),
  "Undo must preserve provider delete queues so the old remote task is deleted before a restored task is recreated");
assert.ok(html.includes("link.taskId='';link.remoteDeleted=true;"),
  "Undo after a dismissal must clear deleted provider IDs so restored tasks are created under fresh remote IDs");
assert.ok(html.includes("Linked Resources:"),
  "the Home Bubble card must show the shared Linked Resources container");
assert.match(html, /workspace\.recordUndo\(S,key,'completed'/,
  'Bubble completion must create an undo snapshot before mutating tasks');
assert.match(html, /workspace\.recordUndo\(S,key,'dismissed'/,
  'Bubble dismissal must create an undo snapshot before removing tasks');
assert.match(html, /LifeLinkBubbleWorkspace\?\.discardUndoForTask\(S,taskId\)/,
  'permanent task deletion must remove that task from all Bubble undo snapshots');
assert.match(html, /workspace\.ensureNote\(S,bubbleId,title/,
  'Bubble notes must be real Notes-tab records associated by Bubble ID');
assert.match(worker, /const VERSION = "v49-adaptive-ai-governance"/,
  'the offline app shell must advance its cache when native popup glass materials change');
assert.match(worker, /new URL\("lifelink-bubble-workspace\.js", APP_BASE\)\.href/,
  'the Bubble workspace module must be available to offline and installed clients');
assert.match(worker, /new URL\("lifelink-ai-governance\.js", APP_BASE\)\.href/,
  'the AI governance module must be available to offline and installed clients');
for (const declaration of [
  '.task-bubble-layout', '.task-bubble-switcher', '.task-bubble-resources-grid',
  '.bubble-home-linked', '@media(max-width:620px)'
]) assert.ok(html.includes(declaration), 'Bubble responsive styles must include ' + declaration);

assert.match(html, /For both Complete &amp; Dismiss unless deleted/, 'Expanded header must explain Undo coverage');
assert.match(html, /\.task-bubble-page\{text-align:left\}/, 'Bubble text must default to left alignment.');
assert.match(html, /To-do list link for floating Island, made from AI/, 'Progress must use the floating Island todo-link wording from the picture');
assert.match(html, /<button type="button" class="btn" data-a="edit"/, 'Expanded header must retain Edit');

assert.doesNotMatch(page, /task-bubble-more-actions|bubbleRename|bubbleMerge|>More</,
  'The expanded Bubble must not display unpictured More, Rename or Merge controls.');
assert.doesNotMatch(page, /Open Notes tab|Focus workspace|bubbleLinkResource|bubbleAddResource|bubbleLinkEvent|bubbleCreateEvent|bubbleReplaceResource|bubbleUnlinkResource|bubbleReplaceEvent|bubbleUnlinkEvent/,
  'The expanded Bubble must not display unpictured shortcut, resource-creation or per-item action buttons.');
assert.match(page, /To-do list link for floating Island, made from AI/,
  'Progress must show the floating Island todo-list link from the reference.');
assert.doesNotMatch(page, /AI Organise|active tasks ·|linked items complete/,
  'Progress must not add unpictured counts or an AI Organise button.');
assert.doesNotMatch(page, /bubble-note-title|noteInkTool|bubbleNoteInkUndo|bubbleNoteInkClear/,
  'Notes must not add unpictured title or handwriting-toolbar controls.');
assert.doesNotMatch(page, /Switch without leaving/,
  'Switch Tasks must not add unpictured helper copy.');
assert.doesNotMatch(home, /bubbleLinkResource|bubbleAddResource|bubbleToggleItem|bubbleReplaceResource|bubbleUnlinkResource|>Undo</,
  'Home Bubbles must show only the picture-specified controls and linked item names.');
console.log('LifeLink Home and expanded Bubble workspace reference layout, action wiring and offline assets passed.');
