const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

let saves = 0;
const window = {};
const context = {
  window, URL, Date, Math, JSON, String, Number, Array, Set, Map, Object,
  save: () => { saves++; },
  toast: () => {},
  openBrowser: () => true,
  console
};
window.window = window;
vm.runInNewContext(fs.readFileSync('lifelink-bubble-engine.js', 'utf8'), context);
const engine = window.LifeLinkBubbleEngine;
assert.ok(engine, 'Bubble Engine API must initialise');

const now = Date.now();
const dayOffset = days => {
  const date = new Date();
  date.setDate(date.getDate() + days);
  return date.getFullYear() + '-' + String(date.getMonth() + 1).padStart(2, '0') + '-' + String(date.getDate()).padStart(2, '0');
};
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
const resource = state.resources.find(item => item.title === 'Chemistry revision notes');
assert.ok(resource, 'quick links must be indexed as resources');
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

console.log('LifeLink Task Bubble Engine tests passed.');
