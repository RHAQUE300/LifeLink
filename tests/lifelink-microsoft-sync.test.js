const fs = require("node:fs");
const assert = require("node:assert/strict");
const html = fs.readFileSync("index.html", "utf8");

for (const name of [
  "microsoftSyncTasks",
  "microsoftSyncPushTask",
  "microsoftSyncApplyRemoteTask",
  "microsoftSyncQueueTask",
  "microsoftSyncNow",
  "microsoftSyncQueueExistingTasks"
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

console.log("Microsoft To Do bidirectional sync regression tests passed.");
