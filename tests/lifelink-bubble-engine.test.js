const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

let saves = 0;
let browserLibraryRecords = [];
let appShelfRecords = [];
const window = {};
const context = {
  window, URL, Date, Math, JSON, String, Number, Array, Set, Map, Object,
  save: () => { saves++; },
  toast: () => {},
  openBrowser: () => true,
  lifeLinkBrowserLibraryRecords: () => browserLibraryRecords,
  appShelfRecords: () => appShelfRecords,
  console
};
window.window = window;
const resourceIndexSource = fs.readFileSync('lifelink-resource-index.js', 'utf8');
vm.runInNewContext(resourceIndexSource, context);
const engineSource = fs.readFileSync('lifelink-bubble-engine.js', 'utf8');
vm.runInNewContext(engineSource, context);
const engine = window.LifeLinkBubbleEngine;
assert.ok(engine, 'Bubble Engine API must initialise');

const quicklinkAppHtml = fs.readFileSync('index.html', 'utf8');
assert.ok(quicklinkAppHtml.includes("id:String(link.id||link.u||link.url||index)"),
  'the full Resource Index snapshot must use the same raw stable quicklink item ID as the Bubble Engine');
const now = Date.now();
const dayOffset = days => {
  const date = new Date();
  date.setDate(date.getDate() + days);
  return date.getFullYear() + '-' + String(date.getMonth() + 1).padStart(2, '0') + '-' + String(date.getDate()).padStart(2, '0');
};

const quicklinkState = {
  p: { automaticBubbles: false }, tasks: [], events: [],
  links: [{ id: 'quicklink-1', t: 'School portal', u: 'https://school.example/portal' }],
  pageProgress: [], recentlyOpened: [], customApps: [], apps: [], bubbles: [],
  resources: [], bubbleSuggestions: [], resourcePreferences: {},
  bubbleEngine: { version: 1, lastReconciledAt: 0 }
};
engine.bindState(quicklinkState);
engine.reconcile(quicklinkState);
const indexedQuicklink = quicklinkState.resources.find(item => item.url === 'https://school.example/portal');
assert.ok(indexedQuicklink, 'LifeLink quicklinks must enter the shared Resource Index');
assert.equal(indexedQuicklink.sourceObservations.filter(item => item.sourceId === 'lifelink:quicklinks').length, 1,
  'Bubble Engine and Resource Index must use the same quicklink source identity');
window.LifeLinkResourceIndex.syncSource(quicklinkState, 'lifelink:quicklinks', 'quicklink', [
  { id: 'quicklink-1', title: 'School portal', url: 'https://school.example/portal' }
]);
assert.equal(indexedQuicklink.sourceObservations.filter(item => item.sourceId === 'lifelink:quicklinks').length, 1,
  'a full quicklink snapshot must update the existing observation instead of creating an oscillating duplicate: ' +
  JSON.stringify({ sourceRefs: indexedQuicklink.sourceRefs, observations: indexedQuicklink.sourceObservations }));
const state = {
  p: { automaticBubbles: true },
  tasks: [
    { id: 't1', title: 'Submit science project', sid: 'same-source', createdAt: now - 1000, links: [] },
    { id: 't2', title: 'Prepare science project draft', sid: 'same-source', createdAt: now - 500, links: [] },
    { id: 't3', title: 'Study chemistry', createdAt: now - 250, links: [] }
  ],
  events: [
    { id: 'e1', title: 'Chemistry revision session', date: dayOffset(1), description: 'Review chemistry notes' },
    { id: 'e2', title: 'Dentist appointment', date: dayOffset(2), description: 'Routine check-up' },
    { id: 'e3', title: 'Old Chemistry practice session', date: dayOffset(-1), description: 'Chemistry revision' },
    { id: 'e4', title: 'Chemistry lab preparation', date: dayOffset(5), description: 'Chemistry experiments and revision' }
  ],
  links: [
    { id: 'l1', t: 'Science portal', u: 'https://school.example/science' },
    { id: 'l2', t: 'Chemistry revision notes', u: 'https://school.example/chemistry-notes' },
    ...Array.from({ length: 14 }, (_, index) => ({
      id: 'chemistry-resource-' + (index + 1),
      t: 'Chemistry extra study source ' + (index + 1),
      u: 'https://study.example/chemistry-' + (index + 1)
    }))
  ],
  pageProgress: [], customApps: [], apps: [],
  bubbles: [], resources: [], bubbleSuggestions: [], resourcePreferences: {},
  bubbleEngine: { version: 1, lastReconciledAt: 0 }
};
engine.bindState(state);
assert.equal(engine.reconcile(state), true);
assert.equal(state.bubbles.length, 2, 'each distinct activity must receive its own Task Bubble');
assert.equal(state.tasks[0].autoBubbleId, state.tasks[1].autoBubbleId);
assert.equal(engine.taskGroups(state.tasks).length, 2);
assert.equal(state.bubbleSuggestions.length, 0, 'resource links must not wait for manual approval');
const chemistryBubble = state.bubbles.find(bubble => (bubble.taskIds || []).includes('t3'));
assert.ok(chemistryBubble, 'chemistry task must receive its own Bubble');
const chemistryEvent = state.events.find(event => event.id === 'e1');
assert.ok(Array.isArray(chemistryEvent.bubbleIds) && chemistryEvent.bubbleIds.includes(chemistryBubble.id),
  'calendar event records must persist their Bubble relationship');
