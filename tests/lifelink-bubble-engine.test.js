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
const state = {
  p: { automaticBubbles: true },
  tasks: [
    { id: 't1', title: 'Submit science project', sid: 'same-source', createdAt: now - 1000, links: [] },
    { id: 't2', title: 'Prepare science project draft', sid: 'same-source', createdAt: now - 500, links: [] }
  ],
  links: [{ id: 'l1', t: 'Science portal', u: 'https://school.example/science' }],
  pageProgress: [], customApps: [], apps: [],
  bubbles: [], resources: [], bubbleSuggestions: [], resourcePreferences: {},
  bubbleEngine: { version: 1, lastReconciledAt: 0 }
};
engine.bindState(state);
assert.equal(engine.reconcile(state), true);
assert.equal(state.bubbles.length, 1, 'tasks with the same source activity must share one Task Bubble');
assert.equal(state.tasks[0].autoBubbleId, state.tasks[1].autoBubbleId);
assert.equal(engine.taskGroups(state.tasks).length, 1);
assert.equal(state.bubbleSuggestions.length, 1, 'weak resource matches must become reviewable suggestions, not automatic links');

const suggestion = state.bubbleSuggestions[0];
suggestion.createdAt = now - 8 * 86400000;
suggestion.surfaceDays = ['2026-12-14', '2026-12-16', '2026-12-18'];
suggestion.lastShownDay = new Date().toISOString().slice(0, 10);
engine.suggestionsHtml();
const resource = state.resources.find(item => item.id === suggestion.resourceId);
assert.ok(suggestion.ignoredLearnedAt, 'repeatedly surfaced suggestions must record weak non-engagement learning');
assert.equal(state.resourcePreferences[engine.resourcePreferenceKey(resource)].ignored, 1);
assert.ok(engine.resourcePreferenceScore(state, resource) < 0, 'ignored resources must be ranked lower in future suggestions');

assert.equal(engine.recordResourceInteraction(resource.id, 'opened'), true);
assert.equal(engine.recordResourceInteraction(resource.id, 'accepted'), true);
assert.equal(state.resourcePreferences[engine.resourcePreferenceKey(resource)].accepted, 1);
assert.ok(saves > 0, 'learning and resource interactions must persist through LifeLink save');
console.log('LifeLink Task Bubble Engine tests passed.');
