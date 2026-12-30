const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const html = fs.readFileSync('index.html', 'utf8');
const start = html.indexOf('function lpeSavePageProgress(title,rawSteps,pageIntelligence=null){');
const end = html.indexOf('\nfunction lpeTrackProgress(', start);
assert.ok(start >= 0 && end > start, 'Page Progress save/update function must remain testable');

const page = {
  id: 'page-1',
  url: 'https://example.test/guide',
  title: 'Study guide',
  taskId: 'task-1',
  status: 'open',
  updatedAt: 1,
  steps: [
    { id: 'step-brief', text: 'Read the assignment brief', section: 'Plan', checked: true, completedAt: 100 },
    { id: 'step-q1', text: 'Solve question one', section: 'Work', checked: false, completedAt: 0 },
    { id: 'step-q2', text: 'Solve question two', section: 'Work', checked: true, completedAt: 200 }
  ]
};
const state = { loggedIn: true, pageProgress: [page] };
let nextId = 0;
let saves = 0, renders = 0;
const identityHelperStart = html.indexOf('function lpePageProgressKey(value){');
const identityHelperEnd = html.indexOf('\nfunction lpeStepIdentity(', identityHelperStart);
assert.ok(identityHelperStart >= 0 && identityHelperEnd > identityHelperStart, 'the production Page Progress URL identity helper must exist');

const context = {
  S: state,
  lpeCurrentUrl: () => page.url,
  lpePageProgressKey: value => { const url = new URL(String(value || '')); url.hash = ''; return url.href; },
  URL,
  lpeCurrentPage: () => page,
  lpeSanitisePageIntelligence: () => null,
  uid: () => 'new-step-' + (++nextId),
  save: () => { saves++; },
  lpeRenderProgressPanel: () => {},
  lpeRenderNativeView: () => {},
  render: () => { renders++; },
  toast: () => {}
};
vm.createContext(context);
vm.runInContext(html.slice(start, end) + '\nthis.savePageProgress=lpeSavePageProgress;', context);

assert.equal(context.savePageProgress('Study guide', [
  { text: 'Solve question one', section: 'Work' },
  { text: 'Read the assignment brief', section: 'Plan' },
  { text: 'Solve question two', section: 'Work' },
  { text: 'Check the final answers', section: 'Review' }
]), true);

assert.deepEqual(page.steps.map(step => step.id), [
  'step-q1','step-brief','step-q2','new-step-1'
], 'reordered steps must retain the ID belonging to their text/section, and new steps get a new ID');
assert.deepEqual(page.steps.map(step => step.checked), [false,true,true,false],
  'completed state must follow the actual step identity, not its old list index');
assert.deepEqual(page.steps.map(step => step.completedAt), [0,100,200,0],
  'completion timestamps must stay with the matching step only');

// A materially changed step at a previously completed position must not inherit its completion.
context.savePageProgress('Study guide', [
  { text: 'Read the revised assignment brief', section: 'Plan' },
  { text: 'Solve question one', section: 'Work' }
]);
assert.notEqual(page.steps[0].id, 'step-brief');
assert.equal(page.steps[0].checked, false);
assert.equal(page.steps[0].completedAt, 0);
assert.equal(page.steps[1].id, 'step-q1');
assert.equal(page.steps[1].checked, false);
assert.equal(saves, 2);
assert.equal(renders, 2);

console.log('LifeLink Page Progress stable step identity regressions passed.');

const identityStart = html.indexOf('function lpePageProgressKey(value){');
const identityEnd = html.indexOf('\nfunction lpeCurrentPage()', identityStart);
const toggleStart = html.indexOf('function lpeToggleNativePageStep(');
const toggleEnd = html.indexOf('\nfunction lpeShowLiveView()', toggleStart);
const autoStart = html.indexOf('function lpeAutoTrackReadPage(model){');
const autoEnd = html.indexOf('\nasync function lpeLoadPage(', autoStart);
assert.ok(identityStart >= 0 && identityEnd > identityStart, 'canonical page identity and stable step binding helpers must exist');
assert.ok(toggleStart >= 0 && toggleEnd > toggleStart, 'native checklist interaction must be independently testable');
assert.ok(autoStart >= 0 && autoEnd > autoStart, 'automatic Page Progress tracking must be testable');

const savedPage = {
  id: 'page-stable',
  url: 'https://example.test/guide',
  steps: [
    { id: 'step-brief', text: 'Read the assignment brief', section: 'Plan', checked: true, completedAt: 100 },
    { id: 'step-q1', text: 'Solve question one', section: 'Work', checked: false, completedAt: 0 },
    { id: 'step-q2', text: 'Solve question two', section: 'Work', checked: true, completedAt: 200 }
  ]
};
const nativeModel = {
  title: 'Study guide',
  finalUrl: 'https://example.test/guide#section-two',
  steps: [
    { text: 'Solve question one', section: 'Work', confidence: .94 },
    { text: 'Read the assignment brief', section: 'Plan', confidence: .94 }
  ]
};
let nativeSaves = 0, nativeRenders = 0;
let automaticCreates = 0;
const progressContext = {
  activeLPEModel: nativeModel,
  page: savedPage,
  lpeCurrentPage: () => savedPage,
  lpeSavePageProgress: () => true,
  save: () => { nativeSaves++; },
  lpeRenderNativeView: () => {},
  render: () => { nativeRenders++; },
  toast: () => {},
  lpeSanitisePageIntelligence: value => value,
  lpeSafePageUrl: value => new URL(value).href,
  lpeSaveForAuto: () => { automaticCreates++; return true; },
  S: { loggedIn: true, pageProgress: [] },
  activeBrowserApp: { url: 'https://example.test/guide#section-two' },
  location: { href: 'https://lifelink.example/' },
  Date,
  URL
};
vm.createContext(progressContext);
vm.runInContext(
  html.slice(identityStart, identityEnd) + '\n' +
  html.slice(toggleStart, toggleEnd) + '\n' +
  html.slice(autoStart, autoEnd) + '\n' +
  'this.pageKey=lpePageProgressKey;this.bindSteps=lpeBindPageSteps;this.stepsAreHighConfidence=lpePageStepsAreHighConfidence;this.toggleNativeStep=lpeToggleNativePageStep;this.autoTrack=lpeAutoTrackReadPage;',
  progressContext
);