assert.ok(engine.eventsForBubble(chemistryBubble.id).some(event => event.id === chemistryEvent.id),
  'related calendar events must link automatically to the matching Bubble');
assert.ok(engine.eventsForBubble(chemistryBubble.id).some(event => event.id === 'e4'),
  'every matching future calendar event must be linked automatically, not just one event');
assert.ok(!engine.eventsForBubble(chemistryBubble.id).some(event => event.id === 'e2'),
  'unrelated calendar events must not be linked');
assert.ok(!engine.eventsForBubble(chemistryBubble.id).some(event => event.id === 'e3'),
  'past calendar events must never appear as Bubble links');
assert.ok(!state.events.find(event => event.id === 'e3').bubbleIds?.length,
  'past calendar event relationships must be removed during reconciliation');
assert.equal(engine.eventIsPast(state.events.find(event => event.id === 'e3')), true);
assert.equal(engine.eventIsPast(state.events.find(event => event.id === 'e1')), false);
const twoMinutesAgo = new Date(Date.now() - 2 * 60 * 1000);
const pastTime = String(twoMinutesAgo.getHours()).padStart(2, '0') + ':' + String(twoMinutesAgo.getMinutes()).padStart(2, '0');
assert.equal(engine.eventIsPast({ date: dayOffset(0), time: pastTime }), true,
  'same-day calendar events must stop linking after their scheduled time, not only at midnight');
const resource = state.resources.find(item => item.title === 'Chemistry revision notes');
assert.ok(resource, 'quick links must be indexed as resources');
assert.ok(Array.isArray(resource.sourceObservations) && resource.sourceObservations.some(item => item.status === 'present'),
  'Bubble Engine resource collection must persist a source observation in the shared Resource Index');
assert.ok(state.resourceIndex.sources['lifelink:quicklinks'],
  'quicklinks must share one stable source record instead of creating one source per individual link');
const quicklinkObservation = resource.sourceObservations.find(item => item && item.sourceId === 'lifelink:quicklinks');
assert.ok(quicklinkObservation && resource.sourceRefs.includes(quicklinkObservation.key),
  'Bubble Engine sourceRefs must match the exact canonical sourceId:itemId key used by Resource Index observations');
assert.ok(!resource.sourceRefs.includes('l2'),
  'new Bubble Engine resource records must not mix raw item IDs with canonical source observation keys');
assert.equal(Object.keys(state.resourceIndex.sources).filter(key => key.startsWith('quicklink:')).length, 0,
  'individual quicklink IDs must remain source item identities, not proliferate source records');
assert.ok(engine.resourcesForBubble(chemistryBubble.id).some(item => item.id === resource.id),
  'related resources must be linked automatically to the matching Bubble');
assert.equal(engine.resourcesForBubble(chemistryBubble.id).length, 15,
  'a Bubble must expose every relevant linked resource rather than truncating the list');
assert.equal(engine.linkEventToBubble('e2', chemistryBubble.id), true, 'manual event linking must be available');
assert.equal(engine.linkEventToBubble('e3', chemistryBubble.id), false, 'manual links must reject past calendar events');
assert.equal(engine.unlinkEventFromBubble('e2', chemistryBubble.id), true, 'manual event unlinking must be available');
engine.reconcile(state);
assert.ok(!engine.eventsForBubble(chemistryBubble.id).some(event => event.id === 'e2'),
  'automatic reconciliation must respect manual unlink overrides');
assert.equal(engine.linkResourceToBubble(resource.id, chemistryBubble.id), true, 'manual resource linking must be available');
assert.equal(engine.unlinkResourceFromBubble(resource.id, chemistryBubble.id), true, 'manual resource unlinking must be available');
engine.reconcile(state);
assert.ok(!engine.resourcesForBubble(chemistryBubble.id).some(item => item.id === resource.id),
  'automatic reconciliation must respect manual resource unlink overrides');

assert.equal(engine.recordResourceInteraction(resource.id, 'opened'), true);
assert.equal(engine.recordResourceInteraction(resource.id, 'accepted'), true);
assert.equal(state.resourcePreferences[engine.resourcePreferenceKey(resource)].accepted, 1);
assert.ok(saves > 0, 'learning and resource interactions must persist through LifeLink save');

