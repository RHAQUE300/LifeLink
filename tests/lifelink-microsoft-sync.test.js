const fs = require("node:fs");
const assert = require("node:assert/strict");
const vm = require("node:vm");
const html = fs.readFileSync("index.html", "utf8");

for (const name of [
  "microsoftSyncTasks",
  "microsoftSyncPushTask",
  "microsoftSyncApplyRemoteTask",
  "microsoftSyncQueueTask",
  "microsoftSyncNow",
  "microsoftSyncQueueExistingTasks",
  "microsoftSyncCalendar",
  "microsoftSyncPushEvent",
  "microsoftSyncApplyRemoteEvent",
  "microsoftSyncQueueEvent",
  "microsoftSyncQueueExistingEvents"
]) assert.match(html, new RegExp("function " + name + "\\("), name + " must exist");

for (const slug of [
  "MICROSOFT_365_LIST_TASK_LISTS",
  "MICROSOFT_365_LIST_TASKS",
  "MICROSOFT_365_MICROSOFT_TODO_CREATE_TASK",
  "MICROSOFT_365_UPDATE_TODO_TASK",
  "MICROSOFT_365_DELETE_TODO_TASK"
]) assert.ok(html.includes(slug), "Missing Microsoft To Do action: " + slug);

assert.match(html, /next_page_token.*nextPageToken.*next_cursor.*nextCursor/s);
assert.match(html, /remoteChanged=remoteUpdated>lastRemote/);
assert.match(html, /localChanged=localUpdated>lastLocal/);
assert.match(html, /remoteUpdated>=localUpdated/);

assert.match(html, /microsoftSyncRepairImportedTaskDue\(local,remote,link,localUpdated,lastLocal\)/);
const dueStart = html.indexOf("function microsoftSyncSourceTimeZone(value){");
const dueEnd = html.indexOf("function microsoftSyncTaskStatus(task)", dueStart);
assert.ok(dueStart >= 0 && dueEnd > dueStart, "the timezone-aware Microsoft due-date helpers must exist");
const dueContext = vm.createContext({ Date, Intl, String, Number, Object, RegExp });
vm.runInContext(html.slice(dueStart, dueEnd) + "\nthis.readDue=microsoftSyncTaskDue;this.repairDue=microsoftSyncRepairImportedTaskDue;", dueContext);
assert.equal(dueContext.readDue({dueDateTime:{dateTime:"2026-12-30T17:30:00Z",timeZone:"UTC"}},"Australia/Sydney"),"2026-12-31",
  "UTC timestamps must convert to the device's local calendar date");
assert.equal(dueContext.readDue({dueDateTime:{dateTime:"2026-12-30T17:30:00",timeZone:"UTC"}},"Australia/Sydney"),"2026-12-31",
  "offsetless UTC dateTimeTimeZone values must be interpreted in their declared source zone");
assert.equal(dueContext.readDue({dueDateTime:{dateTime:"2026-12-30T17:30:00",timeZone:"Pacific Standard Time"}},"Australia/Sydney"),"2026-12-31",
  "Microsoft Windows Pacific Standard Time must resolve to an IANA zone and apply its DST offset");
assert.equal(dueContext.readDue({dueDateTime:{dateTime:"2026-12-30T17:30:00",timeZone:"AUS Eastern Standard Time"}},"UTC"),"2026-12-30",
  "Microsoft Windows Australian Eastern time must resolve to Australia/Sydney");
assert.equal(dueContext.readDue({dueDateTime:{dateTime:"2026-12-30T23:30:00",timeZone:"Custom Microsoft Zone"}},"Australia/Sydney"),"2026-12-30",
  "an unsupported custom source zone must preserve its calendar date instead of silently using the device zone");
assert.equal(dueContext.readDue({dueDateTime:{dateTime:"2026-12-30T23:30:00"}},"Australia/Sydney"),"2026-12-30",
  "an offsetless timestamp with no declared source zone must not be assumed to be UTC");
assert.equal(dueContext.readDue({dueDateTime:{dateTime:"2026-12-30T18:00:00+00:00",timeZone:"UTC"}},"Australia/Sydney"),"2026-12-31",
  "timestamps with an explicit +00:00 offset must remain parseable and convert locally");
assert.equal(dueContext.readDue({dueDateTime:{dateTime:"2026-12-30T18:00:00Z",timeZone:"UTC"}},"Australia/Sydney"),"2026-12-31",
  "timestamps ending in Z must convert using the local calendar date");
