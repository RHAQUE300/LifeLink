const fs = require("node:fs");
const assert = require("node:assert/strict");

const html = fs.readFileSync("index.html", "utf8");
const worker = fs.readFileSync("cloudflare-worker.js", "utf8");

for (const name of [
  "googleTaskSyncState", "googleTaskLinks", "googleTaskLink", "googleSaveTaskLink",
  "googleTaskListPages", "googleTaskPages", "googleTaskPush", "googleTaskApplyRemote",
  "googleSyncTasks", "googleTaskSyncNow", "googleSyncQueueTask", "googleTaskQueueDelete",
  "pollGoogleDriveActivity"
]) assert.ok(html.includes("function " + name + "("), name + " must exist.");

assert.ok(html.includes("lastSyncedLocalAt") && html.includes("lastSyncedRemoteAt"),
  "Google task links must retain both sides' sync timestamps.");
assert.ok(html.includes("remoteUpdated>Number(link?.lastSyncedRemoteAt||0)&&localUpdated<=Number(link?.lastSyncedLocalAt||0)"),
  "remote changes must win only when the local item has not changed since the last sync.");
assert.ok(html.includes("googleTaskPush(accountId,local,listId)"),
  "local tasks must be pushed to Google when new or changed.");
assert.ok(html.includes("googleTaskQueueDelete(task)"),
  "local task deletion must queue matching Google task deletions.");
assert.ok(html.includes("showDeleted:true") && html.includes("pageToken?{pageToken}:{}"),
  "Google Tasks sync must read deleted items and follow all pages.");
assert.ok(html.includes("googleTaskApplyRemote(local,remote,accountId,remoteListId)"));

const addTaskStart = html.indexOf("function addTask(o){");
const addTaskEnd = html.indexOf("\n\nconst fld=", addTaskStart);
assert.ok(addTaskStart >= 0 && addTaskEnd > addTaskStart);
assert.ok(html.slice(addTaskStart, addTaskEnd).includes("googleSyncQueueTask(t)"),
  "new LifeLink tasks must enter Google sync.");
assert.ok(html.includes("googleSyncQueueTask(task)"),
  "task completion, reopening and edits must queue Google sync.");

const calendarStart = html.indexOf("async function refreshGoogleCalendar(){");
const calendarEnd = html.indexOf("\nasync function pollGoogleMail()", calendarStart);
assert.ok(calendarStart >= 0 && calendarEnd > calendarStart);
const calendar = html.slice(calendarStart, calendarEnd);
assert.ok(calendar.includes("S.events.push(imported)"),
  "Google Calendar events must be imported into LifeLink.");
assert.ok(calendar.includes("webLink:String(remote.htmlLink||'')") &&
  calendar.includes("hangoutLink:String(remote.hangoutLink||'')") &&
  calendar.includes("conferenceData:remote.conferenceData||null"),
  "Google Calendar imports must preserve event and meeting URLs for Task Bubble link grouping.");
assert.ok(calendar.includes("linked.webLink=String(remote.htmlLink||linked.webLink||'')") &&
  calendar.includes("if(remote.conferenceData)linked.conferenceData=remote.conferenceData"),
  "Google Calendar updates must refresh stored meeting link details on existing LifeLink events.");
assert.ok(calendar.includes("if(!remote?.id)continue"),
  "invalid and out-of-window remote rows must be ignored without being treated as deleted local events.");
assert.ok(calendar.includes("remote.status==='cancelled'"),
  "Google Calendar cancellations must be reflected locally.");
assert.ok(calendar.includes("googleSyncedLocalAt"),
  "Calendar sync must track local edits separately from remote timestamps.");
assert.ok(!calendar.includes("S.googleActiveAccountId||accounts[0]?.id"),
  "Legacy Google Calendar events must never be assigned to the currently selected or first account by guesswork.");
assert.ok(calendar.includes("const matches=all.filter(remote=>String(remote.id)===String(local.googleId))") &&
  calendar.includes("googleCalendarSaveItemLink(local,String(matches[0]._lifeLinkGoogleAccountId||'')"),
  "Legacy Calendar event ownership must be resolved only when exactly one connected account returns that event ID.");
assert.ok(calendar.includes("googleCalendarItemLink(local,accountId)") &&
  calendar.includes("const needsPush=!link?.eventId||local.googleSyncError||localUpdated>lastLocal"),
  "each local event must retain a separate Google remote ID and sync watermark for every connected account.");
assert.ok(calendar.includes("calendarExternalUid") && calendar.includes("calendarMergeDuplicateExternalEvents()"),
  "Google and Microsoft event copies must reconcile through external calendar identity before rendering duplicates.");
assert.ok(calendar.includes("googleCalendarSaveItemLink(linked,accountId"),
  "remote updates must update the account-scoped link record instead of overwriting another account's ID.");
