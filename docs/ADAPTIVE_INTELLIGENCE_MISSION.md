# LifeLink Adaptive Intelligence Mission

**Status:** Active long-term development programme  
**Started:** 2 January 2027  
**Repository:** `RHAQUE300/LifeLink`  
**Baseline inspected:** `main` at `f7511f15a64aa5b87f5cf57dc943ab5a7bad2525` (PR #224 merged; current inspected main)  
**Purpose:** Evolve LifeLink into an adaptive digital coordination workspace without weakening user control, privacy, reliability or performance.

## 1. Product mission

LifeLink is an intelligent coordination layer across a person's digital life. It should understand relevant work and context, connect resources, adapt the workspace to individual preferences and reduce repetitive administration.

> **LifeLink shouldn't make people adapt to their software. Their software should adapt to them.**

The development principle is equally important:

> **Don't design around limitations until you've first investigated whether they need to exist.**

LifeLink is not simply a productivity application with a chatbot. It is not intended to replace the applications it connects. External applications remain responsible for their own features, data, authentication and rendering; LifeLink coordinates the environment around them.

The mission applies across the complete product: AI Island and chat, WebView2 and native hosts, Task Bubbles, Vault, resource discovery and retrieval, connected services, notifications, background services, local and hosted AI, settings, data storage, installers and supported platforms.

## 2. Non-negotiable principles

1. **Individual adaptation.** Do not assume every person wants the same workflow, priority system, application arrangement, reminder frequency or level of assistance.
2. **User authority.** Explicit user instructions and edits outrank inferred preferences. Users can inspect, correct, pause and reset adaptive behaviour.
3. **Permission before context.** Data is not available to AI merely because LifeLink can technically read it. Each source must have a clear purpose, permission boundary and off switch.
4. **Approval before consequential action.** Suggestions are not completed actions. Creating or changing responsibilities, changing deadlines, completing work, writing to external services or deleting information must follow an explicit approval or clearly configured automation policy.
5. **Achievements remain the user's.** AI may identify evidence and prepare an action, but it must not silently take ownership of meaningful work or falsely record an achievement.
6. **Explainability and reversibility.** Show what evidence supported an important suggestion, what would change, and how to undo supported changes.
7. **Reduce friction, not agency.** Remove repetitive navigation and administration without removing meaningful decisions or user control.
8. **Local-first and zero-cost by default.** Prefer local processing and existing free infrastructure where practical. Do not add paid APIs, subscriptions, hosting or automation without explicit approval.
9. **Efficient background work.** Avoid needless polling, inference, network traffic, disk scanning, CPU use and battery drain.
10. **Preserve working infrastructure.** Extend existing architecture where it is sound. Do not rebuild working components merely to create a new abstraction.
11. **Evidence over claims.** Separate implemented, partially implemented, proposed and externally unverified functionality.
12. **Cross-platform honesty.** Share contracts and behaviour where practical, while respecting genuine Windows, macOS, browser, WebView2 and provider differences.

## 3. Verified repository baseline

This section records observations from the inspected `main` commit. It is not a claim that every live provider or device path has been physically tested.

### 3.1 Existing foundations worth extending

The current repository already contains:

- `lifelink-page-intelligence.js`: read-only semantic analysis of accessible page content and structured instructions.
- `lifelink-resource-index.js`: stable resource identity, source observations, safe URL handling and non-destructive reconciliation.
- `lifelink-resource-graph.js`: explainable relationships between resources using shared task, event, Bubble and content evidence.
- `lifelink-bubble-engine.js` and `lifelink-bubble-workspace.js`: activity grouping, resource/event links, user overrides and focused workspaces.
- `lifelink-browser-vault.js` and browser companion code: protected browser data flows and supported browser discovery.
- `lifelink-integrations.js`, `lifelink-microsoft-workspace.js` and `cloudflare-worker.js`: connected-service and AI transport foundations.
- Windows WebView2 desktop hosting, a dedicated Windows background agent, a macOS shell, PWA/offline support and architecture-specific build workflows.
- Regression suites for the resource graph/index, Bubble engine/workspace, Page Engine, Vault, Google and Microsoft integrations, notifications, WebView2, offline behaviour and rendering.

The existing Resource Graph uses deterministic evidence and lexical overlap; it is not a semantic vector database. The Bubble engine already records resource interaction preferences (including opened, accepted and dismissed outcomes) and cautiously learns from repeated non-engagement. These are useful foundations, not reasons to assume the adaptive system is complete.

### 3.2 Existing AI Organiser behaviour

The current AI Organiser is more than a prototype. The inspected implementation:

- Collects changed information from supported Google and Microsoft sources, LifeLink calendar events, permitted browser metadata and Page Engine summaries.
- Can include Gmail message content, Google Tasks, calendar data, Microsoft mail, Teams messages, selected Contacts and OneNote context, plus locally stored task context.
- Reads Browser Vault records only while the Vault is unlocked. Its browser collector allowlist is limited to bookmark, history, tab, download and deliberately read page records; it does not add credential, cookie, autofill or payment record kinds to the AI source list.
- Uses source hashes, bounded record counts and text budgets to avoid repeatedly processing unchanged records.
- Learns filtering preferences from explicit task outcomes and carefully qualified passive non-engagement signals.
- Can create AI-managed tasks, update AI-managed task briefs and priorities, add source links, classify optional calendar activities and mark certain submission tasks complete when strict source-evidence checks pass.
- Records source references and AI change-log information on managed tasks.

The current organiser is enabled by default when an account has no explicit disabled value. Its loop polls every 10 seconds, starts an initial pass shortly after activation and requests a deeper scan approximately every five minutes. Account-level connector activation/deactivation and a global organiser on/off setting exist.

The current AI first-use acknowledgement is a single acknowledgement covering the possibility that chat text, selected workspace context, notifications or uploaded-file content may be sent to the selected AI provider. In the inspected settings and collector paths, I found account-level connector controls and this global AI acknowledgement, but did not identify a complete per-source permission matrix for the organiser.

**Mission gap:** periodic background ingestion and automatic task mutation need a stronger, explicit permission and action-governance model before the system is expanded. A task change log is useful, but it is not a substitute for an approval queue.

### 3.3 AI transport and model boundaries

The current `/api/chat` route in `cloudflare-worker.js` enforces the free-only hosted path: Auto/OpenRouter use the OpenRouter free router, paid provider selections are normalised back to Auto, and the route does not silently fall back to a metered provider. Media attachments are rejected in this free-only route. Other provider adapters exist in the Worker source, but their presence does not mean they are available through the current free chat route.

No local inference runtime such as an Ollama or WebGPU model host was identified in this initial repository scan. Local inference is therefore a research and implementation opportunity, not an existing capability to advertise.

### 3.4 Important implementation constraints

- Much of the main application and AI orchestration still lives in the large `index.html` application shell. New work should avoid making this concentration worse; extract cohesive modules when doing so reduces coupling and can be regression-tested.
- The Windows background agent currently watches supported browser-profile and Downloads locations and reconciles on a timer. It is not yet a general cross-platform context-intelligence runtime.
- WebView2 provides an isolated original-site workspace. External website code must not receive LifeLink's privileged task/account bridge.
- Browser Vault protected data, Resource Index metadata and AI context are distinct data domains. They must not be casually merged.
- Provider scopes, CORS, authentication, rate limits, framing policies and real-device behaviour remain genuine constraints. Do not bypass them or promise universal access.
- The existing architecture and implementation-plan documents contain older snapshots. Update them only when a change is actually implemented and verified.

## 4. Priority architectural gaps to investigate

These are investigation targets, not permission to perform a broad rewrite.

### A. Permission and action governance

Define source-level permissions separately from account connection status and general AI acknowledgement. Users should be able to decide which categories of information may be used for which purposes, see when information will leave the device, exclude a source, pause processing and revoke permission.

Separate actions into risk classes. Reading permitted context, proposing a Bubble arrangement, creating a task, changing a deadline, completing a task, writing to an external service and deleting data are not equivalent actions.

The default policy for new adaptive actions should be review-first. Automatic execution should be an explicit, granular user choice with clear scope and a way to revoke it. Completion of meaningful work should require explicit user confirmation rather than an inference-only model decision.

### B. Context acquisition and efficiency

Replace unnecessary fixed polling with an efficient schedule driven by supported change signals, incremental sync, visibility/idle state, network availability and user-configured refresh preferences. Where a provider offers change notifications or delta tokens, investigate them before adding another polling loop.

Keep the existing safe bounds, deduplication and stale-source handling. A failed or disconnected source must never be interpreted as an empty source or permission to delete user-owned information.

### C. A unified context contract

Introduce a typed context representation that can be shared by AI Island, Bubbles, WebView2, Vault retrieval, notifications and integrations. At minimum, each context item should carry:

- Stable identity and resource type.
- Source/provider and account identity (without exposing secrets).
- Acquisition method and permission grant.
- Sensitivity classification and permitted uses.
- Timestamp, freshness and sync status.
- User-authored versus inferred provenance.
- Evidence references and confidence where applicable.
- Relationships to tasks, events, Bubbles and other resources.
- A bounded, sanitised summary rather than an uncontrolled raw dump.

Context selection should be relevant to the current task, not a wholesale export of the user's workspace. The user should be able to inspect the context package before a new source category is used by a hosted model.

### D. Preference learning

Build on existing explicit memories, feedback, task outcomes and resource interaction scores. Give explicit user corrections the highest weight. Treat passive behaviour as weak evidence; never infer sensitive personal attributes or suppress important deadlines and fixed commitments from weak signals.

Preferences should be inspectable, editable, scoped and resettable. Separate stable preferences from temporary circumstances and avoid turning one-off behaviour into a permanent rule.

### E. Coordinated workspace orchestration

AI should be able to reason over permitted tasks, Bubbles, resources, calendar items and open workspace surfaces. It should recommend task-specific arrangements, relevant resources and next actions without taking control away from the user.

WebView2 should remain an original-application runtime, not a target for arbitrary UI injection. Task Bubbles should remain user-manageable activity environments. Vault retrieval should return only resources permitted for the current purpose. Integrations should reuse existing provider contracts and avoid duplicate writes.

### F. Local and hosted model routing

Create a capability-aware model registry rather than assuming every model supports the same input types, context length, tools or privacy properties. Evaluate local inference for supported desktop hardware and model sizes. Keep hosted free routing explicit and never silently select a paid route. Show the user when a request cannot be completed locally or within the zero-cost configuration.

### G. Cross-platform background intelligence

Define a shared, narrow context/change-event contract, then implement platform adapters. Windows file watchers, WebView2 events, browser extensions and macOS facilities have different capabilities. Do not pretend a Windows-only background process is cross-platform.

## 5. Delivery programme

Deliver this as a sequence of complete, reviewable pull requests. Each stage must preserve earlier behaviour unless a deliberate, documented migration is approved.

### Stage 0 — Baseline and architecture record

- Record the actual mainline commit, current open PRs, CI state and relevant modules before every implementation.
- Map the data flow from each source to local storage, context assembly, model transport, action validation and persistence.
- Add missing tests around permission boundaries and automatic actions before changing them.
- Record external validation still required.

**Exit:** every important data and action path has an identified owner, source, permission boundary and test strategy.

### Stage 1 — Permission and action safety foundation

- Define source-level consent and permitted-purpose contracts.
- Add review-first action policy for new AI-generated task/resource/calendar changes.
- Require explicit user confirmation for meaningful task completion and destructive or external writes.
- Provide evidence, preview, change history and undo where supported.
- Preserve existing user data and avoid silently changing established settings during migration.

**Exit:** no newly introduced AI path can access an unapproved source or silently execute a consequential action.

### Stage 2 — Efficient context acquisition

- Replace wasteful polling with bounded, event-driven or adaptive refresh where supported.
- Add backoff, cancellation, visibility/idle handling and one-cycle-at-a-time guarantees.
- Respect Vault lock state, connector state and user pause controls.
- Measure requests, processing time and resource use.

**Exit:** context refresh is predictable, efficient, cancellable and demonstrably non-destructive.

### Stage 3 — Shared context and retrieval

- Define the shared context schema and provenance model.
- Connect Resource Index, Resource Graph, Vault, Bubbles, calendar and supported integrations through permission-aware retrieval.
- Retrieve only relevant, fresh records for the active task or request.
- Bound context size and retain source references.

**Exit:** a user can ask about a responsibility and receive relevant connected context without dumping unrelated personal data into the model.

### Stage 4 — Adaptive preferences

- Consolidate preference signals and feedback with explicit-user precedence.
- Explain why a suggestion or arrangement is being prioritised.
- Provide controls to inspect, edit, pause and reset learned preferences.
- Test noisy, contradictory and temporary behaviour.

**Exit:** the workspace adapts predictably and the user can understand and correct its behaviour.

### Stage 5 — Workspace coordination and action planning

- Coordinate AI Island, Task Bubbles, WebView2, Vault, notifications and integrations through shared contracts.
- Produce task-specific workspace suggestions and multi-step plans.
- Validate operations deterministically before approval and execution.
- Preserve user-owned application state, source links and manual overrides.

**Exit:** a complete responsibility can be assembled and progressed with fewer manual transfers while the user remains in control.

### Stage 6 — Local intelligence and model routing

- Benchmark local inference on supported hardware and realistic workloads.
- Route by capability, privacy preference, performance and cost.
- Keep local-only requests local.
- Maintain a strict zero-cost hosted configuration unless the user explicitly authorises otherwise.

**Exit:** model selection is transparent, capability-aware and does not create surprise costs.

### Stage 7 — Background and cross-platform adaptation

- Extend background context signals only where platform APIs support them.
- Add explicit battery/performance controls and pause states.
- Share data contracts across Windows, macOS and PWA while preserving platform-specific boundaries.

**Exit:** background intelligence is useful, low-impact and honest about platform support.

## 6. Engineering and verification contract

For every implementation:

1. Inspect current `main`, relevant files, tests, branches, open PRs and workflows.
2. Trace the actual data flow and reproduce the underlying problem.
3. Identify privacy, permission, migration, performance and platform implications.
4. Design the smallest complete change that advances the mission.
5. Add deterministic tests for policy and behaviour, including negative cases.
6. Run relevant local checks where available.
7. Inspect every job and step in the applicable GitHub Actions runs.
8. Investigate failures, cancellations, skipped steps and missing workflows; do not treat skipped work as passing.
9. Verify the final diff and intended behaviour.
10. Create a complete PR with implementation details, tests, limitations and manual acceptance requirements.
11. Do not merge on the repository owner's behalf.
12. After the owner merges, inspect the resulting `main` commit and its workflows before calling the work complete.

Automated tests do not replace visual, accessibility, real-account, provider and physical-device checks. Mark those checks explicitly as outstanding until performed.

## 7. Success measures

Measure the mission by real user benefit:

- Fewer manual steps to reach relevant resources.
- Less application switching and repeated data entry.
- Faster discovery of responsibilities and supporting context.
- Fewer duplicate or irrelevant reminders.
- Better alignment with individual preferences.
- Fewer unintended actions and clearer user approval.
- Lower background CPU, memory, network and battery use.
- Reliable operation with disconnected providers and locked Vaults.
- No unapproved data sharing or surprise paid usage.
- User edits and achievements remain authoritative.

A feature is not successful merely because it uses a model, creates a new panel or looks intelligent. It must make the user's day easier while preserving agency.

## 8. Initial implementation priority

The first code implementation should address the **permission and action safety foundation**, not add another AI surface.

The current automatic organiser already has useful source collection, evidence checks, deduplication and task audit information. The next step is to make its source permissions and action execution policy explicit, review-first and testable. Only after that foundation is in place should the system gain broader context, more frequent background intelligence or additional automation.

This programme extends the existing web-first LifeLink architecture. It does not authorise a wholesale rewrite, a paid service, a VPN feature, a credential-collection path or a weakening of existing browser/provider security boundaries.