assert.equal(dueContext.readDue({dueDateTime:{dateTime:"2026-12-30T00:00:00",timeZone:"UTC"}},"America/Los_Angeles"),"2026-12-30",
  "an exact UTC-midnight all-day due date must not shift to the prior local day");
assert.equal(dueContext.readDue({dueDateTime:{dateTime:"2026-12-30",timeZone:"UTC"}},"America/Los_Angeles"),"2026-12-30",
  "date-only due values must retain their stored calendar date");
assert.equal(dueContext.readDue({due_date_time:"2026-12-30T00:00:00Z"},"Australia/Sydney"),"2026-12-30",
  "snake-case provider timestamps must remain supported");
const repairLocal={due:"2026-12-30",due_at:"2026-12-30"};
assert.equal(dueContext.repairDue(repairLocal,{dueDateTime:{dateTime:"2026-12-30T17:30:00Z",timeZone:"UTC"}},{imported:true},100,100),true,
  "a previously imported due date must be repaired when it still exactly matches the old naive date");
assert.equal(repairLocal.due,"2026-12-31");
const editedLocal={due:"2026-12-28",due_at:"2026-12-28"};
assert.equal(dueContext.repairDue(editedLocal,{dueDateTime:{dateTime:"2026-12-30T17:30:00Z",timeZone:"UTC"}},{imported:true},200,100),false,
  "a user-edited due date must not be overwritten by timezone repair");
assert.equal(editedLocal.due,"2026-12-28");
const clearedLocal={due:"",due_at:""};
assert.equal(dueContext.repairDue(clearedLocal,{dueDateTime:{dateTime:"2026-12-30T17:30:00Z",timeZone:"UTC"}},{imported:true},100,100),false,
  "a deliberately cleared due date must not be restored by timezone repair");
const newerLocal={due:"2026-12-30",due_at:"2026-12-30"};
assert.equal(dueContext.repairDue(newerLocal,{dueDateTime:{dateTime:"2026-12-30T17:30:00Z",timeZone:"UTC"}},{imported:true},101,100),false,
  "a local edit newer than the last sync must never be changed by repair");
assert.match(html,/completedAt:Date\.parse\(remote\.completedDateTime/);

assert.match(html, /state\.pendingDeletes\.push/);
assert.match(html, /microsoft365PendingPush=true/);
assert.match(html, /remoteDeleted:true/);
assert.match(html, /item\.microsoft365TaskId=String\(primary\.taskId\|\|""\)/);
assert.match(html, /microsoftSyncTimer=setInterval\(\(\)=>\{microsoftSyncNow\(\{silent:true\}\);pollMicrosoftNotifications\(\)\},5\*60\*1000\)/);
assert.match(html, /data-msync="tasksEnabled"/);
assert.match(html, /data-a="microsoftsyncnow"/);
assert.match(html, /data-a="microsoftsyncall"/);
assert.match(html, /microsoftSyncQueueTask\(task\);googleSyncQueueTask\(task\);return true/);
assert.match(html, /microsoftSyncQueueTask\(t\);googleSyncQueueTask\(t\);save\(\);render\(\)/);
assert.match(html, /microsoftSyncQueueTask\(t\);googleSyncQueueTask\(t\);save\(\)\}/);
assert.match(html, /microsoftSyncNow\(\{silent:true\}\)/);

for (const slug of [
  "MICROSOFT_365_GET_CALENDAR_VIEW",
  "MICROSOFT_365_CALENDAR_CREATE_EVENT",
  "MICROSOFT_365_UPDATE_CALENDAR_EVENT",
  "MICROSOFT_365_DELETE_CALENDAR_EVENT"
]) assert.ok(html.includes(slug), "Missing Outlook Calendar action: " + slug);
assert.match(html, /calendarEnabled:true/);
assert.match(html, /data-msync="calendarEnabled"/);
assert.match(html, /item\.microsoft365EventId=String\(primary\.eventId\|\|""\)/);
assert.ok(html.includes('"isOnlineMeeting","onlineMeeting","onlineMeetingProvider"') &&
  html.includes('local.onlineMeetingUrl=String(remote.onlineMeeting?.joinUrl') &&
  html.includes('if(Array.isArray(remote.attachments)&&remote.attachments.length)local.attachments=remote.attachments'),
  "Outlook Calendar sync must preserve web and online-meeting URLs, plus attachment URLs when the provider response includes them");