const manualOnlyState = {
  p: { automaticBubbles: false },
  tasks: [{ id: 'manual-task', title: 'Chemistry assignment', links: [] }],
  events: [{ id: 'manual-event', title: 'Chemistry assignment due', date: dayOffset(3) }],
  links: [], pageProgress: [], customApps: [], apps: [], bubbles: [], resources: [],
  bubbleSuggestions: [], resourcePreferences: {}, bubbleEngine: { version: 1, lastReconciledAt: 0 }
};
engine.bindState(manualOnlyState);
engine.reconcile(manualOnlyState);
const manualGroup = engine.taskGroups(manualOnlyState.tasks)[0];
assert.ok(manualGroup, 'a task group must remain visible when automatic Bubble generation is disabled');
assert.equal(engine.linkEventToBubble('manual-event', manualGroup.key), true,
  'manual linking must create the missing Bubble record when a visible group has no persisted record');

const recentOnlyState = {
  p: { automaticBubbles: true },
  tasks: [{ id: 'recent-task', title: 'Revise chemistry for HSC', notes: 'Review chemistry concepts', createdAt: now, links: [] }],
  events: [], links: [], pageProgress: [],
  recentlyOpened: [{ id: 'recent-1', name: 'Chemistry revision notes', url: 'https://chemistry.example/revision' }],
  customApps: [], apps: [], bubbles: [], resources: [], bubbleSuggestions: [],
  resourcePreferences: {}, bubbleEngine: { version: 1, lastReconciledAt: 0 }
};
engine.bindState(recentOnlyState);
assert.equal(engine.reconcile(recentOnlyState), true, 'recent websites must enter the Resource Index during Bubble reconciliation');
const recentBubble = engine.taskGroups(recentOnlyState.tasks)[0];
assert.ok(engine.resourcesForBubble(recentBubble.key).some(item => item.url === 'https://chemistry.example/revision'),
  'a relevant recently opened website must attach to an existing Bubble');

const appHtml = fs.readFileSync('index.html', 'utf8');
assert.ok(appHtml.includes("bubbleLinkResource:()=>") && appHtml.includes("engine.reconcile(S);engine.ensureBubble?.(key)"),
  'the Bubble Link resource action must reconcile and materialise its visible Bubble before showing choices');
assert.ok(appHtml.includes("bubbleLinkEvent:()=>") && appHtml.includes("!engine.eventIsPast(item)"),
  'the Bubble Link event action must filter expired events before offering them');
assert.ok(appHtml.includes("value:String(item.id),label:String(item.title||item.url)") &&
  appHtml.includes("const id=String(data.resource||'')"),
  'manual Bubble resource links must submit a stable resource ID rather than parsing a display label');
assert.ok(appHtml.includes("const id=String(data.event||'')") &&
  appHtml.includes("engine.linkEventToBubble(id,key)"),
  'manual Bubble event links must submit a stable event ID');
assert.ok(appHtml.includes("bubbleWindow:selectedApp.bubbleWindow===true") &&
  appHtml.includes("bubbleId:String(selectedApp.bubbleId||'')") &&
  appHtml.includes("bubbleName:String(selectedApp.bubbleName||'')"),
  'Bubble resource opens must carry their Bubble identity into the native WebView2 host');
assert.ok(appHtml.includes("function calendarMergeDuplicateExternalEvents()") &&
  appHtml.includes("if(calendarMergeDuplicateExternalEvents())save();"),
  'connector duplicates must be reconciled before any authenticated view renders');
assert.ok(appHtml.includes("calendarRemoteEventIsRepresented(e)") &&
  appHtml.includes("calendarRemoteEventIsRepresented(event)"),
  'Calendar and To Do must hide remote connector copies already represented by one LifeLink event');
assert.ok(appHtml.includes("class=\"todo-style-select\"") &&
  appHtml.includes("#modal-card .todo-style-select"),
  'modal dropdowns must use the To Do select styling');

assert.ok(appHtml.includes("task:(id)=>renderTaskBubblePage(id)"),
  'task links from Bubbles must open the dedicated Task Bubble detail page');
assert.ok(appHtml.includes("function taskBubblePageLinkGroups(tasks,resources,events=[]") &&
  appHtml.includes("function taskBubbleEventLinks(event)") &&
  appHtml.includes('class="task-bubble-link-group"') &&
  appHtml.includes('data-a="taskBubbleOpenLink"'),
  'the Bubble Links section must group task, website and Calendar links into collapsible host groups'); 
assert.ok(appHtml.includes("event?.onlineMeeting?.joinUrl") && appHtml.includes("event?.webLink") &&
  appHtml.includes("taskBubblePageLinkGroups(tasks,resources,events)"),
  'Calendar web links, meeting links and attachments must be represented in the Bubble Links section');
assert.ok(appHtml.includes("openInNewPane:true") &&
  appHtml.includes("function taskBubbleIdForTask(task)"),
  'old and newly added task links must open in an independent Bubble-aware WebView2 pane');
assert.match(engineSource, /openInNewPane:\s*true/,
  'resource opens from the collapsed Bubble card must use the same independent WebView2 pane path');
assert.match(engineSource, /openExternal:\s*options\?\.openExternal\s*===\s*true/,
  'Bubble resource opens must preserve the explicit Ctrl+Shift external-browser override');
assert.ok(appHtml.includes("function renderTaskBubblePage(taskId)") &&
  appHtml.includes("const linkCount=linkGroups.reduce"),
  'the Task Bubble page must show its full linked resource list');


