const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const html = fs.readFileSync('index.html', 'utf8');
const start = html.indexOf('function lpeSavePageProgress(title,rawSteps,pageIntelligence=null){');
const end = html.indexOf('\nfunction lpeTrackProgress()', start);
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
const context = {
  S: state,
  lpeCurrentUrl: () => page.url,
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