const calendarEditStart=html.indexOf("async function editGoogleCalendarEvent(");
const calendarDeleteStart=html.indexOf("async function deleteGoogleCalendarEvent(");
const calendarEditSource=html.slice(calendarEditStart,calendarDeleteStart);
const calendarDeleteSource=html.slice(calendarDeleteStart,html.indexOf("\nfunction googleCalendarEventKey(",calendarDeleteStart));
assert.ok(calendarEditSource.includes("await requestGoogleService('calendar.update',{eventId:event.id,event:payload},accountId)") &&
  calendarDeleteSource.includes("await requestGoogleService('calendar.delete',{eventId:event.id},accountId)"),
  "Calendar edits and deletes must be sent to the event's owning Google account, not whichever account is currently selected.");
assert.ok(html.includes('function googleCalendarEventKey(event)') && html.includes('function googleCalendarFindEvent(key)'),
  "The LifeLink Calendar must distinguish identical remote event IDs from different Google accounts.");
assert.ok(html.includes("String(link.accountId||'')===accountId&&String(link.eventId||'')===String(remote.id)"),
  "Calendar rendering must compare every account-scoped remote ID before showing an extra copy.");
assert.ok(html.includes("function calendarRemoteEventIsRepresented(remote)"),
  "To Do, Calendar and reminders must share the same canonical remote-event visibility check.");
const googleMirrorStart=html.indexOf("async function syncLocalCalendarEventToGoogle(event){");
const googleMirrorEnd=html.indexOf("\nfunction queueGoogleCalendarMirror",googleMirrorStart);
const googleMirror=html.slice(googleMirrorStart,googleMirrorEnd);
assert.ok(googleMirror.includes("for(const account of accounts)") &&
  googleMirror.includes("googleCalendarItemLink(event,accountId)") &&
  googleMirror.includes("requestGoogleService('calendar.update',{eventId:link.eventId,event:payload},accountId)") &&
  googleMirror.includes("requestGoogleService('calendar.create',{localId:String(event.id),event:payload},accountId)"),
  "local event edits must update or create one copy in each connected Google account.");

assert.ok(html.includes("pushLifeLinkNotification({id:uid(),type:'Tasks',text:'New Google task:"),
  "new Google tasks must enter LifeLink notifications.");
assert.ok(html.includes("text:'New Google Calendar event:"),
  "new Google Calendar events must enter LifeLink notifications.");
assert.ok(html.includes("function pollGoogleDriveActivity("));
assert.ok(html.includes("Google Drive: '+String(file.name||'A file')+(previous?' was changed':' was added')"));
assert.ok(html.includes("pollGoogleMail();pollGoogleDriveActivity()"),
  "Gmail and Drive activity must be polled in the background.");

const taskMap = worker.slice(worker.indexOf('if (serviceId === "tasks")'), worker.indexOf('if (serviceId === "contacts")'));
assert.ok(taskMap.includes("showDeleted: query.showDeleted === true"));
assert.ok(taskMap.includes("query.pageToken") && taskMap.includes("id(query.pageToken).slice(0, 2048)"));
assert.ok(taskMap.includes("due: id(data.due)"));
assert.ok(worker.includes("Array.isArray(data.tasks) ? data.tasks : (Array.isArray(data.items)"),
  "Google Tasks list responses must normalize both supported result shapes.");
assert.ok(worker.includes("showDeleted: true"),
  "Google Calendar listing must surface cancellation records.");


assert.ok(html.includes("function pollMicrosoftNotifications("));
assert.ok(html.includes('microsoft:todo:new:'));
assert.ok(html.includes('microsoft:calendar:new:'));
assert.ok(html.includes('microsoft:calendar:updated:'));

for (const tool of [
  "OUTLOOK_LIST_MESSAGES", "ONE_DRIVE_LIST_ACTIVITIES",
  "MICROSOFT_TEAMS_CHATS_GET_ALL_CHATS", "MICROSOFT_TEAMS_LIST_USER_CHAT_MESSAGES",
  "MICROSOFT_TEAMS_LIST_USER_JOINED_TEAMS", "MICROSOFT_TEAMS_TEAMS_LIST_CHANNELS",
  "MICROSOFT_TEAMS_TEAMS_LIST_CHANNEL_MESSAGES"
]) assert.ok(html.includes("'" + tool + "'"), "Missing Microsoft activity adapter: " + tool);
assert.ok(html.includes("text:'Outlook: '"));
assert.ok(html.includes("text:'OneDrive: '"));
assert.ok(html.includes("action:message.channelId?'teams-channel':'teams'"));
assert.ok(html.includes("pollMicrosoftNotifications()},5*60*1000"),
  "Outlook, OneDrive and Teams activity must be polled in the background.");


