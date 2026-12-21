const fs = require("node:fs");
const assert = require("node:assert/strict");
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
assert.match(html, /state\.pendingDeletes\.push/);
assert.match(html, /microsoft365PendingPush=true/);
assert.match(html, /microsoft365RemoteDeleted=true/);
assert.match(html, /microsoft365TaskId=taskId/);
assert.match(html, /microsoftSyncTimer=setInterval\(\(\)=>microsoftSyncNow\(\{silent:true\}\),5\*60\*1000\)/);
assert.match(html, /data-msync="tasksEnabled"/);
assert.match(html, /data-a="microsoftsyncnow"/);
assert.match(html, /data-a="microsoftsyncall"/);
assert.match(html, /microsoftSyncQueueTask\(task\);return true/);
assert.match(html, /microsoftSyncQueueTask\(t\);save\(\);render\(\)/);
assert.match(html, /microsoftSyncQueueTask\(t\);save\(\)\}/);
assert.match(html, /microsoftSyncNow\(\{silent:true\}\)/);

for (const slug of [
  "MICROSOFT_365_GET_CALENDAR_VIEW",
  "MICROSOFT_365_CALENDAR_CREATE_EVENT",
  "MICROSOFT_365_UPDATE_CALENDAR_EVENT",
  "MICROSOFT_365_DELETE_CALENDAR_EVENT"
]) assert.ok(html.includes(slug), "Missing Outlook Calendar action: " + slug);
assert.match(html, /calendarEnabled:true/);
assert.match(html, /data-msync="calendarEnabled"/);
assert.match(html, /microsoft365EventId=eventId/);
assert.match(html, /remoteChanged=remoteUpdated>lastRemote/);
assert.match(html, /localChanged=localUpdated>lastLocal/);
assert.match(html, /Promise\.allSettled\(\[microsoftSyncTasks\(account\),microsoftSyncCalendar\(account\)\]\)/);\nassert.match(html,/microsoft365TaskLinks/);\nassert.match(html,/microsoft365EventLinks/);\nassert.match(html,/microsoftSyncSaveItemLink/);\nassert.match(html,/for\(const account of accounts\)/);\nassert.match(html,/microsoft365PendingAccountIds/);\nassert.match(html,/microsoftSyncItemLink\(task,account,"task"\)/);\nassert.match(html,/microsoftSyncItemLink\(event,account,"event"\)/);\nassert.doesNotMatch(html,/const accountResults=await Promise\.allSettled\(accounts\.map/);
assert.match(html, /data-a="microsoftsyncevents"/);
assert.match(html, /if\(local\.googleId&&!local\.microsoft365Imported\)/);
assert.match(html, /if\(local\.microsoft365EventId\)microsoftSyncQueueEvent\(local\)/);
assert.doesNotMatch(html.slice(html.indexOf("function microsoftSyncApplyRemoteEvent"), html.indexOf("async function microsoftSyncPushEvent")), /microsoft365Imported=true/);
assert.match(html, /microsoft365DurationMinutes/);
assert.match(html, /microsoftSyncQueueEvent\(e\)/);
assert.match(html, /microsoftSyncExecute\(account,"MICROSOFT_365_DELETE_CALENDAR_EVENT"/);
assert.match(html, /if\(!e\.microsoft365Imported\)/);
assert.match(html, /state\.lastWarning=skippedRemoteTasks/);
assert.match(html, /o\.done!==true&&S\.tasks\.filter\(t=>!t\.done\)\.length>=25/);
assert.match(html, /done&&!local\.historyLogged/);
assert.match(html, /state\.dismissedTaskIds\.includes\(key\)/);
assert.match(html, /state\.dismissedTaskIds\.push\(key\)/);
assert.match(html, /microsoft365AccountId=String\(accountId\|\|""\)/);
assert.match(html,/task\.microsoft365TaskLinks/);
assert.match(html,/event\.microsoft365EventLinks/);
assert.match(html, /pending\.accountId&&pending\.accountId!==account\.id/);
assert.match(html, /Reconnect the Microsoft account that owns this Outlook event/);
const calendarSync = html.slice(html.indexOf("async function microsoftSyncCalendar"), html.indexOf("function microsoftSyncQueueExistingEvents"));
assert.ok(calendarSync.indexOf("if(!seen.has(String(local.microsoft365EventId)))") < calendarSync.indexOf("filter(item=>item.microsoft365PendingPush)"), "Reconcile remote deletions before pushing pending events");

console.log("Microsoft To Do and Outlook Calendar bidirectional sync regression tests passed.");