assert.ok(appHtml.includes("engine.openResource(id,{bubbleId:key,bubbleName:taskBubbleNameForId(key)})") &&
  appHtml.includes("Resource linked to Bubble and opened in WebView2."),
  'a resource newly linked to a Bubble must immediately open in an independent native WebView2 pane');
assert.ok(appHtml.includes("links.forEach((link,index)=>openBrowser(link.url") &&
  appHtml.includes("Calendar event linked and its links opened in WebView2."),
  'newly linked calendar meeting and event URLs must open in independent Bubble panes');
assert.ok(appHtml.includes("data-bubble-name=\"'+esc(title)+'\"") &&
  appHtml.includes("function taskBubbleNameForId(bubbleId)"),
  'individual Bubble link controls must preserve their Bubble label into the side pane');
assert.match(engineSource, /bubbleName:\s*String\(options\?\.bubbleName\s*\|\|\s*"Task Bubble"\)/,
  'resource opens must preserve the human-readable Bubble name as well as its ID');

assert.ok(appHtml.includes('data-a="bubbleRename"') && appHtml.includes("engine.renameBubble(key,name)"),
  'the Task Bubble page must expose a working rename action');
assert.ok(appHtml.includes('data-a="bubbleMerge"') && appHtml.includes("engine.mergeBubbles(key,target)"),
  'the Task Bubble page must expose a working merge action');
assert.ok(!appHtml.includes('data-a="bubbleSplitTask"'),
  'the definitive Bubble workspace must not reintroduce the superseded split action from legacy task rows');
assert.ok(engineSource.includes('splitTaskFromBubble'),
  'the underlying task-splitting engine operation remains available without rendering legacy Bubble controls');

const legacyResourceState = {
  p: { automaticBubbles: false },
  tasks: [{ id: 'legacy-task', title: 'Legacy chemistry guide', links: [
    { id: 'legacy-link', t: 'Legacy chemistry guide', u: 'https://legacy.example/chemistry' }
  ] }],
  events: [], links: [], pageProgress: [], customApps: [], apps: [],
  bubbles: [], resources: [{
    id: 'legacy-resource-id', url: 'https://legacy.example/chemistry',
    title: 'Legacy chemistry guide', bubbleIds: ['legacy-bubble'], taskIds: ['legacy-task']
  }],
  bubbleSuggestions: [], resourcePreferences: {}, bubbleEngine: { version: 1, lastReconciledAt: 0 }
};
engine.bindState(legacyResourceState);
engine.reconcile(legacyResourceState);
assert.equal(legacyResourceState.resources.length, 1,
  'Bubble reconciliation must not duplicate a legacy resource when its URL is already indexed');
assert.equal(legacyResourceState.resources[0].id, 'legacy-resource-id',
  'Bubble reconciliation must preserve the original resource identity');
assert.deepEqual(Array.from(legacyResourceState.resources[0].bubbleIds), ['legacy-bubble'],
  'legacy Bubble links must survive Resource Index reconciliation');


const browserOnlyState = {
  p: { automaticBubbles: true },
  tasks: [{ id: 'browser-task', title: 'Revise chemistry concepts for HSC', notes: 'Chemistry revision' }],
  events: [], links: [], pageProgress: [], recentlyOpened: [], customApps: [], apps: [],
  bubbles: [], resources: [], bubbleSuggestions: [], resourcePreferences: {}, bubbleEngine: { version: 1, lastReconciledAt: 0 }
};
browserLibraryRecords = [
  { id: 'browser-bookmark-1', kind: 'bookmark', title: 'Chemistry revision notes', url: 'https://study.example/chemistry-revision', sourceBrowser: 'Edge', sourceProfile: 'Personal' },
  { id: 'browser-secret-1', kind: 'credential', title: 'Chemistry login', url: 'https://study.example/login', sourceBrowser: 'Edge', sourceProfile: 'Personal' }
];
engine.bindState(browserOnlyState);
engine.reconcile(browserOnlyState);
assert.ok(browserOnlyState.resources.some(item => item.url === 'https://study.example/chemistry-revision'),
  'imported browser bookmarks must enter the shared Resource Index and attach to matching activity Bubbles');
assert.ok(!browserOnlyState.resources.some(item => item.url === 'https://study.example/login'),
  'credentials and protected browser records must never enter the Resource Index');


const ambiguousState = {
  p: { automaticBubbles: true },
  tasks: [{ id: 'ambiguous-task', title: 'Prepare chemistry assignment', notes: '' }],
  events: [], links: [{ id: 'ambiguous-link', t: 'Study guide', u: 'https://resources.example/chemistry-overview' }],
  pageProgress: [], recentlyOpened: [], customApps: [], apps: [],
  bubbles: [], resources: [], bubbleSuggestions: [], resourcePreferences: {}, bubbleEngine: { version: 1, lastReconciledAt: 0 }
};
engine.bindState(ambiguousState);
engine.reconcile(ambiguousState);
assert.equal(ambiguousState.bubbleSuggestions.length, 1,
  'a low-confidence one-topic resource match must become a reviewable Bubble suggestion rather than an automatic link');