assert.match(html, /remoteChanged=remoteUpdated>lastRemote/);
assert.match(html, /localChanged=localUpdated>lastLocal/);
assert.match(html, /Promise\.allSettled\(\[microsoftSyncTasks\(account\),microsoftSyncCalendar\(account\)\]\)/);
assert.match(html,/microsoft365TaskLinks/);
assert.match(html,/microsoft365EventLinks/);
assert.match(html,/microsoftSyncSaveItemLink/);
assert.match(html,/for\(const account of accounts\)/);
assert.match(html,/microsoft365PendingAccountIds/);
assert.match(html,/microsoftSyncItemLink\(task,account,"task"\)/);
assert.match(html,/microsoftSyncItemLink\(event,account,"event"\)/);
assert.doesNotMatch(html,/const accountResults=await Promise\.allSettled\(accounts\.map/);
assert.match(html, /data-a="microsoftsyncevents"/);
assert.ok(html.includes("Automatic two-way sync currently covers LifeLink tasks") &&
  html.includes("not yet continuously mirrored both ways"),
  "the Microsoft sync UI must clearly distinguish active task/calendar sync from connector-only services");
assert.ok(html.includes("No active Microsoft 365 connection is available"),
  "a missing unified Microsoft 365 account must be surfaced as an actionable sync error");
assert.ok(html.includes("queueGoogleCalendarMirror(local)"),
  'Outlook changes must mirror into every linked Google account, even for Outlook-originated events.');
assert.match(html, /if\(e\.microsoft365PendingPush\)microsoftSyncQueueEvent\(e\)/);
assert.doesNotMatch(html.slice(html.indexOf("function microsoftSyncApplyRemoteEvent"), html.indexOf("async function microsoftSyncPushEvent")), /microsoft365Imported=true/);
assert.match(html, /microsoft365DurationMinutes/);
assert.match(html, /microsoftSyncQueueEvent\(e\)/);
assert.match(html, /microsoftSyncExecute\(account,"MICROSOFT_365_DELETE_CALENDAR_EVENT"/);
assert.ok(html.includes("local.calendarExternalUid=String(remote.iCalUId||local.calendarExternalUid||'')"),
  'Outlook iCalUId must be preserved for cross-connector event identity.');
assert.ok(html.includes("calendarFindExternalEvent(String(remote.iCalUId)"),
  'Outlook pulls must reuse the matching Google/LifeLink event instead of importing a duplicate.');
assert.ok(html.includes("calendarMergeDuplicateExternalEvents()"),
  'all synced connector copies must be merged before the UI refreshes.');
const saveEventStart=html.indexOf("function saveEv(e,o){");
const saveEventEnd=html.indexOf("\nfunction tick()",saveEventStart);
const saveEventSource=html.slice(saveEventStart,saveEventEnd);
assert.ok(saveEventSource.includes("queueGoogleCalendarMirror(e);"),
  'every LifeLink calendar event edit must check the shared Google sync queue regardless of which connector originally imported it.');
assert.match(html, /state\.lastWarning=skippedRemoteTasks/);
assert.match(html, /o\.done!==true&&S\.tasks\.filter\(t=>!t\.done\)\.length>=25/);
assert.match(html, /done&&!local\.historyLogged/);
assert.match(html, /state\.dismissedTaskIds\.includes\(key\)/);
assert.match(html, /state\.dismissedTaskIds\.push\(key\)/);
const dismissalStart=html.indexOf("function commitTaskDismissal(task,reason=''){");
const dismissalEnd=html.indexOf("\nfunction dismissTask(task,reason){",dismissalStart);
const dismissalSource=html.slice(dismissalStart,dismissalEnd);
assert.ok(dismissalSource.includes('state.pendingDeletes.push({taskId:String(link.taskId),listId:String(link.listId),accountId:String(link.accountId||"")})'),
  "dismissing a linked LifeLink task must queue its Microsoft To Do copy for deletion");
assert.ok(dismissalSource.includes("microsoftSyncNow({silent:true})"),
  "dismissal must trigger automatic Microsoft deletion reconciliation");
assert.match(html, /item\.microsoft365AccountId=String\(primary\.accountId\|\|""\)/);
assert.match(html,/"microsoft365TaskLinks"/);
assert.match(html,/"microsoft365EventLinks"/);
assert.match(html, /pending\.accountId&&pending\.accountId!==accountId/);
assert.match(html, /Reconnect the Microsoft account that owns this Outlook event/);
const calendarSync = html.slice(html.indexOf("async function microsoftSyncCalendar"), html.indexOf("function microsoftSyncQueueExistingEvents"));
assert.ok(calendarSync.indexOf("if(!seen.has(String(link.eventId)))") < calendarSync.indexOf("event.microsoft365PendingAccountIds.map(String).includes(accountId)"), "Reconcile remote deletions before pushing pending events");


const microsoftLinkHelpersStart=html.indexOf("function microsoftSyncItemLinks(");
const microsoftLinkHelpersEnd=html.indexOf("async function microsoftSyncExecute(",microsoftLinkHelpersStart);
assert.ok(microsoftLinkHelpersStart>=0&&microsoftLinkHelpersEnd>microsoftLinkHelpersStart,"Account-scoped Microsoft link helpers must be defined");
const linkContext=require("node:vm").createContext({String,Array,Number,microsoftConnectionStatus:null});
require("node:vm").runInContext(html.slice(microsoftLinkHelpersStart,microsoftLinkHelpersEnd)+
  "\nthis.syncItemLink=microsoftSyncItemLink;this.saveItemLink=microsoftSyncSaveItemLink;",linkContext);
const accountA={id:"ms-account-a"},accountB={id:"ms-account-b"};
const localTask={id:"task-local",microsoft365TaskLinks:[]};
linkContext.saveItemLink(localTask,accountA,"task",{taskId:"todo-a",listId:"list-a"});
linkContext.saveItemLink(localTask,accountB,"task",{taskId:"todo-b",listId:"list-b"});
assert.equal(linkContext.syncItemLink(localTask,accountA,"task").taskId,"todo-a","the first Microsoft account must retain its own To Do ID");
assert.equal(linkContext.syncItemLink(localTask,accountB,"task").taskId,"todo-b","the second Microsoft account must retain its own To Do ID");
assert.equal(localTask.microsoft365TaskLinks.length,2,"one local task must be able to retain both account links");
const localEvent={id:"event-local",microsoft365EventLinks:[]};
linkContext.saveItemLink(localEvent,accountA,"event",{eventId:"event-a"});
linkContext.saveItemLink(localEvent,accountB,"event",{eventId:"event-b"});
assert.equal(linkContext.syncItemLink(localEvent,accountA,"event").eventId,"event-a","the first Microsoft account must retain its own Outlook event ID");
assert.equal(linkContext.syncItemLink(localEvent,accountB,"event").eventId,"event-b","the second Microsoft account must retain its own Outlook event ID");
assert.equal(localEvent.microsoft365EventLinks.length,2,"one local event must be able to retain both account links");


const queueContext=require("node:vm").createContext({String,Array,Number,microsoftConnectionStatus:null});
require("node:vm").runInContext(html.slice(microsoftLinkHelpersStart,microsoftLinkHelpersEnd)+
  "\nthis.queueAccountIds=microsoftSyncQueueAccountIds;this.completeAccountPush=microsoftSyncCompleteAccountPush;",queueContext);
const queuedTask={microsoft365PendingPush:true};
queueContext.queueAccountIds(queuedTask,"task",["ms-account-a","ms-account-b"]);
queueContext.completeAccountPush(queuedTask,accountA);
assert.deepEqual(Array.from(queuedTask.microsoft365PendingAccountIds),["ms-account-b"],"a successful account push must leave other accounts queued");
assert.equal(queuedTask.microsoft365PendingPush,true,"the local item must remain queued until every target account is updated");
queueContext.completeAccountPush(queuedTask,accountB);
assert.deepEqual(Array.from(queuedTask.microsoft365PendingAccountIds),[],"all account pushes must clear the per-item queue");
assert.equal(queuedTask.microsoft365PendingPush,false,"the pending flag must clear only after all accounts succeed");
const legacyTask={microsoft365TaskId:"legacy-a",microsoft365TaskListId:"legacy-list",microsoft365AccountId:"ms-account-a"};
assert.equal(linkContext.syncItemLink(legacyTask,accountA,"task").taskId,"legacy-a","legacy single-account records must migrate to their owning account");
assert.equal(linkContext.syncItemLink(legacyTask,accountB,"task"),null,"a legacy remote ID must never be reused for a different Microsoft account");

console.log("Microsoft To Do and Outlook Calendar multi-account bidirectional sync regression tests passed.");


// Behavioural checks: run the real To Do sync code against UTC responses.
(async () => {
  const vm = require("node:vm");
  const source = html.slice(html.indexOf("function microsoftSyncState("), html.indexOf("function microsoftSyncQueueEvent("));
  const originalZone = process.env.TZ;
  const due = dateTime => ({ dueDateTime: { dateTime, timeZone: "UTC" } });
  const account = { id: "acc" };
  let remote = [];
  const context = {
    S: { tasks: [] }, console, Intl, Date,
    microsoftSyncApplyingRemote: false,
    microsoftConnectionStatus: { accounts: [{ id: "acc", toolkit: "microsoft_365", status: "ACTIVE" }] },
    connectorAccountIsEnabled: () => true,
    aiOrganiserMicrosoftPages: async (_, slug) => ({ items: slug === "MICROSOFT_365_LIST_TASK_LISTS" ? [{ id: "list" }] : remote }),
    archiveTaskOutcome() {}, pushLifeLinkNotification() {}, uid: () => "n",
    addTask: input => { const task = { id: "local" + context.S.tasks.length, createdAt: 1, ...input }; context.S.tasks.push(task); return task; }
  };
  vm.runInNewContext(source, context);
  try {
    process.env.TZ = "Australia/Sydney";
    assert.equal(context.microsoftSyncTaskDue(due("2026-12-30T13:00:00.0000000")), "2026-12-31");
    assert.equal(context.microsoftSyncTaskDue(due("2026-12-31T00:00:00.0000000")), "2026-12-31");
    process.env.TZ = "Pacific/Auckland";
    assert.equal(context.microsoftSyncTaskDue(due("2026-12-30T11:00:00")), "2026-12-31");
    process.env.TZ = "America/New_York";
    assert.equal(context.microsoftSyncTaskDue(due("2026-12-31T05:00:00")), "2026-12-31");
    assert.equal(context.microsoftSyncTaskDue(due("2026-12-31T00:00:00")), "2026-12-31");

    process.env.TZ = "Australia/Sydney";
    assert.equal(context.microsoftSyncTaskDue({ dueDateTime: { dateTime: "2026-12-30T13:00:00+00:00" } }), "2026-12-31",
      "an explicit UTC offset must be parsed instead of appending a second Z");
    assert.equal(context.microsoftSyncTaskDue({ dueDateTime: { dateTime: "2026-12-30T13:00:00Z" } }), "2026-12-31",
      "an explicit Zulu timestamp must be converted to the user's local date");
    assert.equal(context.microsoftSyncTaskDue({ dueDateTime: { dateTime: "2026-12-31T00:00:00.0000000+00:00" } }), "2026-12-31",
      "an explicit UTC-midnight date-only value must keep its written calendar date");
    assert.equal(
      context.microsoftSyncTaskCompletedAt({ completedDateTime: { dateTime: "2026-12-30T00:00:00.0000000", timeZone: "UTC" } }),
      Date.parse("2026-12-30T00:00:00Z"),
      "a UTC-midnight completion is an instant, not a date-only due value"
    );

    process.env.TZ = "Australia/Sydney";
    remote = [{ id: "r1", title: "Pay rent", lastModifiedDateTime: "2026-12-01T00:00:00Z", ...due("2026-12-30T13:00:00") }];
    await context.microsoftSyncTasks(account);
    const [task] = context.S.tasks;
    assert.equal(task.due, "2026-12-31", "an imported task keeps its calendar date");
    task.due = task.due_at = "2026-12-30";
    const stamp = task.updatedAt;
    await context.microsoftSyncTasks(account);
    assert.equal(task.due, "2026-12-31", "a wrongly imported date is repaired");
    assert.equal(task.updatedAt, stamp, "the repair is not a local edit");
    task.due = task.due_at = "";
    await context.microsoftSyncTasks(account);
    assert.equal(task.due, "", "a date the user cleared stays cleared");

    const sent = [];
    context.microsoftApi = async (_, method, body) => {
      sent.push(body);
      return { result: { data: { id: "r1", lastModifiedDateTime: "2026-12-02T00:00:00Z" } } };
    };
    remote = [{ id: "r1", title: "Pay rent", status: "inProgress", lastModifiedDateTime: "2026-12-01T12:00:00Z" }];
    await context.microsoftSyncTasks(account);
    task.title = "Pay the rent";
    await new Promise(resolve => setTimeout(resolve, 5));
    task.updatedAt = Date.now();
    await new Promise(resolve => setTimeout(resolve, 5));
    await context.microsoftSyncTasks(account);
    assert.equal(sent.at(-1).arguments.status, "inProgress", "a local edit keeps the remote progress status");
    remote = [{ id: "r1", title: "Pay rent today", status: "inProgress", lastModifiedDateTime: "2026-12-03T00:00:00Z" }];
    await context.microsoftSyncTasks(account);
    assert.equal(task.title, "Pay rent today", "an edit made after the push is received");
  } finally {
    if (originalZone === undefined) delete process.env.TZ; else process.env.TZ = originalZone;
  }
  console.log("Microsoft To Do time zone regressions passed.");
})().catch(error => { console.error(error); process.exitCode = 1; });
