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
assert.ok(calendar.includes("if(!remote)continue"),
  "events outside the bounded sync window must not be mistaken for remote deletions.");
assert.ok(calendar.includes("remote.status==='cancelled'"),
  "Google Calendar cancellations must be reflected locally.");
assert.ok(calendar.includes("googleSyncedLocalAt"),
  "Calendar sync must track local edits separately from remote timestamps.");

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


// Notification usefulness feedback replaces the old per-card dismiss cross.
// Dismissal remains available through the existing swipe-to-delete action.
const notificationCardStart = html.indexOf("function notificationCard(n){");
const notificationCardEnd = html.indexOf("\nfunction notificationIsSystem", notificationCardStart);
assert.ok(notificationCardStart >= 0 && notificationCardEnd > notificationCardStart);
const notificationCard = html.slice(notificationCardStart, notificationCardEnd);
assert.ok(notificationCard.includes('class="ll-notif-useful" data-a="notifuseful"'));
assert.ok(notificationCard.includes("Mark as useful"));
assert.ok(!notificationCard.includes("ll-notif-dismiss"));
assert.ok(notificationCard.includes('data-notif-action="delete"'),
  "Swipe-to-delete must remain available.");
assert.ok(html.includes("function markNotificationUseful(id){"));
assert.ok(html.includes("n.userMarkedUseful=true;n.priority='useful';n.aiBucket='useful'"));
assert.ok(html.includes("if(action==='useful')entry.useful=(entry.useful||0)+1"));
assert.ok(html.includes("Number(p.useful||0)*4"),
  "Useful feedback must influence future notification ranking.");
assert.ok(html.includes("!n.userMarkedUseful"),
  "AI triage must not overwrite a user's explicit useful rating.");
assert.ok(html.includes("notifuseful:()=>markNotificationUseful(i)"));

console.log("Google bidirectional task/calendar sync and unified activity notification regression checks passed.");