const pendingSuggestion = ambiguousState.bubbleSuggestions[0];
assert.equal(pendingSuggestion.status, 'pending');
assert.equal(engine.acceptSuggestion(pendingSuggestion.id), true,
  'the user must be able to accept a suggested resource-to-Bubble relationship');
assert.equal(pendingSuggestion.status, 'accepted');
assert.ok(engine.resourcesForBubble(pendingSuggestion.bubbleId).some(item => item.id === pendingSuggestion.resourceId),
  'accepting a suggestion must persist the many-to-many resource/Bubble link');

// Exercise the manual Bubble operations exposed by the Task Bubble page.
const manualState = {
  p: { automaticBubbles: true },
  tasks: [
    { id: 'manual-one', title: 'Plan mathematics assignment', sid: 'manual-maths', createdAt: now - 2000, links: [] },
    { id: 'manual-two', title: 'Research mathematics assignment', sid: 'manual-maths', createdAt: now - 1000, links: [] },
    { id: 'manual-three', title: 'Draft history essay', sid: 'manual-history', createdAt: now, links: [] }
  ],
  events: [], links: [], pageProgress: [], recentlyOpened: [], customApps: [], apps: [],
  bubbles: [], resources: [], bubbleSuggestions: [], resourcePreferences: {},
  bubbleEngine: { version: 1, lastReconciledAt: 0 }
};
engine.bindState(manualState);
engine.reconcile(manualState);
const mathsBubble = manualState.bubbles.find(item => (item.taskIds || []).includes('manual-one'));
const historyBubble = manualState.bubbles.find(item => (item.taskIds || []).includes('manual-three'));
assert.ok(mathsBubble && historyBubble && mathsBubble.id !== historyBubble.id,
  'manual management fixture must begin with two distinct automatic Bubbles');
const soloResource = {
  id: 'manual-resource-solo', title: 'Maths worksheet', url: 'https://manual.example/worksheet',
  taskIds: ['manual-two'], bubbleIds: [mathsBubble.id]
};
const sharedResource = {
  id: 'manual-resource-shared', title: 'Maths course outline', url: 'https://manual.example/course',
  taskIds: ['manual-one', 'manual-two'], bubbleIds: [mathsBubble.id]
};
const soloEvent = {
  id: 'manual-event-solo', title: 'Maths worksheet review', date: dayOffset(3),
  taskId: 'manual-two', bubbleIds: [mathsBubble.id]
};
const sharedEvent = {
  id: 'manual-event-shared', title: 'Maths assignment planning', date: dayOffset(4),
  taskIds: ['manual-one', 'manual-two'], bubbleIds: [mathsBubble.id]
};
manualState.events.push(soloEvent, sharedEvent);
mathsBubble.eventIds = [soloEvent.id, sharedEvent.id];
manualState.resources.push(soloResource, sharedResource);
mathsBubble.resourceIds = [soloResource.id, sharedResource.id];
assert.equal(engine.renameBubble(mathsBubble.id, 'Maths focus'), true,
  'users must be able to rename a Bubble');
assert.equal(mathsBubble.title, 'Maths focus');
assert.equal(mathsBubble.titleManual, true);
const splitId = engine.splitTaskFromBubble(mathsBubble.id, 'manual-two');
assert.ok(splitId && splitId !== mathsBubble.id,
  'a task in a multi-task Bubble must be separable into its own Bubble');
assert.deepEqual(Array.from(mathsBubble.taskIds), ['manual-one']);
assert.equal(manualState.tasks.find(item => item.id === 'manual-two').autoBubbleId, splitId);
assert.deepEqual(Array.from(soloResource.bubbleIds), [splitId],
  'a resource used only by the separated task must move with that task');
assert.deepEqual(Array.from(sharedResource.bubbleIds).sort(), [mathsBubble.id, splitId].sort(),
  'a resource shared with tasks left behind must remain linked to both Bubbles');
assert.deepEqual(Array.from(soloEvent.bubbleIds), [splitId],
  'a Calendar event used only by the separated task must move to its new Bubble');
assert.deepEqual(Array.from(sharedEvent.bubbleIds).sort(), [mathsBubble.id, splitId].sort(),
  'a Calendar event shared with remaining tasks must remain linked to both Bubbles');
engine.reconcile(manualState);
assert.ok(manualState.bubbles.some(item => item.id === splitId),
  'manual split assignments must survive automatic reconciliation');
assert.deepEqual(Array.from(soloEvent.bubbleIds), [splitId],
  'Calendar event assignments must survive reconciliation without returning to the old Bubble');
assert.equal(engine.mergeBubbles(splitId, historyBubble.id), true,
  'users must be able to merge one Bubble into another');
assert.ok(!manualState.bubbles.some(item => item.id === splitId),
  'the source Bubble must be removed after a successful merge');
assert.ok(manualState.tasks.find(item => item.id === 'manual-two').bubbleIds.includes(historyBubble.id),
  'merged tasks must be reassigned to the destination Bubble');