assert.equal(progressContext.pageKey('https://Example.test/guide#section-one'), 'https://example.test/guide',
  'Page Progress identity must ignore in-page fragments while preserving the page path');
assert.notEqual(progressContext.pageKey('https://example.test/guide?unit=1'), progressContext.pageKey('https://example.test/guide?unit=2'),
  'distinct query-backed resources must remain separate Page Progress records');

const bindings = progressContext.bindSteps(nativeModel.steps, savedPage.steps);
assert.deepEqual(Array.from(bindings, step => step && step.id), ['step-q1', 'step-brief'],
  'rendered native step slots must bind to stable saved IDs by text and section, not array position');
assert.deepEqual(Array.from(bindings, step => !!step?.checked), [false, true],
  'reordered native steps must display the checked state of the matching saved step');
assert.equal(progressContext.stepsAreHighConfidence(nativeModel.steps), true);
assert.equal(progressContext.stepsAreHighConfidence([{text:'Maybe read this paragraph',confidence:.68},{text:'Another inferred action',confidence:.68}]), false,
  'low-confidence paragraph heuristics must require user review');

assert.equal(progressContext.toggleNativeStep(1, 'step-brief', false), true,
  'native DOM checkboxes must resolve their saved step by stable ID');
assert.equal(savedPage.steps.find(step => step.id === 'step-brief').checked, false);
assert.equal(savedPage.steps.find(step => step.id === 'step-q1').checked, false,
  'toggling a reordered step must not change the record that happens to occupy the same index');
assert.equal(progressContext.toggleNativeStep(0, 'step-q1', true), true);
assert.equal(savedPage.steps.find(step => step.id === 'step-q1').checked, true);
assert.equal(nativeSaves, 2);
assert.equal(nativeRenders, 2);

const autoContext = {
  S: {loggedIn:true,pageProgress:[]},
  activeBrowserApp: {url:''},
  location: {href:'https://lifelink.example/'},
  lpePageProgressKey: progressContext.pageKey,
  lpePageStepsAreHighConfidence: steps => Array.isArray(steps) && steps.length >= 2 && steps.every(step => Number(step?.confidence) >= 0.82),
  lpeSafePageUrl: value => new URL(value).href,
  lpeSanitisePageIntelligence: value => value,
  lpeSavePageProgress: () => { automaticCreates++; return true; },
  toast: () => {},
  Date, URL
};
vm.createContext(autoContext);
vm.runInContext(html.slice(autoStart, autoEnd) + '\nthis.autoTrack=lpeAutoTrackReadPage;', autoContext);
assert.equal(autoContext.autoTrack({title:'Possible guide',url:'https://example.test/possible',steps:[
  {text:'Maybe step one',confidence:.68},{text:'Maybe step two',confidence:.68}
]}), false, 'low-confidence extraction must not silently create a task or Bubble');
assert.equal(automaticCreates, 0);
assert.equal(autoContext.autoTrack({title:'Verified guide',url:'https://example.test/verified#step',steps:[
  {text:'Install the package',confidence:.94},{text:'Run the tests',confidence:.94}
]}), true, 'high-confidence procedural steps may enter Page Progress automatically');
assert.equal(automaticCreates, 1);
assert.equal(autoContext.activeBrowserApp.url,'https://example.test/verified#step',
  'automatic tracking must preserve the live page fragment while deduplicating by page identity');

assert.ok(html.includes("attributes+=' data-step-id=\"'+esc(stored.id)+'\"'"),
  'native page checkboxes must carry the stable saved step ID');
assert.ok(html.includes('lpeTrackSuggestedProgress:()=>lpeTrackProgress(true)'),
  'low-confidence extraction must expose a user-reviewed checklist action');


const navigationHandlerStart = html.indexOf("if(message.type==='lifelink.websiteNavigation')");
const navigationHandlerEnd = html.indexOf("}else if(message.type==='lifelink.websiteBookmark')", navigationHandlerStart);
assert.ok(navigationHandlerStart >= 0 && navigationHandlerEnd > navigationHandlerStart,
  'native WebView2 navigation must be reconciled by the desktop message handler');
const navigationHandler = html.slice(navigationHandlerStart, navigationHandlerEnd);
assert.match(navigationHandler, /if\(previousKey!==nextKey\)\{[\s\S]*?activeBrowserApp\.linkedTaskId='';/,
  'changing page identity must clear the previous page task binding');
assert.match(navigationHandler, /previousKey=lpePageProgressKey[\s\S]*?nextKey=lpePageProgressKey/,
  'fragment-only navigation must keep the same canonical Page Progress identity');


assert.ok(!html.includes("const actionList=tag==='ol'||"),
  'an arbitrary ordered list must not automatically be treated as a user checklist');
assert.ok(html.includes('requirements?|prerequisites?|workflow|process)'),
  'procedural context must be used before extracting list items as actionable checklist steps');

console.log('LifeLink Page Progress navigation, URL identity, native DOM interactions and confidence-gated tracking tests passed.');