// Notification learning is explicit only. Dismiss All and individual swipe
// clear notifications without recording feedback or changing future filtering.
const notificationCardStart = html.indexOf("function notificationCard(n){");
const notificationCardEnd = html.indexOf("\nfunction notificationIsSystem", notificationCardStart);
assert.ok(notificationCardStart >= 0 && notificationCardEnd > notificationCardStart);
const notificationCard = html.slice(notificationCardStart, notificationCardEnd);
assert.ok(notificationCard.includes('data-a="notifuseful"'));
assert.ok(notificationCard.includes('data-a="notifnotuseful"'));
assert.ok(notificationCard.includes("Mark as useful"));
assert.ok(notificationCard.includes("Mark as not useful"));
assert.ok(!notificationCard.includes("ll-notif-dismiss"));
assert.ok(notificationCard.includes('data-notif-action="delete"'));
assert.ok(html.includes("function notificationSender(n){"));
assert.ok(html.includes("function notificationEventType(n){"));
assert.ok(html.includes("function notificationRuleKey(n){"));
assert.ok(html.includes("function notificationFamilyRuleKey(n){"), "feedback must learn a stable notification family, not only one exact notification variant.");
assert.ok(html.includes("function notificationFamilyRuleKey(n){") && html.includes("familyRule?.bucket==='other'"), "not-useful feedback must filter matching notification variants.");
assert.ok(html.includes("familyRule?.bucket==='useful'"), "useful feedback must promote matching notification variants.");
assert.ok(html.includes("const rule={bucket:'other'") && html.includes("if(action==='notUseful'||action==='dismiss')"), "not-useful feedback must create a persistent Other preference.");
assert.ok(html.includes("const rule={bucket:'useful'") && html.includes("if(action==='useful')"), "useful feedback must create a persistent Useful preference.");
assert.ok(html.includes("S.aiNotificationPrefs[notificationRuleKey(n)]=rule;S.aiNotificationPrefs[notificationFamilyRuleKey(n)]=rule;"), "feedback must save both exact-variant and notification-family rules.");
assert.ok(html.includes("function markNotificationNotUseful(id){"));
assert.ok(html.includes("notifnotuseful:()=>markNotificationNotUseful(i)"));
const dismissAllStart=html.indexOf("dismissall:()=>{");
const dismissAllEnd=html.indexOf("\n nread:()=>",dismissAllStart);
assert.ok(dismissAllStart>=0&&dismissAllEnd>dismissAllStart);
const dismissAll=html.slice(dismissAllStart,dismissAllEnd);
assert.ok(dismissAll.includes("S.notifs.forEach(n=>{")&&dismissAll.includes("clearResetFlag(n)"), "Dismiss All must clear reset flags while recording durable suppression identities.");
assert.ok(dismissAll.includes("recordNotificationFeedback(n,'dismiss')"),
  "Dismiss All must teach the notification filter when a user clears the entire list.");
assert.ok(dismissAll.includes("notificationTombstones[key]=Date.now()+45*86400000"),
  "Dismiss All must persist tombstones to prevent immediate reappearance.");
const swipeDismissStart=html.indexOf("function dismissNotif(id){");
const swipeDismissEnd=html.indexOf("\nfunction leaveAICfg",swipeDismissStart);
assert.ok(swipeDismissStart>=0&&swipeDismissEnd>swipeDismissStart);
assert.ok(!html.slice(swipeDismissStart,swipeDismissEnd).includes("recordNotificationFeedback"),
  "A single swipe-to-clear must not train the future filter.");
assert.ok(html.includes("async function refreshGoogleCalendar(){"));
const calendarSyncStart=html.indexOf("async function refreshGoogleCalendar(){");
const calendarSyncEnd=html.indexOf("\nasync function pollGoogleMail(){",calendarSyncStart);
const calendarSync=html.slice(calendarSyncStart,calendarSyncEnd);
assert.ok(calendarSync.includes("for(const account of accounts)"),
  "Calendar sync must iterate every connected Google account.");
assert.ok(calendarSync.includes("googleAccountId:accountId"),
  "Imported calendar events must retain their source account.");
assert.ok(calendarSync.includes("requestGoogleService('calendar.list'")&&calendarSync.includes("},accountId)"));
assert.ok(html.includes("sender:String(message?.from||'')"),
  "Gmail notifications must retain sender identity for detailed learning.");
assert.ok(html.includes("accounts.filter(a=>a.provider==='composio'&&a.status==='ACTIVE').sort"),
  "After OAuth, select the newly linked account rather than the first account.");
assert.ok(worker.includes("allow_multiple: true"),
  "Google OAuth must explicitly allow multiple active connections for the same user/auth config.");
assert.match(worker, /alias: "lifelink-google-" \+ accountType \+ "-" \+ crypto\.randomUUID\(\)/,
  "Each personal or Workspace Google connection must receive a unique, account-type-specific Composio alias.");
