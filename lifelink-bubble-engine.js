(function () {
  "use strict";

  const STOP_WORDS = new Set([
    "the","and","for","with","from","into","about","after","before","today","tomorrow",
    "task","work","more","make","get","finish","complete","need","this","that","your","you",
    "due","new","life","link","please","need","have","want","when","where","what","how",
    "all","any","some","each","other","their","there","then","than","was","were","are",
    "not","but","can","will","should","could","would","also","just","very","over","under",
    "using","use","used","via","per","one","two","three","first","next","last","open",
    "app","apps","website","web","page","pages","site","online","local","link","links",
    "file","files","document","documents","drive","gmail","google","microsoft","outlook",
    "classroom","calendar","email","message","messages","event","events","meeting","meetings",
    "assignment","homework","study","studies","notes","note","research","review","draft"
  ]);

  const now = () => Date.now();
  const asText = (value, limit = 300) => String(value == null ? "" : value).replace(/\s+/g, " ").trim().slice(0, limit);
  const unique = values => Array.from(new Set((values || []).filter(Boolean).map(String)));
  const hash = value => {
    let result = 2166136261;
    for (const char of String(value)) {
      result ^= char.charCodeAt(0);
      result = Math.imul(result, 16777619);
    }
    return (result >>> 0).toString(36);
  };
  const decodeFragment = value => {
    try { return decodeURIComponent(String(value || "")); } catch (_) { return String(value || ""); }
  };
  const sensitiveFragment = value => {
    const decoded = decodeFragment(value).replace(/\+/g, " ");
    return decoded.split(/[&;]/).some(part => {
      const key = decodeFragment(part.split("=")[0]).split("?").pop().split("/").pop().trim().toLowerCase();
      return /^(?:access[_-]?token|id[_-]?token|refresh[_-]?token|oauth[_-]?token|token|secret|client[_-]?secret|password|passwd|session|sessionid|signature|sig|key|api[_-]?key|code|auth|authorization|auth_token)$/i.test(key);
    });
  };
  const routeFragment = value => {
    const decoded = decodeFragment(value);
    return decoded.startsWith("!") || decoded.includes("/") || decoded.includes("=");
  };
  const safeUrl = value => {
    try {
      const url = new URL(String(value || "").trim());
      if (!["http:", "https:"].includes(url.protocol) || url.username || url.password) return "";
      const fragment = url.hash.slice(1);
      if (!fragment || sensitiveFragment(fragment) || !routeFragment(fragment)) url.hash = "";
      return url.href;
    } catch (_) {
      return "";
    }
  };
  const routeBaseUrl = value => {
    try {
      const url = new URL(String(value || "").trim());
      const fragment = url.hash.slice(1);
      if (!["http:", "https:"].includes(url.protocol) || url.username || url.password ||
          !fragment || sensitiveFragment(fragment) || !routeFragment(fragment)) return "";
      url.hash = "";
      return url.href;
    } catch (_) {
      return "";
    }
  };
  const bareSourceUrl = value => {
    try {
      const url = new URL(String(value || "").trim());
      const fragment = url.hash.slice(1);
      if (!["http:", "https:"].includes(url.protocol) || url.username || url.password ||
          (fragment && (sensitiveFragment(fragment) || routeFragment(fragment)))) return "";
      url.hash = "";
      return url.href;
    } catch (_) {
      return "";
    }
  };
  const tokens = value => unique(
    (asText(value, 5000).toLowerCase().match(/[a-z0-9]{3,}/g) || [])
      .filter(token => !STOP_WORDS.has(token) && !/^\d+$/.test(token))
  ).slice(0, 80);
  const intersection = (a, b) => a.filter(item => b.includes(item));
  const jaccard = (a, b) => {
    if (!a.length || !b.length) return 0;
    const shared = intersection(a, b).length;
    return shared / (a.length + b.length - shared);
  };
  const escapeHtml = value => String(value == null ? "" : value).replace(/[&<>"']/g, char => ({
    "&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"
  })[char]);

  function resourcePreferenceKey(resource) {
    let host = "";
    try { host = new URL(resource?.url || "").hostname.toLowerCase().replace(/^www\./, ""); } catch (_) {}
    return [asText(resource?.type || "web", 40).toLowerCase(), host].join("|");
  }

  function resourcePreferenceScore(state, resource) {
    const pref = state?.resourcePreferences?.[resourcePreferenceKey(resource)] || {};
    const opened = Math.min(12, Number(pref.opened) || 0);
    const accepted = Math.min(12, Number(pref.accepted) || 0);
    const dismissed = Math.min(12, Number(pref.dismissed) || 0);
    const ignored = Math.min(12, Number(pref.ignored) || 0);
    return opened * 1.5 + accepted * 2 - dismissed * 1.8 - ignored * 0.8;
  }

  function recordResourceInteraction(id, action) {
    const state = window.__lifelinkBubbleState;
    const resource = state?.resources?.find(item => item && item.id === String(id));
    if (!state || !resource || !["opened", "accepted", "dismissed"].includes(action)) return false;
    if (!state.resourcePreferences || typeof state.resourcePreferences !== "object" || Array.isArray(state.resourcePreferences)) state.resourcePreferences = {};
    const key = resourcePreferenceKey(resource);
    const pref = state.resourcePreferences[key] || (state.resourcePreferences[key] = {
      type: resource.type || "web", host: (() => { try { return new URL(resource.url).hostname } catch (_) { return ""; } })(),
      opened: 0, accepted: 0, dismissed: 0, ignored: 0, updatedAt: now()
    });
    pref[action] = Math.min(100, (Number(pref[action]) || 0) + 1);
    pref.lastResourceId = resource.id;
    pref.updatedAt = now();
    if (action === "opened") {
      resource.lastOpenedAt = now();
      resource.openCount = Math.min(1000, (Number(resource.openCount) || 0) + 1);
    }
    resource.preferenceScore = resourcePreferenceScore(state, resource);
    if (typeof save === "function") save();
    return true;
  }

  function markSuggestionSurfaced(item) {
    if (!item || item.status !== "pending") return false;
    const day = new Date().toISOString().slice(0, 10);
    if (!Array.isArray(item.surfaceDays)) item.surfaceDays = [];
    if (item.lastShownDay === day) return false;
    item.lastShownDay = day;
    item.surfaceDays = unique(item.surfaceDays.concat(day)).slice(-14);
    item.lastShownAt = now();
    return true;
  }

  function learnIgnoredSuggestions(state) {
    let changed = false;
    const current = now();
    state.bubbleSuggestions.forEach(item => {
      if (!item || item.status !== "pending" || item.ignoredLearnedAt) return;
      const age = current - Number(item.createdAt || current);
      const surfaceDays = Array.isArray(item.surfaceDays) ? item.surfaceDays.length : 0;
      if (age < 7 * 86400000 || surfaceDays < 3) return;
      const resource = state.resources.find(entry => entry && entry.id === item.resourceId);
      if (!resource) return;
      if (!state.resourcePreferences || typeof state.resourcePreferences !== "object" || Array.isArray(state.resourcePreferences)) state.resourcePreferences = {};
      const key = resourcePreferenceKey(resource);
      const pref = state.resourcePreferences[key] || (state.resourcePreferences[key] = {
        type: resource.type || "web", host: resourcePreferenceKey(resource).split("|")[1],
        opened: 0, accepted: 0, dismissed: 0, ignored: 0, updatedAt: current
      });
      pref.ignored = Math.min(100, (Number(pref.ignored) || 0) + 1);
      pref.updatedAt = current;
      item.ignoredLearnedAt = current;
      changed = true;
    });
    return changed;
  }

  function ensureArrays(state) {
    let changed = false;
    for (const key of ["bubbles", "resources", "bubbleSuggestions"]) {
      if (!Array.isArray(state[key])) {
        state[key] = [];
        changed = true;
      }
    }
    if (!state.resourcePreferences || typeof state.resourcePreferences !== "object" || Array.isArray(state.resourcePreferences)) {
      state.resourcePreferences = {};
      changed = true;
    }
    if (!state.bubbleEngine || typeof state.bubbleEngine !== "object" || Array.isArray(state.bubbleEngine)) {
      state.bubbleEngine = { version: 1, lastReconciledAt: 0 };
      changed = true;
    }
    if (state.bubbleEngine.version !== 1) {
      state.bubbleEngine.version = 1;
      changed = true;
    }
    if (!state.bubbleEngine.manualTaskAssignments || typeof state.bubbleEngine.manualTaskAssignments !== "object" || Array.isArray(state.bubbleEngine.manualTaskAssignments)) {
      state.bubbleEngine.manualTaskAssignments = {};
      changed = true;
    }
    return changed;
  }

  function upsertResource(state, input) {
    // Keep the existing Bubble resource model in sync with the durable source-observation index.
    // Reuse the index's resolved record: legacy records may have a stable non-hash ID.
    const sourceGroups = {
      "task-link": "lifelink:tasks",
      "tracked-page": "lifelink:page-progress",
      "quicklink": "lifelink:quicklinks",
      "recent-website": "lifelink:recently-opened",
      "app": "lifelink:apps"
    };
    const sourceId = asText(input.sourceId || sourceGroups[input.type] || "lifelink-local", 180);
    const sourceItemId = asText(input.sourceItemId || input.sourceRef || input.url, 240);
    let indexedResource = null;
    if (window.LifeLinkResourceIndex && typeof window.LifeLinkResourceIndex.upsert === "function") {
      const indexed = window.LifeLinkResourceIndex.upsert(state, {
        ...input,
        sourceId,
        sourceItemId
      });
      indexedResource = indexed?.resource || null;
    }
    // The Resource Index owns canonical source observation keys. Reuse the key
    // it actually persisted so legacy refs and newer source records cannot drift.
    const sourceRef = asText(
      indexedResource?.sourceObservations?.find(item =>
        item && item.sourceId === sourceId && item.sourceItemId === sourceItemId
      )?.key || sourceId + ":" + sourceItemId,
      430
    );
    const url = safeUrl(input.url);
    if (!url) return null;
    const id = "resource:" + hash(url);
    let resource = indexedResource || state.resources.find(item => item &&
      (item.id === id || safeUrl(item.url) === url));
    const taskId = asText(input.taskId, 120);
    let changed = false;
    if (!resource) {
      resource = {
        id, type: input.type || "web",
        title: asText(input.title, 180) || new URL(url).hostname,
        url, sourceRefs: [], sourceTypes: [], taskIds: [], bubbleIds: [],
        availability: "available", createdAt: now(), updatedAt: now(),
        acquisition: "local-metadata"
      };
      state.resources.push(resource);
      changed = true;
    }
    if (!Array.isArray(resource.sourceRefs)) resource.sourceRefs = [];
    if (sourceRef && !resource.sourceRefs.includes(sourceRef)) {
      resource.sourceRefs.push(sourceRef);
      changed = true;
    }
    if (!Array.isArray(resource.sourceTypes)) resource.sourceTypes = [];
    const type = asText(input.type || "web", 40);
    if (type && !resource.sourceTypes.includes(type)) {
      resource.sourceTypes.push(type);
      changed = true;
    }
    if (!Array.isArray(resource.taskIds)) resource.taskIds = [];
    if (taskId && !resource.taskIds.includes(taskId)) {
      resource.taskIds.push(taskId);
      changed = true;
    }
    if (!Array.isArray(resource.eventIds)) resource.eventIds = [];
    const eventId = asText(input.eventId, 120);
    if (eventId && !resource.eventIds.includes(eventId)) {
      resource.eventIds.push(eventId);
      changed = true;
    }
    if (input.title && !resource.userEditedTitle && (!resource.title || resource.title === new URL(url).hostname)) {
      const title = asText(input.title, 180);
      if (title && title !== resource.title) {
        resource.title = title;
        changed = true;
      }
    }
    if (!resource.url) { resource.url = url; changed = true; }
    if (changed) resource.updatedAt = now();
    return { resource, changed };
  }

  function collectResources(state) {
    let changed = false;
    const add = input => {
      const result = upsertResource(state, input);
      if (result && result.changed) changed = true;
    };

    (Array.isArray(state.tasks) ? state.tasks : []).forEach(task => {
      if (!task || !task.id) return;
      (Array.isArray(task.links) ? task.links : []).forEach((link, index) => {
        if (!link) return;
        add({
          type: "task-link",
          title: link.t || link.title || task.title,
          url: link.u || link.url || link.href,
          sourceRef: "task:" + task.id + ":link:" + index,
          taskId: task.id
        });
      });
    });

    (Array.isArray(state.pageProgress) ? state.pageProgress : []).forEach(page => {
      if (!page || !page.url) return;
      add({
        type: "tracked-page",
        title: page.title || page.url,
        url: page.url,
        sourceRef: "page-progress:" + (page.id || hash(page.url)),
        taskId: page.taskId || ""
      });
    });

    (Array.isArray(state.links) ? state.links : []).forEach((link, index) => {
      if (!link) return;
      add({
        type: "quicklink",
        title: link.t || link.title || link.name,
        url: link.u || link.url || link.href,
        sourceItemId: String(link.id || link.u || link.url || index)
      });
    });

    // Imported browser bookmarks and tabs are first-class resources too. Only public
    // navigation metadata is indexed; credentials, cookies and protected Vault records
    // are deliberately excluded from this path.
    try {
      const browserRecords = typeof lifeLinkBrowserLibraryRecords === "function" ? lifeLinkBrowserLibraryRecords() : [];
      (Array.isArray(browserRecords) ? browserRecords : []).forEach((item, index) => {
        if (!item || !["bookmark", "tab"].includes(String(item.kind || "").toLowerCase())) return;
        const sourceBrowser = asText(item.sourceBrowser || item.browser || "Browser", 80);
        const sourceProfile = asText(item.sourceProfile || item.profile || "Default", 100);
        add({
          type: item.kind === "bookmark" ? "browser-bookmark" : "browser-tab",
          title: item.title || item.name || item.url,
          url: item.url || item.href,
          sourceRef: "browser:" + sourceBrowser + ":" + sourceProfile + ":" + (item.id || hash(item.url || String(index)))
        });
      });
    } catch (_) {
      // A locked/unavailable browser Vault must not block task or Bubble loading.
    }

    // Recent websites are useful Bubble resources too. The later topic matcher
    // links them only when their title/URL meaningfully overlaps an activity.
    (Array.isArray(state.recentlyOpened) ? state.recentlyOpened : []).forEach((item, index) => {
      if (!item) return;
      add({
        type: "recent-website",
        title: item.name || item.title || item.url,
        url: item.url || item.href,
        sourceRef: "recently-opened:" + (item.id || hash(item.url || String(index)))
      });
    });

    (Array.isArray(state.customApps) ? state.customApps : []).forEach(app => {
      if (!app) return;
      add({
        type: "app",
        title: app.name || app.title,
        url: app.url || app.startUrl,
        sourceRef: "custom-app:" + (app.id || hash(app.url || app.name))
      });
    });

    try {
      if (typeof appShelfRecords === "function") {
        appShelfRecords().forEach(app => {
          if (!app) return;
          add({
            type: "app",
            title: app.name || app.title,
            url: app.url || app.startUrl,
            sourceRef: "app-shelf:" + (app.id || hash(app.url || app.name))
          });
        });
      }
    } catch (_) {
      // Resource indexing must never prevent the workspace from opening.
    }
    migrateLegacyRouteResources(state);
    return changed;
  }

  function hasActiveBareSource(state, baseUrl) {
    const urls = [];
    (Array.isArray(state.tasks) ? state.tasks : []).forEach(task => {
      (Array.isArray(task?.links) ? task.links : []).forEach(link => urls.push(link?.u || link?.url || link?.href));
    });
    (Array.isArray(state.pageProgress) ? state.pageProgress : []).forEach(item => urls.push(item?.url || item?.href));
    (Array.isArray(state.links) ? state.links : []).forEach(item => urls.push(item?.u || item?.url || item?.href));
    (Array.isArray(state.recentlyOpened) ? state.recentlyOpened : []).forEach(item => urls.push(item?.url || item?.href));
    (Array.isArray(state.customApps) ? state.customApps : []).forEach(item => urls.push(item?.url || item?.startUrl));
    try {
      const records = typeof lifeLinkBrowserLibraryRecords === "function" ? lifeLinkBrowserLibraryRecords() : [];
      (Array.isArray(records) ? records : []).forEach(item => urls.push(item?.url || item?.href));
    } catch (_) {}
    try {
      if (typeof appShelfRecords === "function") {
        const records = appShelfRecords();
        (Array.isArray(records) ? records : []).forEach(item => urls.push(item?.url || item?.startUrl));
      }
    } catch (_) {}
    return urls.some(value => bareSourceUrl(value) === baseUrl);
  }

  function migrateLegacyRouteResources(state) {
    const resources = Array.isArray(state.resources) ? state.resources : [];
    const routes = resources.filter(resource => resource && routeBaseUrl(resource.canonicalUrl || resource.url));
    routes.forEach(route => {
      const baseUrl = routeBaseUrl(route.canonicalUrl || route.url);
      if (!baseUrl || hasActiveBareSource(state, baseUrl)) return;
      const legacy = resources.find(resource =>
        resource && resource !== route && !resource.supersededByRoute &&
        bareSourceUrl(resource.canonicalUrl || resource.url) === baseUrl
      );
      if (!legacy) return;
      // Source observations are authoritative even when a provider is temporarily locked
      // and its current in-memory snapshot cannot be read.
      const hasOtherLiveObservation = (Array.isArray(legacy.sourceObservations) ? legacy.sourceObservations : [])
        .some(observation => observation && observation.type !== "task-link" &&
          ["present", "source-unavailable"].includes(observation.status));
      if (hasOtherLiveObservation) return;
      // An explicit user-created resource-to-Bubble link is an intentional
      // exception to route migration. Keep the base resource visible and linked.
      const hasManualBubblePin = Object.values(legacy.bubbleLinkOverrides || {}).some(value => value === true);
      if (hasManualBubblePin) return;
      const routeTaskIds = unique(Array.isArray(route.taskIds) ? route.taskIds : []);
      const oldTaskIds = unique(Array.isArray(legacy.taskIds) ? legacy.taskIds : []);
      const migratedTaskIds = oldTaskIds.filter(id => routeTaskIds.includes(id));
      if (!migratedTaskIds.length) return;
      legacy.taskIds = oldTaskIds.filter(id => !migratedTaskIds.includes(id));
      const nowAt = now();
      (Array.isArray(legacy.sourceObservations) ? legacy.sourceObservations : []).forEach(observation => {
        if (!observation || observation.type !== "task-link") return;
        if (migratedTaskIds.some(id => String(observation.sourceItemId || "").startsWith("task:" + id + ":link:"))) {
          observation.status = "absent";
          observation.lastAbsentAt = nowAt;
        }
      });
      // Do not hide a legacy resource that still belongs to another task.
      if (legacy.taskIds.length) return;
      legacy.supersededByRoute = String(route.url || route.canonicalUrl || "");
      (Array.isArray(state.bubbles) ? state.bubbles : []).forEach(bubble => {
        if (!bubble) return;
        const linkedFromResource = (Array.isArray(legacy.bubbleIds) ? legacy.bubbleIds : []).includes(bubble.id);
        const linkedFromBubble = Array.isArray(bubble.resourceIds) && bubble.resourceIds.includes(legacy.id);
        if (!linkedFromResource && !linkedFromBubble) return;
        legacy.bubbleIds = (Array.isArray(legacy.bubbleIds) ? legacy.bubbleIds : []).filter(id => id !== bubble.id);
        bubble.resourceIds = (Array.isArray(bubble.resourceIds) ? bubble.resourceIds : []).filter(id => id !== legacy.id);
      });
    });
  }

  function taskResourceIds(state, taskId) {
    return state.resources
      .filter(resource => !resource.supersededByRoute && Array.isArray(resource.taskIds) && resource.taskIds.includes(String(taskId)))
      .map(resource => resource.id);
  }

  function taskRelation(a, b, resourcesByTask) {
    if (a.sid && b.sid && String(a.sid) === String(b.sid)) return { strong: true, reason: "same-source-activity" };
    const sharedSources = intersection(
      Array.isArray(a.aiSources) ? a.aiSources.map(String) : [],
      Array.isArray(b.aiSources) ? b.aiSources.map(String) : []
    );
    if (sharedSources.length) return { strong: true, reason: "shared-source-record" };
    const sharedResources = intersection(resourcesByTask.get(String(a.id)) || [], resourcesByTask.get(String(b.id)) || []);
    if (sharedResources.length) return { strong: true, reason: "shared-resource" };

    const aTokens = tokens(String(a.title || "") + " " + String(a.notes || ""));
    const bTokens = tokens(String(b.title || "") + " " + String(b.notes || ""));
    const shared = intersection(aTokens, bTokens);
    const score = jaccard(aTokens, bTokens);
    if (shared.length >= 2 && score >= 0.5) return { strong: true, reason: "shared-topic", topic: shared.slice(0, 2).join(" ") };
    return { strong: false, weak: shared.length > 0 && score >= 0.18, reason: "possible-topic", topic: shared[0] || "" };
  }

  function inferBubbleTitle(tasks, reason) {
    const titleTokens = tasks.map(task => tokens(task.title || ""));
    const shared = titleTokens.length > 1
      ? titleTokens.reduce((common, current) => intersection(common, current), titleTokens[0].slice())
      : [];
    if (shared.length) return shared.slice(0, 2).map(word => word.charAt(0).toUpperCase() + word.slice(1)).join(" ") + " · activity";
    if (reason === "shared-resource") return asText(tasks[0].title, 100) || "Shared activity";
    return asText(tasks[0].title, 100) || "Activity";
  }

  function buildClusters(tasks, state) {
    const parent = tasks.map((_, index) => index);
    const find = index => {
      while (parent[index] !== index) {
        parent[index] = parent[parent[index]];
        index = parent[index];
      }
      return index;
    };
    const join = (a, b) => {
      const rootA = find(a), rootB = find(b);
      if (rootA !== rootB) parent[rootB] = rootA;
    };
    const resourceMap = new Map(tasks.map(task => [String(task.id), taskResourceIds(state, task.id)]));
    const reasons = new Map();
    for (let i = 0; i < tasks.length; i++) {
      for (let j = i + 1; j < tasks.length; j++) {
        const relation = taskRelation(tasks[i], tasks[j], resourceMap);
        if (relation.strong) {
          join(i, j);
          reasons.set(find(i), relation);
        }
      }
    }
    const groups = new Map();
    tasks.forEach((task, index) => {
      const root = find(index);
      if (!groups.has(root)) groups.set(root, []);
      groups.get(root).push(task);
    });
    return Array.from(groups.values()).map(group => {
      let relation = { reason: "single-task-activity" };
      if (group.length > 1) {
        for (let i = 0; i < group.length && relation.reason === "single-task-activity"; i++) {
          for (let j = i + 1; j < group.length; j++) {
            const candidate = taskRelation(group[i], group[j], resourceMap);
            if (candidate.strong) { relation = candidate; break; }
          }
        }
      }
      return { tasks: group, reason: relation.reason, topic: relation.topic || "" };
    });
  }

  function attachResourceToBubble(state, resource, bubble, origin = "manual") {
    if (!resource || !bubble) return false;
    if (origin === "auto" && resource.bubbleLinkOverrides?.[bubble.id] === false) return false;
    let changed = false;
    if (!Array.isArray(resource.bubbleIds)) resource.bubbleIds = [];
    if (!resource.bubbleIds.includes(bubble.id)) {
      resource.bubbleIds.push(bubble.id);
      changed = true;
    }
    if (!Array.isArray(bubble.resourceIds)) bubble.resourceIds = [];
    if (!bubble.resourceIds.includes(resource.id)) {
      bubble.resourceIds.push(resource.id);
      changed = true;
    }
    return changed;
  }

  function detachResourceFromBubble(resource, bubble) {
    if (!resource || !bubble) return false;
    if (!resource.bubbleLinkOverrides || typeof resource.bubbleLinkOverrides !== "object") resource.bubbleLinkOverrides = {};
    resource.bubbleLinkOverrides[bubble.id] = false;
    resource.bubbleIds = (Array.isArray(resource.bubbleIds) ? resource.bubbleIds : []).filter(id => id !== bubble.id);
    bubble.resourceIds = (Array.isArray(bubble.resourceIds) ? bubble.resourceIds : []).filter(id => id !== resource.id);
    return true;
  }

  function attachEventToBubble(state, event, bubble, origin = "auto") {
    if (!event || !bubble) return false;
    if (origin === "auto" && event.bubbleLinkOverrides?.[bubble.id] === false) return false;
    let changed = false;
    if (!Array.isArray(event.bubbleIds)) event.bubbleIds = [];
    if (!event.bubbleIds.includes(bubble.id)) {
      event.bubbleIds.push(bubble.id);
      changed = true;
    }
    if (!Array.isArray(bubble.eventIds)) bubble.eventIds = [];
    if (!bubble.eventIds.includes(event.id)) {
      bubble.eventIds.push(event.id);
      changed = true;
    }
    return changed;
  }

  function detachEventFromBubble(event, bubble) {
    if (!event || !bubble) return false;
    if (!event.bubbleLinkOverrides || typeof event.bubbleLinkOverrides !== "object") event.bubbleLinkOverrides = {};
    event.bubbleLinkOverrides[bubble.id] = false;
    event.bubbleIds = (Array.isArray(event.bubbleIds) ? event.bubbleIds : []).filter(id => id !== bubble.id);
    bubble.eventIds = (Array.isArray(bubble.eventIds) ? bubble.eventIds : []).filter(id => id !== event.id);
    return true;
  }

  function suggestResourceLink(state, resource, bubble, confidence, reason) {
    const id = "bubble-suggestion:" + hash(resource.id + "|" + bubble.id);
    let suggestion = state.bubbleSuggestions.find(item => item && item.id === id);
    if (suggestion) return false;
    suggestion = {
      id, type: "resource-to-bubble", resourceId: resource.id, bubbleId: bubble.id,
      confidence: Math.max(0, Math.min(1, Number(confidence) || 0)),
      reason: asText(reason, 180) || "This resource may relate to the activity.",
      status: "pending", createdAt: now()
    };
    state.bubbleSuggestions.push(suggestion);
    return true;
  }

  function applyManualTaskAssignments(clusters, state, allTasks = []) {
    const assignments = state.bubbleEngine.manualTaskAssignments || {};
    const manualGroups = new Map();
    const automaticClusters = [];
    const seenTasks = new Set();
    const addManualTask = task => {
      const taskId = String(task?.id || "");
      const bubbleId = String(assignments[taskId] || "");
      if (!taskId || !bubbleId) return false;
      if (!manualGroups.has(bubbleId)) manualGroups.set(bubbleId, []);
      if (!seenTasks.has(taskId)) manualGroups.get(bubbleId).push(task);
      seenTasks.add(taskId);
      return true;
    };
    (Array.isArray(clusters) ? clusters : []).forEach(cluster => {
      const remaining = [];
      (Array.isArray(cluster.tasks) ? cluster.tasks : []).forEach(task => {
        if (!addManualTask(task)) remaining.push(task);
      });
      if (remaining.length) automaticClusters.push({ ...cluster, tasks: remaining });
    });
    // Keep explicit user groups active even when automatic grouping is disabled.
    (Array.isArray(allTasks) ? allTasks : []).forEach(addManualTask);
    manualGroups.forEach((groupTasks, bubbleId) => {
      if (groupTasks.length) automaticClusters.push({
        tasks: groupTasks, reason: "manual-user-group", topic: "", manual: true, bubbleId
      });
    });
    return automaticClusters;
  }

  function reconcile(state) {
    if (!state || typeof state !== "object") return false;
    const before = JSON.stringify([
      state.bubbles || [], state.resources || [], state.events || [], state.bubbleSuggestions || [],
      state.bubbleEngine?.manualTaskAssignments || {},
      (state.tasks || []).map(task => [task.id, task.autoBubbleId, task.bubbleIds])
    ]);
    ensureArrays(state);
    collectResources(state);

    const tasks = (Array.isArray(state.tasks) ? state.tasks : [])
      .filter(task => task && task.id)
      .slice(-300);
    const automaticEnabled = !(state.p && state.p.automaticBubbles === false);
    const clusters = applyManualTaskAssignments(
      automaticEnabled ? buildClusters(tasks, state) : [],
      state,
      tasks
    );
    const usedBubbleIds = new Set();
    const assignedBubbles = [];
    clusters.forEach(cluster => {
      const taskIds = cluster.tasks.map(task => String(task.id));
      const oldCandidates = cluster.manual ? [] : state.bubbles
        .filter(bubble => bubble && bubble.autoGenerated === true && !usedBubbleIds.has(bubble.id))
        .map(bubble => ({ bubble, overlap: intersection((bubble.taskIds || []).map(String), taskIds).length }))
        .filter(item => item.overlap > 0)
        .sort((a, b) => b.overlap - a.overlap);
      let bubble = cluster.manual
        ? state.bubbles.find(item => item && String(item.id) === String(cluster.bubbleId)) || null
        : (oldCandidates.length ? oldCandidates[0].bubble : null);
      if (!bubble) {
        const first = cluster.tasks.slice().sort((a, b) =>
          Number(a.createdAt || 0) - Number(b.createdAt || 0) || String(a.id).localeCompare(String(b.id))
        )[0];
        bubble = {
          id: cluster.manual ? String(cluster.bubbleId) : "bubble:auto:" + hash(first.id),
          title: "", type: "activity", autoGenerated: !cluster.manual,
          manualManaged: !!cluster.manual, confidence: 1, taskIds: [],
          resourceIds: [], eventIds: [], createdAt: now(), updatedAt: now(),
          origin: cluster.manual ? "user-managed" : "local-resource-intelligence"
        };
        state.bubbles.push(bubble);
      }
      usedBubbleIds.add(bubble.id);
      const oldTitle = String(bubble.title || "");
      if (!bubble.titleManual) bubble.title = inferBubbleTitle(cluster.tasks, cluster.reason);
      bubble.type = "activity";
      bubble.autoGenerated = !cluster.manual;
      if (cluster.manual) bubble.manualManaged = true;
      bubble.confidence = 1;
      bubble.reason = cluster.reason;
      bubble.taskIds = unique(taskIds);
      if (!Array.isArray(bubble.resourceIds)) bubble.resourceIds = [];
      if (!Array.isArray(bubble.eventIds)) bubble.eventIds = [];
      if (!Number.isFinite(Number(bubble.createdAt))) bubble.createdAt = now();
      if (oldTitle !== bubble.title || JSON.stringify(bubble.taskIds) !== JSON.stringify(taskIds)) bubble.updatedAt = now();
      assignedBubbles.push(bubble);

      cluster.tasks.forEach(task => {
        const previous = Array.isArray(task.bubbleIds) ? task.bubbleIds.map(String) : [];
        const manual = previous.filter(id => {
          const existing = state.bubbles.find(item => item && item.id === id);
          return existing && existing.autoGenerated !== true;
        });
        task.autoBubbleId = bubble.id;
        task.bubbleIds = unique(manual.concat([bubble.id]));
      });

      cluster.tasks.forEach(task => {
        taskResourceIds(state, task.id).forEach(resourceId => {
          const resource = state.resources.find(item => item && item.id === resourceId);
          if (resource) attachResourceToBubble(state, resource, bubble, "auto");
        });
      });
    });

    // Link every resource that has a meaningful topic match. Direct title
    // overlap is intentionally stronger than unrelated URL/description text,
    // so a Bubble can collect several useful links without waiting for approval.
    state.resources.forEach(resource => {
      if (resource?.supersededByRoute) return;
      const titleTokens = tokens(resource.title || "");
      const resourceTokens = tokens([resource.title, resource.description, resource.url].filter(Boolean).join(" "));
      if (!resourceTokens.length) return;
      assignedBubbles.forEach(bubble => {
        const bubbleTasks = tasks.filter(task => (bubble.taskIds || []).includes(String(task.id)));
        const activityTitleTokens = unique(bubbleTasks.flatMap(task => tokens(String(task.title || ""))));
        const activityTokens = unique(bubbleTasks.flatMap(task => tokens(String(task.title || "") + " " + String(task.notes || ""))));
        const titleShared = intersection(titleTokens, activityTitleTokens);
        const shared = intersection(resourceTokens, activityTokens);
        const score = jaccard(resourceTokens, activityTokens);
        if (shared.length && (titleShared.length > 0 || (shared.length >= 2 && score >= 0.2))) {
          attachResourceToBubble(state, resource, bubble, "auto");
          const legacy = state.bubbleSuggestions.find(item =>
            item && item.status === "pending" && item.resourceId === resource.id && item.bubbleId === bubble.id
          );
          if (legacy) { legacy.status = "accepted"; legacy.decidedAt = now(); }
        } else if (shared.length && score >= 0.12) {
          // Ambiguous one-topic matches are reviewable, never silently linked.
          suggestResourceLink(state, resource, bubble, Math.min(0.79, 0.42 + score), "Shares the topic " + shared.slice(0, 2).join(", ") + " with this activity.");
        }
      });
    });

    // Calendar events are first-class Bubble resources. Each relevant future
    // event may belong to several Bubbles; expired events are detached and can
    // be re-linked automatically if their date is moved into the future.
    const events = Array.isArray(state.events) ? state.events : [];
    events.forEach(event => {
      if (!event || !event.id) return;
      if (eventIsPast(event) || event.status === "cancelled" || event.deleted === true) {
        const linkedIds = new Set(Array.isArray(event.bubbleIds) ? event.bubbleIds.map(String) : []);
        (state.bubbles || []).forEach(bubble => {
          if (linkedIds.has(String(bubble.id)) || (Array.isArray(bubble.eventIds) && bubble.eventIds.includes(event.id))) {
            bubble.eventIds = (Array.isArray(bubble.eventIds) ? bubble.eventIds : []).filter(id => String(id) !== String(event.id));
          }
        });
        event.bubbleIds = [];
        return;
      }
      const eventTitleTokens = tokens(event.title || event.summary || "");
      const eventTokens = tokens([event.title, event.summary, event.description, event.location].filter(Boolean).join(" "));
      if (!eventTokens.length) return;
      assignedBubbles.forEach(bubble => {
        const bubbleTasks = tasks.filter(task => (bubble.taskIds || []).includes(String(task.id)));
        const activityTitleTokens = unique(bubbleTasks.flatMap(task => tokens(String(task.title || ""))));
        const activityTokens = unique(bubbleTasks.flatMap(task => tokens(String(task.title || "") + " " + String(task.notes || ""))));
        const titleShared = intersection(eventTitleTokens, activityTitleTokens);
        const shared = intersection(eventTokens, activityTokens);
        const score = jaccard(eventTokens, activityTokens);
        if (shared.length && (titleShared.length > 0 || (shared.length >= 2 && score >= 0.2))) {
          attachEventToBubble(state, event, bubble, "auto");
        }
      });
    });

    state.bubbleEngine.lastReconciledAt = now();
    return before !== JSON.stringify([
      state.bubbles, state.resources, state.events || [], state.bubbleSuggestions,
      state.bubbleEngine.manualTaskAssignments,
      tasks.map(task => [task.id, task.autoBubbleId, task.bubbleIds])
    ]);
  }

  function taskGroups(tasks) {
    const groups = new Map();
    (Array.isArray(tasks) ? tasks : []).forEach(task => {
      const bubbleId = String(task.autoBubbleId || (Array.isArray(task.bubbleIds) ? task.bubbleIds.find(Boolean) : "") || "bubble:auto:" + hash(task.id));
      const bubble = (Array.isArray(window.__lifelinkBubbleState?.bubbles) ? window.__lifelinkBubbleState.bubbles : [])
        .find(item => item && item.id === bubbleId);
      if (!groups.has(bubbleId)) {
        groups.set(bubbleId, { key: bubbleId, tasks: [], source: bubble?.title || asText(task.title, 100), bubble });
      }
      groups.get(bubbleId).tasks.push(task);
    });
    return Array.from(groups.values());
  }

  function bindState(state) {
    window.__lifelinkBubbleState = state;
  }

  function ensureBubbleRecord(state, bubbleId) {
    if (!state || !bubbleId) return null;
    if (!Array.isArray(state.bubbles)) state.bubbles = [];
    let bubble = state.bubbles.find(item => item && String(item.id) === String(bubbleId));
    if (bubble) return bubble;
    const tasks = (Array.isArray(state.tasks) ? state.tasks : []).filter(task => {
      if (!task || !task.id) return false;
      const assigned = String(task.autoBubbleId || (Array.isArray(task.bubbleIds) ? task.bubbleIds.find(Boolean) : "") || "bubble:auto:" + hash(task.id));
      return assigned === String(bubbleId);
    });
    if (!tasks.length) return null;
    const taskIds = tasks.map(task => String(task.id));
    bubble = {
      id: String(bubbleId),
      title: asText(tasks[0].title, 100) || "Focus Bubble",
      autoGenerated: true,
      taskIds,
      resourceIds: [],
      eventIds: [],
      createdAt: now(),
      updatedAt: now()
    };
    state.bubbles.push(bubble);
    tasks.forEach(task => {
      task.autoBubbleId = bubble.id;
      if (!Array.isArray(task.bubbleIds)) task.bubbleIds = [];
      if (!task.bubbleIds.includes(bubble.id)) task.bubbleIds.push(bubble.id);
    });
    return bubble;
  }

  function localDayKey(date = new Date()) {
    return date.getFullYear() + "-" + String(date.getMonth() + 1).padStart(2, "0") + "-" + String(date.getDate()).padStart(2, "0");
  }

  function eventIsPast(event, at = now()) {
    if (!event || typeof event !== "object") return false;
    const explicitDateTime = event.dueDateTime?.dateTime || event.dueAt ||
      event.end?.dateTime || event.endDateTime || event.start?.dateTime || "";
    const dateOnly = event.dueDate || event.due || event.endDate || event.date || event.start?.date || "";
    const clock = String(event.dueTime || event.time || event.startTime || "").trim();
    const timedDate = dateOnly && /^\d{1,2}:\d{2}(?::\d{2})?$/.test(clock)
      ? String(dateOnly).slice(0, 10) + "T" + clock : "";
    const value = String(explicitDateTime || timedDate || dateOnly || "").trim();
    const match = value.match(/^(\d{4}-\d{2}-\d{2})(?:[T ](\d{2}:\d{2}(?::\d{2})?(?:\.\d+)?(?:Z|[+-]\d{2}:?\d{2})?))?/);
    if (!match) return false;
    const today = localDayKey(new Date(at));
    if (match[1] < today) return true;
    if (match[1] > today || !match[2]) return false;
    const timestamp = Date.parse(value);
    return Number.isFinite(timestamp) && timestamp < Number(at);
  }

  function resourcesForBubble(bubbleId) {
    const state = window.__lifelinkBubbleState;
    if (!state || !Array.isArray(state.resources)) return [];
    return state.resources.filter(resource =>
      resource && Array.isArray(resource.bubbleIds) && resource.bubbleIds.includes(String(bubbleId))
    );
  }

  function eventsForBubble(bubbleId) {
    const state = window.__lifelinkBubbleState;
    if (!state || !Array.isArray(state.events)) return [];
    return state.events.filter(event =>
      event && !eventIsPast(event) && Array.isArray(event.bubbleIds) && event.bubbleIds.includes(String(bubbleId))
    );
  }

  function linkResourceToBubble(resourceId, bubbleId) {
    const state = window.__lifelinkBubbleState;
    if (!state) return false;
    collectResources(state);
    const resource = state.resources?.find(item => item && item.id === String(resourceId));
    const bubble = ensureBubbleRecord(state, String(bubbleId));
    if (!resource || !bubble) return false;
    if (!resource.bubbleLinkOverrides || typeof resource.bubbleLinkOverrides !== "object") resource.bubbleLinkOverrides = {};
    resource.bubbleLinkOverrides[bubble.id] = true;
    return attachResourceToBubble(state, resource, bubble, "manual") ||
      (Array.isArray(resource.bubbleIds) && resource.bubbleIds.includes(bubble.id) &&
       Array.isArray(bubble.resourceIds) && bubble.resourceIds.includes(resource.id));
  }

  function unlinkResourceFromBubble(resourceId, bubbleId) {
    const state = window.__lifelinkBubbleState;
    const resource = state?.resources?.find(item => item && item.id === String(resourceId));
    const bubble = state?.bubbles?.find(item => item && item.id === String(bubbleId));
    if (!resource || !bubble) return false;
    return detachResourceFromBubble(resource, bubble);
  }

  function linkEventToBubble(eventId, bubbleId) {
    const state = window.__lifelinkBubbleState;
    const event = state?.events?.find(item => item && item.id === String(eventId));
    const bubble = ensureBubbleRecord(state, String(bubbleId));
    if (!event || eventIsPast(event) || !bubble) return false;
    if (!event.bubbleLinkOverrides || typeof event.bubbleLinkOverrides !== "object") event.bubbleLinkOverrides = {};
    event.bubbleLinkOverrides[bubble.id] = true;
    return attachEventToBubble(state, event, bubble, "manual") ||
      (Array.isArray(event.bubbleIds) && event.bubbleIds.includes(bubble.id) &&
       Array.isArray(bubble.eventIds) && bubble.eventIds.includes(event.id));
  }

  function unlinkEventFromBubble(eventId, bubbleId) {
    const state = window.__lifelinkBubbleState;
    const event = state?.events?.find(item => item && item.id === String(eventId));
    const bubble = state?.bubbles?.find(item => item && item.id === String(bubbleId));
    if (!event || !bubble) return false;
    return detachEventFromBubble(event, bubble);
  }

  function createManualGroup(title, taskIds) {
    const state = window.__lifelinkBubbleState;
    if (!state) return "";
    ensureArrays(state);
    const ids = unique((Array.isArray(taskIds) ? taskIds : []).map(value => String(value || "")))
      .filter(id => state.tasks.some(task => task && String(task.id) === id));
    const name = asText(title, 100);
    if (ids.length < 2 || !name) return "";
    const groupId = "bubble:manual:" + hash(ids.slice().sort().join("|") + "|" + now() + "|" + Math.random());
    const bubble = {
      id: groupId, title: name, titleManual: true, manualManaged: true,
      autoGenerated: false, type: "activity", confidence: 1,
      reason: "manual-user-group", taskIds: ids.slice(), resourceIds: [], eventIds: [],
      createdAt: now(), updatedAt: now(), origin: "user-managed"
    };
    state.bubbles.push(bubble);
    ids.forEach(taskId => {
      const task = state.tasks.find(item => String(item.id) === taskId);
      if (!task) return;
      const previousPrimary = String(task.autoBubbleId || (task.bubbleIds || [])[0] || "");
      const previousBubble = state.bubbles.find(item => item && item.id === previousPrimary);
      let remainingTaskIds = [];
      if (previousBubble && previousBubble.id !== groupId) {
        previousBubble.taskIds = (previousBubble.taskIds || []).map(String).filter(id => id !== taskId);
        remainingTaskIds = previousBubble.taskIds.map(String);
        previousBubble.updatedAt = now();
      }

      // Move task-specific resources to the new Bubble. Keep a resource linked
      // to the old Bubble when at least one task left there still uses it.
      taskResourceIds(state, taskId).forEach(resourceId => {
        const resource = state.resources.find(item => item && String(item.id) === String(resourceId));
        if (!resource) return;
        if (previousBubble && previousBubble.id !== groupId &&
            (resource.bubbleIds || []).map(String).includes(previousBubble.id)) {
          const stillUsedByPreviousBubble = (Array.isArray(resource.taskIds) ? resource.taskIds : [])
            .some(id => remainingTaskIds.includes(String(id)));
          if (!stillUsedByPreviousBubble) detachResourceFromBubble(resource, previousBubble);
        }
        attachResourceToBubble(state, resource, bubble, "manual");
      });

      // Calendar events follow the same rule: move an event only when none
      // of the tasks remaining in the previous Bubble still references it.
      (state.events || []).forEach(event => {
        const relatedTasks = unique([event?.taskId, ...(Array.isArray(event?.taskIds) ? event.taskIds : [])].filter(Boolean).map(String));
        if (!relatedTasks.includes(taskId)) return;
        if (previousBubble && previousBubble.id !== groupId &&
            (event.bubbleIds || []).map(String).includes(previousBubble.id)) {
          const stillUsedByPreviousBubble = relatedTasks.some(id => remainingTaskIds.includes(id));
          if (!stillUsedByPreviousBubble) detachEventFromBubble(event, previousBubble);
        }
        attachEventToBubble(state, event, bubble, "manual");
      });

      state.bubbleEngine.manualTaskAssignments[taskId] = groupId;
      task.autoBubbleId = groupId;
      task.bubbleIds = unique((task.bubbleIds || []).map(String).filter(id => id !== previousPrimary).concat([groupId]));
    });
    return groupId;
  }
  function renameBubble(bubbleId, title) {
    const state = window.__lifelinkBubbleState;
    const bubble = state?.bubbles?.find(item => item && String(item.id) === String(bubbleId));
    const name = asText(title, 100);
    if (!bubble || !name) return false;
    if (bubble.title === name && bubble.titleManual === true) return false;
    bubble.title = name;
    bubble.titleManual = true;
    bubble.updatedAt = now();
    return true;
  }

  function bubbleTaskIds(state, bubbleId) {
    const bubble = state?.bubbles?.find(item => item && String(item.id) === String(bubbleId));
    const listed = Array.isArray(bubble?.taskIds) ? bubble.taskIds.map(String) : [];
    const assigned = (Array.isArray(state?.tasks) ? state.tasks : [])
      .filter(task => String(task.autoBubbleId || (task.bubbleIds || [])[0] || "") === String(bubbleId))
      .map(task => String(task.id));
    return unique(listed.concat(assigned)).filter(id => (state.tasks || []).some(task => String(task.id) === id));
  }

  function mergeBubbles(sourceId, targetId) {
    const state = window.__lifelinkBubbleState;
    const sourceKey = String(sourceId || ""), targetKey = String(targetId || "");
    if (!state || !sourceKey || !targetKey || sourceKey === targetKey) return false;
    ensureArrays(state);
    const source = state.bubbles.find(item => item && String(item.id) === sourceKey);
    const target = state.bubbles.find(item => item && String(item.id) === targetKey);
    if (!source || !target) return false;
    const taskIds = unique(bubbleTaskIds(state, sourceKey).concat(bubbleTaskIds(state, targetKey)));
    if (!taskIds.length) return false;
    taskIds.forEach(id => { state.bubbleEngine.manualTaskAssignments[id] = targetKey; });
    target.manualManaged = true;
    target.autoGenerated = false;
    target.titleManual = true;
    target.taskIds = taskIds;
    target.updatedAt = now();
    taskIds.forEach(id => {
      const task = state.tasks.find(item => String(item.id) === id);
      if (!task) return;
      task.autoBubbleId = targetKey;
      task.bubbleIds = unique((task.bubbleIds || []).map(String).filter(id => id !== sourceKey && id !== targetKey).concat([targetKey]));
    });
    (state.resources || []).forEach(resource => {
      if (!resource || !(resource.bubbleIds || []).map(String).includes(sourceKey)) return;
      detachResourceFromBubble(resource, source);
      resource.bubbleLinkOverrides = resource.bubbleLinkOverrides || {};
      resource.bubbleLinkOverrides[targetKey] = true;
      attachResourceToBubble(state, resource, target, "manual");
    });
    (state.events || []).forEach(event => {
      if (!event || !(event.bubbleIds || []).map(String).includes(sourceKey)) return;
      detachEventFromBubble(event, source);
      event.bubbleLinkOverrides = event.bubbleLinkOverrides || {};
      event.bubbleLinkOverrides[targetKey] = true;
      attachEventToBubble(state, event, target, "manual");
    });
    (state.bubbleSuggestions || []).forEach(item => {
      if (item && item.status === "pending" && String(item.bubbleId) === sourceKey) item.bubbleId = targetKey;
    });
    state.bubbles = state.bubbles.filter(item => String(item.id) !== sourceKey);
    return true;
  }

  function splitTaskFromBubble(bubbleId, taskId) {
    const state = window.__lifelinkBubbleState;
    const bubbleKey = String(bubbleId || ""), taskKey = String(taskId || "");
    if (!state || !bubbleKey || !taskKey) return "";
    ensureArrays(state);
    const bubble = state.bubbles.find(item => item && String(item.id) === bubbleKey);
    const task = state.tasks?.find(item => String(item.id) === taskKey);
    const members = bubbleTaskIds(state, bubbleKey);
    if (!bubble || !task || !members.includes(taskKey) || members.length < 2) return "";
    const newId = "bubble:manual:split:" + hash(taskKey + "|" + now() + "|" + Math.random());
    state.bubbleEngine.manualTaskAssignments[taskKey] = newId;
    const newBubble = {
      id: newId, title: asText(task.title, 100) || "Focus Bubble", titleManual: true,
      manualManaged: true, autoGenerated: false, type: "activity", confidence: 1,
      reason: "manual-user-split", taskIds: [taskKey], resourceIds: [], eventIds: [],
      createdAt: now(), updatedAt: now(), origin: "user-managed"
    };
    state.bubbles.push(newBubble);
    task.autoBubbleId = newId;
    task.bubbleIds = unique((task.bubbleIds || []).map(String).filter(id => id !== bubbleKey).concat([newId]));
    bubble.taskIds = members.filter(id => id !== taskKey);
    bubble.updatedAt = now();
    taskResourceIds(state, taskKey).forEach(resourceId => {
      const resource = state.resources.find(item => item && String(item.id) === String(resourceId));
      if (!resource) return;
      const sharedWithRemainingTask = (Array.isArray(resource.taskIds) ? resource.taskIds : [])
        .some(id => String(id) !== taskKey && members.includes(String(id)));
      if (!sharedWithRemainingTask) detachResourceFromBubble(resource, bubble);
      attachResourceToBubble(state, resource, newBubble, "manual");
    });
    (state.events || []).forEach(event => {
      if (!event) return;
      const relatedTasks = unique([event.taskId, ...(Array.isArray(event.taskIds) ? event.taskIds : [])]
        .filter(Boolean).map(String));
      if (!relatedTasks.includes(taskKey)) return;
      const sharedWithRemainingTask = relatedTasks.some(id => id !== taskKey && members.includes(id));
      if (!sharedWithRemainingTask && (event.bubbleIds || []).map(String).includes(bubbleKey)) {
        detachEventFromBubble(event, bubble);
      }
      attachEventToBubble(state, event, newBubble, "manual");
    });
    return newId;
  }

  function suggestionsHtml() {
    // Retain adaptive learning for legacy suggestions without showing manual approval UI.
    const state = window.__lifelinkBubbleState;
    if (!state || !Array.isArray(state.bubbleSuggestions)) return "";
    const pending = state.bubbleSuggestions.filter(item => item && item.status === "pending");
    const exposureChanged = pending.some(markSuggestionSurfaced);
    const ignoredChanged = learnIgnoredSuggestions(state);
    if ((exposureChanged || ignoredChanged) && typeof save === "function") save();
    return "";
  }

  function acceptSuggestion(id) {
    const state = window.__lifelinkBubbleState;
    const item = state?.bubbleSuggestions?.find(entry => entry && entry.id === String(id));
    if (!item || item.status !== "pending") return false;
    const resource = state.resources.find(entry => entry && entry.id === item.resourceId);
    const bubble = state.bubbles.find(entry => entry && entry.id === item.bubbleId);
    if (!resource || !bubble) return false;
    item.status = "accepted";
    item.decidedAt = now();
    recordResourceInteraction(resource.id, "accepted");
    attachResourceToBubble(state, resource, bubble);
    return true;
  }

  function dismissSuggestion(id) {
    const state = window.__lifelinkBubbleState;
    const item = state?.bubbleSuggestions?.find(entry => entry && entry.id === String(id));
    if (!item || item.status !== "pending") return false;
    item.status = "dismissed";
    item.decidedAt = now();
    recordResourceInteraction(item.resourceId, "dismissed");
    return true;
  }

  function openResource(id, options = {}) {
    const state = window.__lifelinkBubbleState;
    const resource = state?.resources?.find(item => item && item.id === String(id));
    if (!resource || !safeUrl(resource.url)) {
      if (typeof toast === "function") toast("This resource no longer has a valid web destination.");
      return false;
    }
    recordResourceInteraction(resource.id, "opened");
    const bubbleId = String(options?.bubbleId || (resource.bubbleIds || [])[0] || "");
    const app = {
      id: "bubble-resource:" + resource.id,
      name: resource.title || "Bubble resource",
      url: resource.url,
      category: "Bubble resource",
      openInNewPane: true,
      openExternal: options?.openExternal === true,
      bubbleWindow: !!bubbleId,
      bubbleId,
      bubbleName: String(options?.bubbleName || "Task Bubble")
    };
    if (typeof openBrowser === "function") {
      openBrowser(resource.url, app);
      return true;
    }
    window.open(resource.url, "_blank", "noopener");
    return true;
  }

  const api = {
    reconcile,
    bindState,
    taskGroups,
    createManualGroup,
    resourcesForBubble,
    eventsForBubble,
    eventIsPast,
    ensureBubble: bubbleId => ensureBubbleRecord(window.__lifelinkBubbleState, String(bubbleId)),
    linkResourceToBubble,
    unlinkResourceFromBubble,
    renameBubble,
    mergeBubbles,
    splitTaskFromBubble,
    linkEventToBubble,
    unlinkEventFromBubble,
    resourcePreferenceKey,
    resourcePreferenceScore,
    recordResourceInteraction,
    suggestionsHtml,
    acceptSuggestion,
    dismissSuggestion,
    openResource,
    safeUrl
  };
  window.LifeLinkBubbleEngine = api;

  try {
    if (typeof S !== "undefined" && S?.loggedIn) {
      bindState(S);
      const changed = reconcile(S);
      if (changed && typeof save === "function") save();
      if (typeof render === "function") render();
    }
  } catch (error) {
    console.warn("LifeLink Bubble Engine initialisation was skipped; workspace data remains intact.", error);
  }
})();