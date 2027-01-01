const assert = require('node:assert/strict');
const fs = require('node:fs');
const html = fs.readFileSync('index.html', 'utf8');
const worker = fs.readFileSync('cloudflare-worker.js', 'utf8');
const inventory = fs.readFileSync('desktop/LifeLink.Desktop/DeviceInventory.cs', 'utf8');
const desktop = fs.readFileSync('desktop/LifeLink.Desktop/MainWindow.xaml.cs', 'utf8');
const deviceTile = html.slice(html.indexOf('function lifeLinkDeviceAppCardNode('), html.indexOf('\nfunction appCardNode('));
assert.ok(deviceTile.includes('ll-app-tile-mode-compact'));
assert.equal(deviceTile.includes('mode==='), false);
assert.equal(deviceTile.includes('ll-app-tile-subtitle'), false);
const confirm = html.slice(html.indexOf('function lifeLinkBrowserVaultAskConfirmWithLease('), html.indexOf('\nasync function lifeLinkBrowserVaultEnsureUnlocked('));
assert.ok(confirm.includes('return new Promise(resolve=>'));
assert.ok(confirm.includes('resolve(false)'));
assert.ok(confirm.includes('resolve(result!==false)'), 'a failed native send must not be reported as a confirmed import');
assert.ok(confirm.includes('resolve(result!==false)'));
const importFiles = html.slice(html.indexOf('async function lifeLinkBrowserVaultImportFiles('), html.indexOf('\nfunction lifeLinkEnableDeviceAutoImport('));
assert.ok(importFiles.includes('await lifeLinkBrowserImportPasswordCsv(file)'));
assert.ok(importFiles.includes('await lifeLinkBrowserImportCookiesFile(file)'));
assert.ok(importFiles.includes('if(imported)accepted++;else skipped++;'));
assert.ok(html.includes('includeProtectedData,includeHistory:includeProtectedData'));
assert.ok(inventory.includes('if (includeProtectedData)'));
assert.ok(inventory.includes('ReadPasswordCsvExports(warnings, detectedProfiles)'));
assert.ok(desktop.includes('message.TryGetProperty("includeProtectedData"'));
assert.ok(!/if \(includeHistory\)[\s\S]{0,1000}ReadChromiumPasswords/.test(inventory));
const browserCollector = html.slice(html.indexOf('function aiOrganiserCollectBrowser('), html.indexOf('\nasync function runAIOrganiser('));
assert.ok(browserCollector.includes('new Set(["bookmark","history","tab","download","page"])'));
assert.ok(browserCollector.includes('Page deliberately read inside LifeLink'));
assert.ok(browserCollector.includes('String(item.pageText||"").slice(0,4200)'));
assert.ok(html.includes('"browser-page":5') && html.includes('source.kind==="browser-page"'),
  'deliberately read pages may support tasks only when they contain concrete actionable evidence.');
