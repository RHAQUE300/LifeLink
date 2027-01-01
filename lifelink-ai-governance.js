/* LifeLink AI Governance: explicit source permissions and review-first action queue. */
(function (root) {
  "use strict";

  const SOURCE_KEYS = Object.freeze(["calendar", "browser", "page", "google", "microsoft", "files", "tasks"]);
  const clean = (value, limit = 500) => String(value == null ? "" : value).replace(/\s+/g, " ").trim().slice(0, limit);
  const unique = values => Array.from(new Set((Array.isArray(values) ? values : []).filter(Boolean).map(String)));

  function ensure(state) {
    if (!state || typeof state !== "object") return null;
    if (!state.aiOrganizer || typeof state.aiOrganizer !== "object" || Array.isArray(state.aiOrganizer)) state.aiOrganizer = {};
    const organiser = state.aiOrganizer;
    if (!organiser.sourcePermissions || typeof organiser.sourcePermissions !== "object" || Array.isArray(organiser.sourcePermissions)) organiser.sourcePermissions = {};
    SOURCE_KEYS.forEach(key => {
      if (organiser.sourcePermissions[key] !== true) organiser.sourcePermissions[key] = false;
    });
    if (!Array.isArray(organiser.pendingApprovals)) organiser.pendingApprovals = [];
    if (!Array.isArray(organiser.approvalHistory)) organiser.approvalHistory = [];
    if (Array.isArray(organiser.pendingConnectorSources)) {
      organiser.pendingConnectorSources = organiser.pendingConnectorSources.filter(source => {
        const category = sourceCategory(source);
        return !!category && organiser.sourcePermissions[category] === true;
      });
    }
    organiser.pendingApprovals = organiser.pendingApprovals.filter(action => {
      const permitted = action && action.type === "preference-update"
        ? organiser.sourcePermissions.tasks === true
        : Array.isArray(action && action.sources) && action.sources.length > 0 && action.sources.every(source => {
          const category = sourceCategory(source);
          return !!category && organiser.sourcePermissions[category] === true;
        });
      if (!permitted && action) organiser.approvalHistory.push({
        id: action.id, type: action.type, title: action.title, targetId: action.targetId,
        outcome: "rejected", reviewedAt: Date.now(), details: "Source permission not granted"
      });
      return !!permitted;
    });
    organiser.approvalHistory = organiser.approvalHistory.slice(-100);
    return organiser;
  }

  function sourceCategory(source) {
    const kind = String(source && source.kind || "").toLowerCase();
    const service = String(source && source.service || "").toLowerCase();
    if (kind === "event") {
      if (/google/.test(service)) return "google";
      if (/microsoft|outlook|teams/.test(service)) return "microsoft";
      return "calendar";
    }
    if (kind === "browser-page" || kind === "page-intelligence") return "page";
    if (kind.startsWith("browser-")) return "browser";
    if (kind === "file" || kind === "spreadsheet") return "files";
    if (kind === "existing-task") return "tasks";
    if (/google/.test(service)) return "google";
    if (/microsoft|outlook|teams|onedrive|onenote|sharepoint/.test(service)) return "microsoft";
    return "";
  }

  function filterSources(state, sources) {
    const organiser = ensure(state);
    if (!organiser) return [];
    return (Array.isArray(sources) ? sources : []).filter(source => {
      const category = sourceCategory(source);
      return !!category && organiser.sourcePermissions[category] === true;
    });
  }

  function canUseTaskContext(state) {
    const organiser = ensure(state);
    return !!organiser && organiser.sourcePermissions.tasks === true;
  }

  function sourceSnapshot(source, quote) {
    const raw = String(source && source.text || "");
    const needle = clean(quote, 420).toLowerCase();
    const at = needle ? raw.toLowerCase().indexOf(needle) : -1;
    const start = at >= 0 ? Math.max(0, at - 220) : 0;
    const end = at >= 0 ? Math.min(raw.length, at + needle.length + 220) : Math.min(raw.length, 620);
    let safeUrl = "";
    try {
      const parsed = new URL(String(source && source.url || ""));
      if (["http:", "https:"].includes(parsed.protocol) && !parsed.username && !parsed.password) safeUrl = parsed.href.slice(0, 1200);
    } catch (_) {}
    return {
      id: clean(source && source.id, 220),
      service: clean(source && source.service, 60),
      kind: clean(source && source.kind, 30),
      title: clean(source && source.title, 180),
      when: clean(source && source.when, 60),
      url: safeUrl,
      hash: clean(source && source.hash, 80),
      text: raw.slice(start, end).slice(0, 700)
    };
  }

  function queuePlan(state, parsed, sourcePayload, options) {
    const organiser = ensure(state);
    if (!organiser) return { queued: [], skipped: 0 };
    const opts = options && typeof options === "object" ? options : {};
    const sourceById = new Map((Array.isArray(sourcePayload) ? sourcePayload : []).map(source => [String(source.id), source]));
    const pending = organiser.pendingApprovals;
    const queued = [];
    let skipped = 0;
    const makeId = typeof opts.createId === "function" ? opts.createId : (() => "ai-review-" + Date.now() + "-" + Math.random().toString(36).slice(2, 9));
    const add = (type, targetId, title, payload, ids, quote) => {
      const sourceIds = unique(ids).slice(0, 6);
      const sources = sourceIds.map(id => sourceById.get(id)).filter(Boolean).map(source => sourceSnapshot(source, quote));
      if (!sources.length && type !== "preference-update") { skipped++; return; }
      const signature = JSON.stringify([type, String(targetId || ""), sourceIds.slice().sort(), clean(title, 180)]);
      if (pending.some(item => item && item.signature === signature)) return;
      if (pending.length >= 40) { skipped++; return; }
      const action = Object.assign({
        id: clean(makeId(), 120),
        type,
        title: clean(title, 180),
        targetId: clean(targetId, 180),
        sourceIds,
        sources,
        createdAt: Number(opts.now) || Date.now(),
        signature
      }, payload || {});
      pending.push(action);
      queued.push(action);
    };

    (Array.isArray(parsed && parsed.updates) ? parsed.updates : []).slice(0, 8).forEach(proposal => {
      const taskId = clean(proposal && proposal.taskId, 180);
      const task = (Array.isArray(state.tasks) ? state.tasks : []).find(item => item && String(item.id) === taskId);
      const ids = unique(proposal && proposal.sourceIds);
      const before = task ? { notes: String(task.notes || ""), due: String(task.due || ""), priority: String(task.pri || "Medium"), source: String(task.src || "") } : null;
      add("task-update", taskId, task && task.title || "Update task", {
        taskTitle: clean(task && task.title || "Task", 180),
        brief: clean(proposal && proposal.brief, 3000),
        priority: clean(proposal && proposal.priority, 20),
        due: clean(proposal && proposal.due, 10),
        dueEvidence: clean(proposal && proposal.dueEvidence, 420),
        rationale: clean(proposal && proposal.rationale || parsed && parsed.summary, 500),
        confidence: Number(proposal && proposal.confidence) || 0,
        before
      }, ids, proposal && proposal.dueEvidence);
    });

    (Array.isArray(parsed && parsed.tasks) ? parsed.tasks : []).slice(0, 8).forEach(proposal => {
      const title = clean(proposal && proposal.title, 120);
      add("task-create", "", title || "New task", {
        taskTitle: title,
        brief: clean(proposal && proposal.brief, 3000),
        priority: clean(proposal && proposal.priority, 20),
        due: clean(proposal && proposal.due, 10),
        dueEvidence: clean(proposal && proposal.dueEvidence, 420),
        rationale: clean(proposal && proposal.rationale, 500),
        steps: (Array.isArray(proposal && proposal.steps) ? proposal.steps : []).map(step => clean(step, 180)).filter(Boolean).slice(0, 4),
        confidence: Number(proposal && proposal.confidence) || 0
      }, proposal && proposal.sourceIds, proposal && proposal.dueEvidence);
    });

    (Array.isArray(parsed && parsed.completions) ? parsed.completions : []).slice(0, 8).forEach(proposal => {
      const taskId = clean(proposal && proposal.taskId, 180);
      const task = (Array.isArray(state.tasks) ? state.tasks : []).find(item => item && String(item.id) === taskId);
      add("task-completion", taskId, task && task.title || "Complete task", {
        taskTitle: clean(task && task.title || "Task", 180),
        evidence: clean(proposal && proposal.evidence, 420),
        confidence: Number(proposal && proposal.confidence) || 0
      }, proposal && proposal.sourceIds, proposal && proposal.evidence);
    });

    (Array.isArray(parsed && parsed.calendarActivities) ? parsed.calendarActivities : []).slice(0, 32).forEach(decision => {
      const sourceId = clean(decision && decision.sourceId, 220);
      const source = sourceById.get(sourceId);
      const confidence = Number(decision && decision.confidence);
      if (!source || source.kind !== "event" || !Number.isFinite(confidence) || confidence < 0.78) { skipped++; return; }
      add("calendar-classification", sourceId, source.title || "Calendar activity", {
        trackable: decision.trackable === true,
        confidence,
        rationale: clean(decision.rationale, 300),
        category: clean(decision.category, 50)
      }, [sourceId], "");
    });

    if (opts.feedbackChanged && typeof (parsed && parsed.learnedPreferences) === "string") {
      const learnedPreferences = clean(parsed.learnedPreferences, 1600);
      if (learnedPreferences.length >= 12) add("preference-update", "", "Update learned preferences", { learnedPreferences, feedbackHash: clean(opts.feedbackHash, 100) }, [], "");
    }
    return { queued, skipped };
  }

  function findPending(state, id) {
    const organiser = ensure(state);
    return organiser && organiser.pendingApprovals.find(item => item && String(item.id) === String(id)) || null;
  }

  function resolvePending(state, id, outcome, details) {
    const organiser = ensure(state);
    if (!organiser) return null;
    const index = organiser.pendingApprovals.findIndex(item => item && String(item.id) === String(id));
    if (index < 0) return null;
    const action = organiser.pendingApprovals.splice(index, 1)[0];
    organiser.approvalHistory.push({
      id: action.id,
      type: action.type,
      title: action.title,
      targetId: action.targetId,
      outcome: outcome === "approved" ? "approved" : "rejected",
      reviewedAt: Date.now(),
      details: clean(details, 300)
    });
    organiser.approvalHistory = organiser.approvalHistory.slice(-100);
    return action;
  }

  root.LifeLinkAIGovernance = Object.freeze({
    SOURCE_KEYS,
    ensure,
    sourceCategory,
    filterSources,
    canUseTaskContext,
    queuePlan,
    findPending,
    resolvePending
  });
})(window);