assert.ok(soloResource.bubbleIds.includes(historyBubble.id),
  'resources belonging to a merged Bubble must follow it into the destination');
assert.ok(sharedResource.bubbleIds.includes(mathsBubble.id) && sharedResource.bubbleIds.includes(historyBubble.id),
  'resources still used by the source Bubble must retain that relationship after merging');
engine.reconcile(manualState);
assert.ok(historyBubble.taskIds.includes('manual-two') && historyBubble.taskIds.includes('manual-three'),
  'manual merge assignments must persist across subsequent reconciliation');
assert.equal(engine.renameBubble(historyBubble.id, 'Combined work'), true,
  'merged Bubbles must remain renameable');
assert.equal(historyBubble.title, 'Combined work');


const userGroupEvent = {
  id: 'manual-group-event',
  title: 'Chemistry revision session',
  date: dayOffset(2),
  taskIds: ['group-task-one']
};
const userGroupResource = {
  id: 'manual-group-resource',
  title: 'Chemistry worksheet',
  url: 'https://group.example/chemistry',
  taskIds: ['group-task-one'],
  bubbleIds: []
};
const userGroupState = {
  p: { automaticBubbles: false },
  tasks: [
    { id: 'group-task-one', title: 'Revise chemistry notes', links: [] },
    { id: 'group-task-two', title: 'Complete chemistry worksheet', links: [] },
    { id: 'group-task-three', title: 'Write history paragraph', links: [] }
  ],
  events: [userGroupEvent],
  links: [], pageProgress: [], recentlyOpened: [], customApps: [], apps: [],
  bubbles: [], resources: [userGroupResource], bubbleSuggestions: [], resourcePreferences: {},
  bubbleEngine: { version: 1, lastReconciledAt: 0, manualTaskAssignments: {} }
};
engine.bindState(userGroupState);
const userGroupId = engine.createManualGroup('Chemistry study', ['group-task-one', 'group-task-two', 'missing-task']);
assert.ok(userGroupId.startsWith('bubble:manual:'),
  'the user must be able to create a named, durable Bubble from selected tasks');
assert.equal(userGroupState.bubbles.length, 1,
  'manual grouping must not create unrelated automatic Bubbles while automatic grouping is disabled');
assert.deepEqual(Array.from(userGroupState.bubbles[0].taskIds).sort(),
  ['group-task-one', 'group-task-two'],
  'only existing selected tasks must be added to the user-created Bubble');
assert.ok(userGroupState.tasks.filter(task => ['group-task-one','group-task-two'].includes(task.id))
  .every(task => task.autoBubbleId === userGroupId),
  'each selected task must persist its user-managed Bubble assignment');
assert.ok(userGroupResource.bubbleIds.includes(userGroupId),
  'resources belonging to a selected task must follow it into the newly created Bubble');
assert.ok(userGroupEvent.bubbleIds.includes(userGroupId),
  'calendar events belonging to a selected task must follow it into the newly created Bubble');
engine.reconcile(userGroupState);
assert.equal(userGroupState.bubbles.length, 1,
  'user-created groups must survive reconciliation while automatic grouping is disabled');
assert.ok(engine.resourcesForBubble(userGroupId).some(resource => resource.id === userGroupResource.id));
assert.ok(engine.eventsForBubble(userGroupId).some(event => event.id === userGroupEvent.id));
assert.equal(engine.taskGroups(userGroupState.tasks).filter(group => group.key === userGroupId).length, 1,
  'the new manual Bubble must be used by the shared Task Bubble grouping renderer');
// Moving tasks out of an existing Bubble must not leave task-only resources
// or events behind, while shared items must remain linked to tasks left there.
const moveOldBubble = {
  id: 'bubble:manual:move-source', title: 'Existing group', manualManaged: true,
  autoGenerated: false, taskIds: ['move-one', 'move-two', 'stay-three'],
  resourceIds: ['move-resource-solo', 'move-resource-shared'],
  eventIds: ['move-event-solo', 'move-event-shared']
};
const moveSoloResource = {
  id: 'move-resource-solo', title: 'Selected task worksheet', url: 'https://move.example/solo',
  taskIds: ['move-one'], bubbleIds: [moveOldBubble.id]
};
const moveSharedResource = {
  id: 'move-resource-shared', title: 'Shared group resource', url: 'https://move.example/shared',
  taskIds: ['move-one', 'stay-three'], bubbleIds: [moveOldBubble.id]
};
const moveSoloEvent = {
  id: 'move-event-solo', title: 'Selected task event', date: dayOffset(3),
  taskId: 'move-one', bubbleIds: [moveOldBubble.id]
};
const moveSharedEvent = {
  id: 'move-event-shared', title: 'Shared group event', date: dayOffset(4),
  taskIds: ['move-one', 'stay-three'], bubbleIds: [moveOldBubble.id]
};
const moveState = {
  p: { automaticBubbles: false },
  tasks: [
    { id: 'move-one', title: 'Selected task one', autoBubbleId: moveOldBubble.id, bubbleIds: [moveOldBubble.id], links: [] },
    { id: 'move-two', title: 'Selected task two', autoBubbleId: moveOldBubble.id, bubbleIds: [moveOldBubble.id], links: [] },
    { id: 'stay-three', title: 'Task staying behind', autoBubbleId: moveOldBubble.id, bubbleIds: [moveOldBubble.id], links: [] }
  ],
  events: [moveSoloEvent, moveSharedEvent], links: [], pageProgress: [], recentlyOpened: [], customApps: [], apps: [],
  bubbles: [moveOldBubble], resources: [moveSoloResource, moveSharedResource],
  bubbleSuggestions: [], resourcePreferences: {},
  bubbleEngine: { version: 1, lastReconciledAt: 0, manualTaskAssignments: {} }
};
engine.bindState(moveState);
const movedGroupId = engine.createManualGroup('Selected work', ['move-one', 'move-two']);
assert.ok(movedGroupId, 'selected tasks must be moved into a new named Bubble');
assert.deepEqual(Array.from(moveOldBubble.taskIds), ['stay-three'],
  'the previous Bubble must retain only tasks that were not selected');
