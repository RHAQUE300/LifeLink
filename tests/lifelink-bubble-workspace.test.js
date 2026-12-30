const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const context = { window: {} };
vm.runInNewContext(fs.readFileSync(path.join(__dirname, '..', 'lifelink-bubble-workspace.js'), 'utf8'), context);
const bubble = context.window.LifeLinkBubbleWorkspace;
assert.ok(bubble, 'the shared Bubble workspace helper must be available');

const state = { tasks: [], resources: [], events: [], notes: [], bubbles: [] };
bubble.ensureState(state);
assert.deepEqual(Object.keys(state.bubbleChecklist), []);
assert.equal(state.bubbleUndo.length, 0);

const tasks = [
  { id: 'task-1', title: 'Prepare report', pri: 'Medium', due: '2027-01-05', done: true },
  { id: 'task-2', title: 'Review report', pri: 'High', due: '2027-01-02', done: false },
  { id: 'task-3', title: 'Send report', pri: 'Low', due: '' }
];
const resources = [
  { id: 'resource-1', title: 'Report brief' },
  { id: 'resource-2', title: 'Shared folder' }
];
const events = [{ id: 'event-1', title: 'Review meeting', date: '2027-01-03' }];
const summary = bubble.summary(tasks, resources, events);
assert.equal(summary.taskCount, 3);
assert.equal(summary.resourceCount, 2);
assert.equal(summary.eventCount, 1);
assert.equal(summary.priority, 'High');
assert.equal(summary.due, '2027-01-02', 'the Bubble uses the earliest valid linked task deadline');

let progress = bubble.progress(state, 'bubble-1', tasks, resources, events);
assert.equal(progress.total, 6);
assert.equal(progress.completed, 1);
assert.equal(progress.percent, 17);
assert.equal(bubble.setChecked(state, 'bubble-1', 'resource', 'resource-1', true), true);
assert.equal(bubble.setChecked(state, 'bubble-1', 'event', 'event-1', true), true);
assert.equal(bubble.isChecked(state, 'bubble-1', 'resource', 'resource-1'), true);
assert.equal(bubble.isChecked(state, 'bubble-2', 'resource', 'resource-1'), false,
  'checkmarks are scoped to their Bubble and do not alter the underlying resource');
progress = bubble.progress(state, 'bubble-1', tasks, resources, events);
assert.equal(progress.completed, 3);
assert.equal(progress.percent, 50);
assert.equal(bubble.setChecked(state, 'bubble-1', 'resource', 'resource-1', false), true);
assert.equal(bubble.isChecked(state, 'bubble-1', 'resource', 'resource-1'), false);

const note = bubble.ensureNote(state, 'bubble-1', 'Report Bubble', ['task-1', 'task-2'], () => 'note-1');
assert.equal(note.id, 'note-1');
assert.equal(note.bubbleId, 'bubble-1');
assert.equal(note.title, 'Report Bubble');
assert.deepEqual(Array.from(note.taskIds), ['task-1', 'task-2']);
const sameNote = bubble.ensureNote(state, 'bubble-1', 'Renamed Bubble', ['task-3'], () => 'note-2');
assert.equal(sameNote.id, 'note-1', 'opening the Bubble again reuses its linked Notes-tab entry');
assert.deepEqual(Array.from(sameNote.taskIds), ['task-1', 'task-2', 'task-3']);
assert.equal(bubble.noteForBubble(state, 'bubble-1').id, 'note-1');

const sourceTask = { id: 'undo-task', title: 'Undo this task', notes: 'Original note', done: false };
const undo = bubble.recordUndo(state, 'bubble-1', 'completed', [sourceTask], 1234);
sourceTask.title = 'Mutated after the action';
assert.equal(undo.tasks[0].title, 'Undo this task', 'undo records must be immutable snapshots');
assert.equal(bubble.latestUndo(state, 'bubble-1').id, undo.id);
const taken = bubble.takeUndo(state, 'bubble-1');
assert.equal(taken.id, undo.id);
assert.equal(bubble.latestUndo(state, 'bubble-1'), null, 'an undo entry is consumed only once');

bubble.recordUndo(state, 'bubble-1', 'dismissed', [
  { id: 'undo-a', title: 'Restore A' },
  { id: 'undo-b', title: 'Restore B' }
]);
bubble.recordUndo(state, 'bubble-2', 'completed', [{ id: 'undo-c', title: 'Restore C' }]);
assert.equal(bubble.discardUndoForTask(state, 'undo-a'), true);
assert.deepEqual(Array.from(bubble.latestUndo(state, 'bubble-1').tasks.map(item => item.id)), ['undo-b'],
  'deleting one task removes only that task from the pending Bubble undo snapshot');
assert.equal(bubble.discardUndoForTask(state, 'undo-b'), true);
assert.equal(bubble.latestUndo(state, 'bubble-1'), null, 'an empty undo entry is removed');
assert.equal(bubble.latestUndo(state, 'bubble-2').tasks[0].id, 'undo-c',
  'unrelated Bubble undo entries remain available');

console.log('LifeLink Bubble workspace state, linked notes, checklist progress and undo regressions passed.');