assert.ok(worker.includes("account.state?.val?.displayName"),
  "Google account labels should use the provider identity when Composio supplies it.");
assert.ok(html.includes("googleconn:()=>startGoogleConnect(true)"),
  "The Google Accounts Add button must force a new OAuth connection instead of reusing the existing account.");
assert.ok(html.includes("googleaccountadd:()=>{closeModal();startGoogleConnect(true)}"),
  "The account switcher's Add another account action must force a new OAuth connection.");
console.log("Google bidirectional task/calendar sync and unified activity notification regression checks passed.");


// The definitive Bubble UI replaces the old task-row list. Permanent deletion
// remains available from the task editor and shared delete handler, not legacy rows.
assert.ok(!html.includes('class="bub-task-row"') && !html.includes('task-bubble-task-row'),
  "Home and expanded Bubble must not restore the superseded task-row renderer");
assert.ok(html.includes('data-a="del"') && html.includes("function removeTask(task,reason='Deleted'){"),
  "Permanent task deletion must remain available through the shared task editor/delete handler");
assert.ok(html.includes("open.slice(0,200)"),
  "AI workspace context must include more than the previous 80-task window");
assert.ok(html.includes("const target=a.n!=null?a.n:(a.match||title)") && html.includes("resolveTask(target,false)"),
  "AI deletion must resolve tasks by number or title and report ambiguous matches");


// Task deletion must commit locally before optional provider sync work can fail.
const removeTaskStart=html.indexOf("function removeTask(task,reason='Deleted'){");
const removeTaskEnd=html.indexOf("\nfunction commitTaskDismissal",removeTaskStart);
assert.ok(removeTaskStart>=0&&removeTaskEnd>removeTaskStart);
const removeTaskSource=html.slice(removeTaskStart,removeTaskEnd);
assert.ok(removeTaskSource.indexOf("S.tasks=S.tasks.filter")<removeTaskSource.indexOf("googleTaskQueueDelete(task)"),
  "local task deletion must happen before Google sync is queued");
assert.ok(removeTaskSource.includes("try{googleTaskQueueDelete(task)}catch(error)"),
  "Google sync errors must not cancel local task deletion");
assert.ok(removeTaskSource.includes("try{")&&removeTaskSource.includes("Microsoft task deletion could not be queued"),
  "Microsoft sync errors must not cancel local task deletion");
assert.ok(html.includes("const taskId=String(i??'')")&&html.includes("const current=S.tasks.find(x=>String(x.id)===taskId)"),
  "the bubble delete confirmation must resolve the current task by stable ID when confirmed");
assert.ok(html.includes("[taskId:${String(t.id)}] #${t.n} ${t.title}"),
  "AI workspace context must expose the stable ID for each task bubble");
assert.ok(html.includes("const direct=a.id!=null?S.tasks.find(task=>String(task.id)===String(a.id)):null"),
  "AI task deletion must resolve the exact stable task ID before falling back to title/number matching");
assert.ok(html.includes("delete_task{id or n or match}"),
  "the AI action contract must teach the model to use stable task IDs");

// Unified notification compilation: source records merge into one canonical
// event, source priority is deterministic, and dismissed events stay suppressed.
assert.ok(html.includes("function calendarNotificationCompilationKey(title,date,time)"));
assert.ok(html.includes("function mergeCompiledNotification(existing,incoming,dedupeKey)"));
assert.ok(html.includes("function notificationSourceRecord(n,dedupeKey)"));
assert.ok(html.includes("notificationSourcePriority(incomingProvider)<notificationSourcePriority(currentProvider)"));
assert.ok(html.includes("sources:[...sources.values()].slice(0,32)"),
  "Merged source provenance must remain bounded.");
assert.ok(html.includes("merged.id=existing.id"));
assert.ok(html.includes("merged.read=existing.read===true"));
assert.ok(html.includes("function notificationTombstoneKey(n)"));
assert.ok(html.includes("S.notificationTombstones[key]=Date.now()+45*86400000"));
assert.ok(html.includes("if(notificationWasDismissed(n))return false"));
assert.ok(html.includes("calendarNotificationCompilationKey(imported.title,imported.date,imported.time)"),
  "Google Calendar event notifications must share a canonical cross-provider event identity.");
assert.ok(html.includes("calendarNotificationCompilationKey(local.title,local.date,local.time)"),
  "Outlook Calendar event notifications must share a canonical cross-provider event identity.");
assert.ok(html.includes("integrity:'partial',coverage:'incomplete'"),
  "Integrity must never claim full verification while connectors only expose bounded polling windows.");
assert.ok(html.includes("sourceRecordCount:sourceRecords") && html.includes("unverifiedAccounts:inaccessible"));
console.log("Unified notification compilation and honest integrity-state regression checks passed.");