assert.deepEqual(Array.from(moveSoloResource.bubbleIds), [movedGroupId],
  'a task-only resource must move off the old Bubble and into the new group');
assert.deepEqual(Array.from(moveSharedResource.bubbleIds).sort(), [moveOldBubble.id, movedGroupId].sort(),
  'a resource shared with a task left behind must remain linked to the old Bubble and the new group');
assert.deepEqual(Array.from(moveSoloEvent.bubbleIds), [movedGroupId],
  'a task-only calendar event must move off the old Bubble and into the new group');
assert.deepEqual(Array.from(moveSharedEvent.bubbleIds).sort(), [moveOldBubble.id, movedGroupId].sort(),
  'a calendar event shared with a task left behind must remain linked to both Bubbles');
engine.reconcile(moveState);
assert.ok(moveState.bubbles.some(item => item.id === movedGroupId),
  'manual task moves and their new Bubble must survive reconciliation while automatic grouping is disabled');
assert.deepEqual(Array.from(moveSoloResource.bubbleIds), [movedGroupId],
  'reconciliation must not restore task-only resources to the old Bubble');
assert.deepEqual(Array.from(moveSoloEvent.bubbleIds), [movedGroupId],
  'reconciliation must not restore task-only calendar events to the old Bubble');

// The engine is state-bound by design; restore the earlier fixture before
// asserting its invalid one-task group and rename behaviour.
engine.bindState(userGroupState);
assert.equal(engine.createManualGroup('One task is not a group', ['group-task-three']), '',
  'creating a Bubble from fewer than two tasks must be rejected');
engine.bindState(userGroupState);
engine.bindState(userGroupState);
assert.equal(engine.renameBubble(userGroupId, 'Chemistry revision'), true);
assert.equal(userGroupState.bubbles[0].title, 'Chemistry revision');

assert.ok(appHtml.includes('data-a="bubbleSelectTask"') &&
  appHtml.includes('data-a="bubbleCreateGroup"') &&
  appHtml.includes('bubbleCreateGroup:()=>') &&
  appHtml.includes('engine.createManualGroup(name,ids)'),
  'the task workspace must expose selection and creation controls for user-managed Focus Bubbles');
assert.ok(appHtml.includes('data-a="bubbleClearSelection"') &&
  appHtml.includes('bubbleClearSelection:()=>'),
  'users must be able to clear their current Bubble selection');

console.log('LifeLink Task Bubble Engine and Bubble UI tests passed.');


