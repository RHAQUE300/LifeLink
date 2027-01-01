const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");

const window = {};
vm.runInNewContext(fs.readFileSync("lifelink-ai-governance.js", "utf8"), { window, Date, Math, String, Number, Array, Set, Object, JSON, URL });
const governance = window.LifeLinkAIGovernance;
assert.ok(governance, "the governance module should expose its API");

const state = {
  aiOrganizer: {},
  tasks: [{ id: "task-1", title: "Submit assignment", notes: "Submit the final assignment", due: "2027-01-10", pri: "High", aiManaged: true }],
  events: []
};
const organiser = governance.ensure(state);
assert.deepEqual(Array.from(governance.SOURCE_KEYS), ["calendar", "browser", "page", "google", "microsoft", "files", "tasks"]);
for (const key of governance.SOURCE_KEYS) assert.equal(organiser.sourcePermissions[key], false, key + " must default to denied");
assert.equal(governance.canUseTaskContext(state), false);

const migrationState = {
  aiOrganizer: {
    pendingConnectorSources: [
      { id: "google:mail:1", service: "Google Gmail", kind: "email", title: "Old mail" },
      { id: "local:unknown:1", service: "Unknown", kind: "unclassified", title: "Unknown" }
    ],
    pendingApprovals: [{
      id: "old-review", type: "task-create", title: "Old suggestion",
      sources: [{ id: "google:mail:1", service: "Google Gmail", kind: "email" }]
    }]
  }
};
governance.ensure(migrationState);
assert.equal(migrationState.aiOrganizer.pendingConnectorSources.length, 0, "legacy connector snapshots must be purged when no source permissions have been granted");
assert.equal(migrationState.aiOrganizer.pendingApprovals.length, 0, "legacy pending actions must be purged when their source permission is absent");
assert.equal(migrationState.aiOrganizer.approvalHistory[0].details, "Source permission not granted");

const sources = [
  { id: "cal-1", service: "LifeLink Calendar", kind: "event", title: "Study", text: "Study for the exam" },
  { id: "google-1", service: "Google Calendar", kind: "event", title: "Meeting", text: "Team meeting" },
  { id: "page-1", service: "LifeLink Page Engine", kind: "page-intelligence", title: "Assignment", text: "Submit by Friday" },
  { id: "browser-1", service: "Browser · Edge", kind: "browser-bookmark", title: "Portal", text: "School portal" },
  { id: "file-1", service: "Local file", kind: "spreadsheet", title: "Grades", text: "Assessment marks" },
  { id: "unknown-1", service: "Unknown", kind: "unclassified", title: "Unknown", text: "Do not send" }
];
assert.equal(governance.filterSources(state, sources).length, 0, "no source category may be used without an explicit grant");
organiser.sourcePermissions.calendar = true;
organiser.sourcePermissions.page = true;
organiser.sourcePermissions.google = true;
const permitted = governance.filterSources(state, sources);
assert.deepEqual(Array.from(permitted.map(item => item.id)), ["cal-1", "google-1", "page-1"]);
assert.equal(governance.sourceCategory(sources[1]), "google");
assert.equal(governance.sourceCategory(sources[2]), "page");
assert.equal(governance.sourceCategory(sources[3]), "browser");
assert.equal(governance.sourceCategory(sources[4]), "files");
assert.equal(governance.sourceCategory(sources[5]), "");
assert.equal(governance.canUseTaskContext(state), false);
organiser.sourcePermissions.tasks = true;
assert.equal(governance.canUseTaskContext(state), true);

const sourcePayload = [
  { id: "page-1", service: "LifeLink Page Engine", kind: "page-intelligence", title: "Assignment", when: "2027-01-02", url: "https://school.example/assignment", text: "The assignment portal confirms the submission deadline is Friday 9 January." , hash: "h1" },
  { id: "google-1", service: "Google Mail", kind: "email", title: "Submission receipt", when: "2027-01-02", url: "https://mail.google.com/mail/u/0/#inbox/receipt", text: "Thank you for submitting. Your assignment was submitted successfully and confirmation number 12345 was issued.", hash: "h2" }
];
const beforeTasks = JSON.stringify(state.tasks);
let id = 0;
const result = governance.queuePlan(state, {
  summary: "Two actions suggested",
  updates: [{ taskId: "task-1", brief: "Updated brief", priority: "Medium", due: "", dueEvidence: "", rationale: "New evidence", confidence: 0.9, sourceIds: ["page-1"] }],
  tasks: [{ title: "Review submission receipt", brief: "Check the confirmation", priority: "Medium", due: "", dueEvidence: "", rationale: "A receipt was received", steps: ["Open the receipt"], confidence: 0.9, sourceIds: ["google-1"] }],
  completions: [{ taskId: "task-1", evidence: "assignment was submitted successfully and confirmation number 12345", confidence: 0.98, sourceIds: ["google-1"] }],
  calendarActivities: [{ sourceId: "page-1", trackable: true, confidence: 0.9, rationale: "not an event", category: "study" }]
}, sourcePayload, { now: 1234, createId: () => "review-" + (++id) });
assert.equal(result.queued.length, 3, "only cited actions with matching source records should be queued");
assert.equal(state.aiOrganizer.pendingApprovals.length, 3);
assert.equal(JSON.stringify(state.tasks), beforeTasks, "queueing proposals must not mutate tasks");
assert.deepEqual(Array.from(state.aiOrganizer.pendingApprovals.map(item => item.type)), ["task-update", "task-create", "task-completion"]);
assert.equal(state.aiOrganizer.pendingApprovals[0].before.notes, "Submit the final assignment");
assert.ok(state.aiOrganizer.pendingApprovals[2].sources[0].text.includes("assignment was submitted successfully"));
assert.equal(state.aiOrganizer.pendingApprovals[0].createdAt, 1234);

const unsafeSnapshot = governance.queuePlan(state, {
  tasks: [{ title: "Unsafe source link", brief: "Inspect", confidence: 0.9, sourceIds: ["unsafe"] }]
}, [{ id: "unsafe", service: "Google Mail", kind: "email", title: "Unsafe", text: "Source", url: "https://user:pass@example.com/message", hash: "h3" }], { createId: () => "unsafe-review" });
assert.equal(unsafeSnapshot.queued[0].sources[0].url, "", "credential-bearing source URLs must never be stored in the review queue");

const duplicate = governance.queuePlan(state, {
  updates: [{ taskId: "task-1", brief: "Updated brief", priority: "Medium", due: "", dueEvidence: "", rationale: "New evidence", confidence: 0.9, sourceIds: ["page-1"] }]
}, sourcePayload, { now: 2000, createId: () => "duplicate" });
assert.equal(duplicate.queued.length, 0, "identical pending suggestions must not be duplicated");
assert.equal(state.aiOrganizer.pendingApprovals.length, 4);

const pending = governance.findPending(state, "review-2");
assert.equal(pending.type, "task-create");
const resolved = governance.resolvePending(state, "review-2", "approved", "User approved the task");
assert.equal(resolved.type, "task-create");
assert.equal(governance.findPending(state, "review-2"), null);
assert.equal(state.aiOrganizer.approvalHistory.length, 1);
assert.equal(state.aiOrganizer.approvalHistory[0].outcome, "approved");
assert.equal(governance.resolvePending(state, "missing", "rejected"), null);

console.log("LifeLink AI governance tests passed.");