const pageCollector = html.slice(html.indexOf('function aiOrganiserCollectPageIntelligence('), html.indexOf('\nasync function runAIOrganiser('));
assert.ok(pageCollector.includes('LifeLink Page Engine'));
assert.ok(pageCollector.includes('Page type:'));
assert.ok(pageCollector.includes('Actionable instructions extracted from page content'));
assert.ok(pageCollector.includes('slice(0,16)'));
assert.ok(html.includes('aiOrganiserCollectPageIntelligence(sources);'));
assert.ok(html.includes('async()=>lifeLinkSendBrowserImport(true,{existingLease:true})'), 'profile import must transfer the existing operation lease to the native response');
assert.ok(html.includes('lpeSanitisePageIntelligence(model.intelligence)'));
assert.ok(html.includes('lpeSavePageProgress(String(model.title||activeBrowserApp?.name||\'Website activity\'),steps,model.intelligence)'));
assert.ok(browserCollector.includes('lifeLinkBrowserVaultIsUnlocked()'));
assert.equal(/kind:\s*["'](?:credential|cookie|autofill|payment)["']/.test(browserCollector), false);
assert.ok(html.includes('aiOrganiserCollectBrowser(sources);'));
assert.ok(html.includes('Browser visits, tabs, bookmarks and download references are passive metadata only and must never create tasks.'));
assert.ok(html.includes('browser-visit'), 'browser visit sources must be in the browser-only evidence class');
const removeTask = html.slice(html.indexOf('function removeTask('), html.indexOf('\nfunction commitTaskDismissal('));
assert.ok(removeTask.includes("archiveTaskOutcome(task,'dismissed'"));
const archive = html.slice(html.indexOf('function archiveTaskOutcome('), html.indexOf('\nfunction completeTask('));
assert.ok(archive.includes('aiManaged:task.aiManaged===true'));
assert.ok(html.includes('aiSourceServices:Array.isArray(item.aiSourceServices)'));
assert.ok(html.includes('learnedPreferences'));
assert.ok(html.includes('feedbackHash=aiOrganiserHash(JSON.stringify(taskFeedback))'));
assert.ok(html.includes('state.feedbackHash=feedbackHash'));
assert.ok(html.includes('function aiOrganiserMarkTaskSurfaced('));
assert.ok(html.includes('aiSurfaceDays)>=3'));
assert.ok(html.includes('outcome:"ignored_after_repeated_exposure"'));
assert.ok(html.includes('visibly surfaced in expanded task bubbles'));
assert.ok(html.includes('function aiOrganiserMicrosoftPages('));
assert.ok(html.includes('[tokenField]:token'));
assert.ok(html.includes('user_id:"me"'));
assert.ok(html.includes('function aiOrganiserMarkCalendarActivitySurfaced('));
assert.ok(html.includes('const passiveCalendarFeedback='));
assert.ok(html.includes('String(item.date||"").length===10&&isDate(String(item.date||""))'), 'undated calendar items must not be inferred as ignored');
assert.ok(html.includes('outcome:"calendar_ignored_after_repeated_exposure"'));
assert.ok(html.includes('explicitCalendarFeedback'));
const calendarMarkup=html.slice(html.indexOf('function taskCalendarActivitiesHtml('),html.indexOf('\nfunction ',html.indexOf('function taskCalendarActivitiesHtml(')+15));
assert.ok(calendarMarkup.includes('todo-event-group-bar'), 'Home must use the grouped Events accordion copied from To Do.');
assert.ok(calendarMarkup.includes('data-a="eventtick"'), 'Home event occurrences must retain the To Do completion interaction.');
assert.ok(calendarMarkup.includes('data-a="todoEventGroup"'), 'Home event groups must retain the To Do disclosure interaction.');
assert.ok(!calendarMarkup.includes('aiOrganiserMarkCalendarActivitySurfaced(item)'), 'Replacing the old Home calendar-activity list must not falsely record AI suggestions as visibly surfaced.');
assert.ok(!calendarMarkup.includes('data-a="calendarActivityComplete"') && !calendarMarkup.includes('data-a="calendarActivityDismiss"'), 'The replacement must not retain the old calendar-activity action path.');
assert.ok(html.includes("fetch(LL_CONFIG.apiUrl+'/api/chat'"));
assert.ok(html.includes("model:($('#af-model')&&$('#af-model').value)||'auto'"));
assert.ok(worker.includes('"microsoft_teams"'));
assert.ok(worker.includes('Chat.Read,ChannelMessage.Read.All,Channel.ReadBasic.All,Team.ReadBasic.All,offline_access,User.Read'));
assert.ok(worker.includes('teams: { toolkit: "microsoft_teams", alias: "LifeLink Microsoft Teams" }'));
assert.ok(worker.includes('["MICROSOFT_TEAMS_", "microsoft_teams"]'));
assert.ok(html.includes('data-a="microsoftadd"'), 'Microsoft manager has one Add account entry point.');
assert.ok(html.includes('data-a="microsoftconnect" data-k="personal"'), 'the account picker supports the unified personal Microsoft 365 connection.');
assert.ok(html.includes('Personal Microsoft account'), 'the Microsoft account picker must make the personal option explicit.');
assert.ok(html.includes('data-a="microsoftconnect" data-k="work"'), 'Microsoft manager supports adding a work or school Microsoft 365 account.');
assert.ok(html.includes('aria-label="Choose Microsoft account type"'), 'Microsoft account type must be selected before redirecting to sign-in.');
assert.ok(html.includes('microsoftAccountSupportsOrganisationServices(account)'), 'personal Microsoft accounts must skip organisation-only Teams collection.');
assert.ok(!html.includes('data-a="microsoftconnect" data-k="microsoft_365">＋ Add'), 'Microsoft manager must not use a generic Add account button.');
assert.ok(html.includes('function microsoftSyncAccounts(){'));
assert.ok(html.includes('async function microsoftSyncNow(options={})'));
assert.ok(html.includes('Sync all Microsoft accounts'));
assert.ok(html.includes('async function aiOrganiserCollectTeams('));
assert.ok(html.includes('"MICROSOFT_365_CHATS_GET_ALL_CHATS"'));
assert.ok(html.includes('"MICROSOFT_365_LIST_CHAT_MESSAGES"'));
assert.ok(html.includes('"MICROSOFT_365_LIST_USER_JOINED_TEAMS"'));
assert.ok(html.includes('"MICROSOFT_365_TEAMS_LIST_CHANNELS"'));
assert.ok(html.includes('"MICROSOFT_365_TEAMS_LIST_CHANNEL_MESSAGES"'));
assert.ok(html.includes('message.messageType||message.message_type||"message"'));
assert.ok(html.includes('message.deletedDateTime||message.deleted_date_time'));
assert.ok(html.includes('expand:"replies"'));
assert.ok(html.includes('message.webUrl||message.web_url||channel.webUrl||chat.webUrl||"'));
assert.ok(html.includes('"teams-message":6'));
assert.ok(html.includes('Teams chat and channel messages may contain direct requests'));
console.log('LifeLink Vault and browser-intelligence regression tests passed.');

const freshDefaults = html.slice(html.indexOf('function freshUserData('), html.indexOf('\nlet currentEmail'));
assert.ok(freshDefaults.includes('aiOrganizer:{enabled:false,intervalSeconds:60,automationConsentVersion:0'),
  'automatic organisation must be disabled by default for new accounts.');
const loadMigration = html.slice(html.indexOf('function loadUserSession()'), html.indexOf('\ntry{loadUserSession();'));
assert.ok(loadMigration.includes('const hasOrganiserConsent=S.aiOrganizer.automationConsentVersion===1'),
  'legacy organiser state must not silently inherit automatic processing without the new consent version.');
assert.ok(loadMigration.includes('S.aiOrganizer.pendingConnectorSources=[]') &&
  loadMigration.includes('S.aiOrganizer.googleMessagePreviewHashes={}') &&
  loadMigration.includes('S.aiOrganizer.microsoftMessagePreviewHashes={}'),
  'legacy queued connector content and preview caches must be cleared until the user opts in.');
assert.ok(loadMigration.includes('S.aiOrganizer.intervalSeconds=60'),
  'the persisted organiser polling interval must be normalised to one minute.');
assert.ok(html.includes("askConfirm('Enable automatic organisation'"),
  'enabling automatic organisation must require an explicit, informative confirmation.');
assert.ok(html.includes('function lifeLinkRevokeAIOrganiserConsent()'),
  'users must be able to revoke automatic organiser context permission.');
assert.ok(html.includes('S.aiOrganizer.pendingConnectorSources=[]') &&
  html.includes('S.aiOrganizer.googleMessagePreviewHashes={}') &&
  html.includes('S.aiOrganizer.microsoftMessagePreviewHashes={}'),
  'revoking permission must clear queued connector content and source preview caches.');
assert.ok(html.includes('aiOrganiserTimer=setInterval(poll,60000)'),
  'background organiser checks must not poll every ten seconds.');
assert.ok(html.includes('now-aiOrganiserLastFullScanAt>=15*60*1000'),
  'deep connector scans must be rate-limited to fifteen minutes.');
assert.ok(html.includes("S.aiOrganizer?.enabled===true?'checked':''"),
  'the settings control must reflect explicit opt-in, not an implicit enabled default.');

assert.ok(html.includes('function aiOrganiserConsentIsCurrent(consentAt)'),
  'connector and organiser work must revalidate the active consent generation.');
assert.ok(html.includes('aiOrganiserAbortController.abort()'),
  'pausing or revoking organiser consent must abort an in-flight AI request.');
assert.ok(html.includes('signal:requestController.signal'),
  'the organiser AI request must be cancellable when permission is withdrawn.');
assert.ok(html.includes('if(opts.signal?.aborted)throw new Error'),
  'an AI request cancelled while awaiting first-use approval must not be sent afterwards.');
assert.ok(html.includes('if(!aiOrganiserConsentIsCurrent(consentAt))return'),
  'connector ingestion must discard results if permission changes while a connector request is in flight.');

assert.ok(html.includes('<p style="margin:6px 0 10px">Off by default. When enabled, LifeLink periodically reviews relevant information') && !html.includes('<p class="sub" style="font-size:12px;margin:6px 0 10px">Off by default.'), 'the new permission notice must remain readable body copy rather than muted helper text.');