// Route-style fragments are page identities in many web apps and must survive.
{
  const isolated = { window: { addEventListener() {} }, URL, console,
    document: { addEventListener() {}, querySelector() {}, querySelectorAll() { return []; } },
    localStorage: { getItem() {}, setItem() {} }, setTimeout, clearTimeout, location: {},
    lifeLinkBrowserLibraryRecords: () => browserLibraryRecords,
    appShelfRecords: () => appShelfRecords };
  for (const file of ['lifelink-resource-index.js', 'lifelink-bubble-engine.js']) {
    vm.runInNewContext(fs.readFileSync(require('node:path').join(__dirname, '..', file), 'utf8'), isolated);
  }
  const mail = 'https://mail.google.com/mail/u/0/';
  const state = { p: {}, tasks: [
    { id: 'a', title: 'Reply to landlord', links: [{ url: mail + '#inbox/AAA' }] },
    { id: 'b', title: 'Pay invoice', links: [{ url: mail + '#inbox/BBB' }] }
  ], resources: [{ id: 'resource:legacy', url: mail, title: 'Reply to landlord', taskIds: ['a', 'b'], bubbleIds: [] }] };
  isolated.window.LifeLinkBubbleEngine.reconcile(state);
  const owners = url => Array.from(state.resources.find(item => item.url === url).taskIds).join();
  assert.equal(owners(mail + '#inbox/AAA'), 'a');
  assert.equal(owners(mail + '#inbox/BBB'), 'b');
  assert.equal(owners(mail), '', 'previously collapsed links must be released');
  assert.equal(state.bubbles.length, 2, 'unrelated emails must not share a Bubble');
  isolated.window.LifeLinkBubbleEngine.reconcile(state);
  assert.ok(state.bubbles.every(item => !item.resourceIds.includes('resource:legacy')),
    'the orphaned bare address must not be re-attached');
  const index = isolated.window.LifeLinkResourceIndex;
  assert.equal(index.safeUrl('https://x.test/#/projects/42'), 'https://x.test/#/projects/42');
  assert.equal(index.safeUrl('https://x.test/a#section'), 'https://x.test/a');
  assert.equal(index.safeUrl('https://x.test/cb#access_token=abc&state=1'), 'https://x.test/cb');
  assert.equal(index.safeUrl('https://x.test/#/reset?code=123'), 'https://x.test/');
  assert.equal(index.safeUrl('https://x.test/cb#%61ccess_token=abc'), 'https://x.test/cb',
    'encoded credential names are stripped from fragments');
  assert.equal(index.safeUrl('https://x.test/cb#/route?access_token=abc'), 'https://x.test/cb',
    'credentials embedded in routed fragments are stripped');

  const protectedRouteState = () => ({
    p: { automaticBubbles: true },
    tasks: [{ id: 'route-task', title: 'Review email', autoBubbleId: 'protected-bubble',
      bubbleIds: ['protected-bubble'], links: [{ url: mail + '#inbox/PROTECTED' }] }],
    events: [], links: [], pageProgress: [], recentlyOpened: [], customApps: [], apps: [],
    bubbles: [{ id: 'protected-bubble', title: 'Inbox', autoGenerated: true,
      taskIds: ['route-task'], resourceIds: ['legacy-protected'] }],
    resources: [{
      id: 'legacy-protected', url: mail, title: 'Inbox', taskIds: ['route-task'],
      bubbleIds: ['protected-bubble'], sourceRefs: [], sourceTypes: [],
      sourceObservations: [{
        key: 'lifelink:tasks:task:route-task:link:0', sourceId: 'lifelink:tasks',
        sourceItemId: 'task:route-task:link:0', type: 'task-link', status: 'present'
      }]
    }],
    bubbleSuggestions: [], resourcePreferences: {},
    bubbleEngine: { version: 1, lastReconciledAt: 0 }
  });
  const independentSources = [
    ['quicklink', state => state.links.push({ id: 'base-quicklink', title: 'Inbox shortcut', url: mail })],
    ['browser-bookmark', () => { browserLibraryRecords = [{ id: 'base-bookmark', kind: 'bookmark', title: 'Inbox bookmark', url: mail }]; }],
    ['recent-website', state => state.recentlyOpened.push({ id: 'base-recent', title: 'Inbox recent', url: mail })],
    ['custom-app', state => state.customApps.push({ id: 'base-custom', name: 'Inbox app', url: mail })],
    ['app-shelf', () => { appShelfRecords = [{ id: 'base-shelf', name: 'Inbox shelf app', url: mail }]; }],
    ['source-unavailable', state => state.resources[0].sourceObservations.push({
      key: 'browser:Edge:Personal:base-bookmark', sourceId: 'browser:Edge:Personal',
      sourceItemId: 'base-bookmark', type: 'browser-bookmark', status: 'source-unavailable'
    })]
  ];
  for (const [sourceName, addSource] of independentSources) {
    browserLibraryRecords = [];
    appShelfRecords = [];
    const protectedState = protectedRouteState();
    addSource(protectedState);
    isolated.window.LifeLinkBubbleEngine.bindState(protectedState);
    isolated.window.LifeLinkBubbleEngine.reconcile(protectedState);
    const legacy = protectedState.resources.find(item => item.id === 'legacy-protected');
    assert.ok(legacy && !legacy.supersededByRoute,
      'a live ' + sourceName + ' source must prevent the legacy base resource from being superseded');
    assert.deepEqual(Array.from(legacy.taskIds), ['route-task'],
      'a live ' + sourceName + ' source must preserve its task ownership');
    assert.ok(legacy.bubbleIds.includes('protected-bubble') &&
      protectedState.bubbles.some(item => item.id === 'protected-bubble' && item.resourceIds.includes('legacy-protected')),
      'a live ' + sourceName + ' source must preserve its Bubble association');
  }
  browserLibraryRecords = [];
  appShelfRecords = [];

  const manualLinkState = protectedRouteState();
  manualLinkState.resources[0].bubbleLinkOverrides = { 'protected-bubble': true };
  isolated.window.LifeLinkBubbleEngine.bindState(manualLinkState);
  isolated.window.LifeLinkBubbleEngine.reconcile(manualLinkState);
  assert.equal(manualLinkState.resources[0].supersededByRoute, undefined,
    'an explicit manual Bubble link must protect a legacy resource');
  assert.ok(manualLinkState.resources[0].bubbleIds.includes('protected-bubble'));

  console.log('LifeLink route-fragment resource regressions passed.');
}
