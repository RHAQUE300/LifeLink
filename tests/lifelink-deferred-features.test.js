const fs = require('node:fs');
const vm = require('node:vm');
const assert = require('node:assert/strict');
const readUtf8 = path => fs.readFileSync(path, 'utf8').replace(/\r\n/g, '\n');
const pageSource = readUtf8('lifelink-page-intelligence.js');
const pageWindow = {};
vm.runInNewContext(pageSource, { window: pageWindow, globalThis: pageWindow, URL, console });
const analyse = pageWindow.LifeLinkPageIntelligence.analyse;
const recipe = analyse('<title>Soup</title><meta name="description" content="A useful soup."><script type="application/ld+json">{"@type":"Recipe","name":"Soup","recipeIngredient":["water","salt"],"recipeInstructions":[{"@type":"HowToStep","text":"Chop the vegetables."},{"@type":"HowToStep","text":"Simmer for 20 minutes."}],"totalTime":"PT30M"}</script><h1>Soup</h1><h2>Method</h2><ol><li>Chop the vegetables.</li><li>Simmer for 20 minutes.</li></ol>');
assert.equal(recipe.pageType, 'Recipe');
assert.equal(recipe.actions.length, 2);
assert.ok(recipe.facts.some(x => x.label === 'Ingredients'));
assert.equal(recipe.summary, 'A useful soup.');
const guide = analyse('<title>Setup guide</title><h1>Setup</h1><h2>Install</h2><h3>Launch</h3><ol><li>Download the package.</li><li>Install the app.</li><li>Open the app.</li></ol>');
assert.equal(guide.pageType, 'Procedural guide');
assert.equal(guide.actions.length, 3);
const faq = analyse('<title>Questions</title><script type="application/ld+json">{"@type":"FAQPage","mainEntity":[{"@type":"Question","name":"How do I start?","acceptedAnswer":{"@type":"Answer","text":"Create an account."}}]}</script><h1>Questions</h1>');
assert.equal(faq.pageType, 'FAQ');
assert.ok(faq.schemaTypes.includes('Question'));
const bland = analyse('<title>Home</title><p>Welcome to our website. We provide information.</p>');
assert.equal(bland.actions.length, 0);
const integrationsSource = readUtf8('lifelink-integrations.js');
const oauthStart = integrationsSource.slice(integrationsSource.indexOf('async function startOAuth'), integrationsSource.indexOf('async function finishOAuth'));
assert.ok(oauthStart.indexOf("root.open('about:blank'") < oauthStart.indexOf('await root.crypto.subtle.digest'), 'Browser OAuth tab must be reserved before the first asynchronous PKCE operation.');
const integrationWindow = {
  crypto: { getRandomValues: a => a }, location: { search:'', origin:'https://example.test', pathname:'/LifeLink/' },
  localStorage: { getItem:()=>null }, sessionStorage: { getItem:()=>null }
};
vm.runInNewContext(readUtf8('lifelink-integrations.js'), { window:integrationWindow, globalThis:integrationWindow, URL, URLSearchParams, TextEncoder, AbortSignal, console });
const api = integrationWindow.LifeLinkIntegrations;
assert.equal(api.validateConnector({name:'Example',baseUrl:'https://api.example.com/',authType:'none'}).ok,true);
assert.equal(api.validateConnector({name:'Bad',baseUrl:'http://api.example.com/',authType:'none'}).ok,false);
assert.equal(api.validateConnector({name:'Bad',baseUrl:'https://u:p@api.example.com/',authType:'none'}).ok,false);
assert.throws(()=>api.safeEndpoint({baseUrl:'https://api.example.com/'},'https://evil.example/x'),/relative API path/);
assert.throws(()=>api.safeEndpoint({baseUrl:'https://api.example.com/'},'//evil.example/x'),/relative API path/);
assert.equal(api.safeEndpoint({baseUrl:'https://api.example.com/v1/'},'tasks',{limit:5}).href,'https://api.example.com/v1/tasks?limit=5');
assert.deepEqual(JSON.parse(JSON.stringify(api.redact({title:'safe',access_token:'secret',nested:{api_key:'hidden'}},0))),{title:'safe',access_token:'[redacted]',nested:{api_key:'[redacted]'}});
const appSource = readUtf8('index.html');
const desktopSource = readUtf8('desktop/LifeLink.Desktop/MainWindow.xaml.cs');
const idxContent = appSource;
const workerSource = readUtf8('cloudflare-worker.js');
assert.ok(workerSource.includes('if (operation === "calendar.list")') && workerSource.includes('if (["calendar.create", "calendar.update"].includes(operation))') && workerSource.includes('if (operation === "calendar.delete")'), 'Google Calendar list, create, update and delete must share the validated Worker API.');
assert.equal((workerSource.match(/if \(\["calendar\.create", "calendar\.update"\]\.includes\(operation\)\)/g)||[]).length,1,'Only one Google Calendar create/update handler may be active.');
assert.ok(workerSource.includes('Event end must be after its start'), 'Google Calendar writes must validate event end/start ordering.');
assert.ok(workerSource.includes('const localId = typeof body.localId === "string"') && workerSource.includes('calendarEvent.id = "ll" + hex.slice(0, 40)'), 'Google Calendar event creation must use a stable user-scoped ID for safe retries.');
assert.ok(workerSource.includes('error.status = response.status') && workerSource.includes('error.status !== 409'), 'Google Calendar create retries must detect an existing event instead of creating duplicates.');
assert.equal((appSource.match(/requestGoogleService\('calendar\.create',\{localId:String\((?:event|local)\.id\),event:payload\}(?:,accountId)?\)/g)||[]).length,2, 'Both normal save and multi-account Sync must use the same stable local event ID.');
assert.ok(workerSource.includes('new Date(Date.UTC(year, month - 1, day))'), 'Date-only Google Calendar dates must reject impossible days such as February 30.');
assert.ok(workerSource.includes('async function askMuse(messages, env)') && workerSource.includes('env.META_MODEL_API_KEY') && workerSource.includes('muse: askMuse'), 'Meta Muse must be supported as an optional API provider.');
assert.ok(workerSource.includes('model: env.META_MODEL_NAME || "muse-spark-1.3"'), 'Muse requests must use the current Spark model or a Worker override.');
assert.ok(workerSource.includes('async function askOpenRouter(messages, env)') && workerSource.includes('env.OPENROUTER_API_KEY') && workerSource.includes('model: "openrouter/free"') && workerSource.includes('openrouter: askOpenRouter'), 'OpenRouter must use its zero-priced free-model router through the server-side API key.');
assert.ok(workerSource.includes('requested === "auto" && !available.openrouter') && workerSource.includes('const order = ["openrouter"]'), 'Auto must require OpenRouter and every hosted request must use only the free router.');
assert.ok(workerSource.includes('FREE_MODE_MEDIA_UNSUPPORTED') && workerSource.includes('if (mediaMode)'), 'Free AI mode must reject unsupported media without invoking a paid multimodal provider.');
assert.ok(workerSource.includes('const requested = ["auto", "openrouter"].includes(requestedRaw) ? requestedRaw : "auto"') && workerSource.includes('requested !== "auto" && requested !== "openrouter"'), 'Free LifeLink AI must not invoke other cloud providers, including Gemini web search, from Auto/OpenRouter mode.');
assert.ok(appSource.includes('Auto · free models only') && !appSource.includes('<option value="openai">') && !appSource.includes('<option value="anthropic">') && !appSource.includes('<option value="muse"'), 'The native AI selector must expose only free cloud model routes.');
assert.ok(appSource.includes('<option value="openrouter" data-label="OpenRouter · Free models">'), 'OpenRouter free models must be selectable in the native LifeLink AI panel.');
assert.ok(workerSource.includes('model: env.OPENAI_MODEL || "gpt-6.3-astra"') && workerSource.includes('https://api.openai.com/v1/responses') && workerSource.includes('max_output_tokens: 2048') && workerSource.includes('model: env.ANTHROPIC_MODEL || "claude-sonnet-5-5"'), 'OpenAI and Claude model choices must be current and configurable by Worker secret.');
// Meta Muse was retired from the free-only selector; OpenRouter is asserted above.
assert.ok(appSource.includes('.psm1,.psd1,.ps1xml,.bat,.cmd,.reg,.ahk,.vbs,.wsf') && appSource.includes('.csproj,.sln,.props,.targets'), 'The upload picker must accept PowerShell and project formats.');
assert.ok(appSource.includes('lpeSemanticStepToggle:()=>'), 'Native Page Engine must provide a working handler for semantic checklist checkboxes.');
assert.ok(pageSource.includes('lpe-intelligence-checklist-item'), 'Semantic suggestions must render as persisted checklist items once saved.');
const taskStatsStart = appSource.indexOf('function taskStatsHtml(){');
const taskStatsEnd = appSource.indexOf('function addTask(', taskStatsStart);
assert.ok(taskStatsStart >= 0 && taskStatsEnd > taskStatsStart, 'Home Task Outcomes renderer must remain testable.');
const taskStatsSource = appSource.slice(taskStatsStart, taskStatsEnd);
assert.doesNotMatch(taskStatsSource, /taskOutcomeChart\('(daily|weekly|monthly)'\)|Daily task outcomes|Weekly task outcomes|task-outcomes-chart-section/, 'Home must not render daily or weekly graphs.');
assert.doesNotMatch(taskStatsSource, /Overall stats · expand for today/, 'The overall-stats helper line must be removed.');
assert.ok(taskStatsSource.includes('task-outcomes-disclosure'), 'Overall Task Outcomes metrics must be collapsed by default.');
assert.ok(taskStatsSource.includes('Open / on track'), 'The Open / on track figure must remain in the summary.');
assert.ok(taskStatsSource.includes('taskCalendarActivitiesHtml()'), 'Calendar activities must be contained in the Task Outcomes dropdown.');
assert.ok(!taskStatsSource.includes('task-outcomes-summary::before'), 'Task Outcomes must not show a plus/minus indicator.');
const bubbleDisclosureSource = readUtf8('lifelink-bubble-engine.js');
assert.ok(appSource.includes("if(disclosure.open&&slot&&window.LifeLinkBubbleEngine)slot.innerHTML=window.LifeLinkBubbleEngine.suggestionsHtml();") && bubbleDisclosureSource.includes('const exposureChanged = pending.some(markSuggestionSurfaced);') && bubbleDisclosureSource.includes('const ignoredChanged = learnIgnoredSuggestions(state);'), 'Collapsed recommendations must not be surfaced or counted as ignored until the user opens Task Outcomes.');
assert.ok(appSource.includes("(U.taskStatsExpanded?' open':'')"), 'Task Outcomes expanded state must survive homepage rerenders.');
assert.ok(appSource.includes("disclosure.querySelector('#task-bubble-suggestions')") && appSource.includes('slot.innerHTML=window.LifeLinkBubbleEngine.suggestionsHtml()'), 'Recommendations must only be surfaced after the user opens Task Outcomes.');
assert.ok(appSource.includes('recentlyOpenedHtml()') && appSource.includes('recentopen:()=>openRecentItem(i)'), 'Home Recents must list and reopen recently used items.');
assert.ok(appSource.includes('<details class="recent-open-disclosure"') && appSource.includes('function refreshRecentlyOpenedDaily()'), 'Recents must use a daily-refreshed collapsed disclosure row.');
assert.ok(appSource.includes('recentSnapshotsEnabled')&&appSource.includes('id="lifelink-recent-snapshots"')&&appSource.includes('recentSnapshotStorageKey()'), 'Recents must provide a Settings toggle and device-local snapshot storage.');
assert.ok(appSource.includes('lifelink.recentWebsiteSnapshot')&&desktopSource.includes('CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg'), 'Native WebView2 viewport snapshots must reach Recents.');
assert.ok(appSource.includes("item.status==='open'"), 'Calendar activities list only open outcomes.');
assert.ok(appSource.includes('function recordRecentlyOpened(item)'), 'WebView2 and device-app launches must be captured in Recents.');
assert.ok(appSource.includes('function chatRetentionHours(chat)') && appSource.includes('function restoreDeletedChat(id)'), 'Deleted AI chats must support timed retention and restoration.');
assert.ok(appSource.includes('function aiChatSummary(chat)') && appSource.includes('const summary=aiChatSummary(c);') && appSource.includes('title="'), 'AI chat previews must be available on hover.');
assert.ok(appSource.includes('function aiCrossChatContext()') && appSource.includes('RECENT CONTEXT FROM OTHER SAVED CHATS'), 'AI context must be shared across recent chats.');
assert.ok(appSource.includes('aiFirstUseAcknowledged') && !appSource.includes('class="af-disclaimer"'), 'AI notice must be a one-time acknowledgement, not a recurring disclaimer.');
assert.ok(appSource.includes('async function ensureAIFirstUseAcknowledged()') && appSource.includes('await ensureAIFirstUseAcknowledged()'), 'Every shared AI request path must wait for first-use notice approval.');
assert.ok(appSource.includes("No data was sent to an AI provider"), 'Cancelling first-use approval must prevent the AI request.');
assert.ok(appSource.includes('function notificationIsUseful(n)') && appSource.includes("return section('Useful',useful,true)+section('Other',other,false)"), 'Notifications must use only Useful and Other groups.');
assert.ok(appSource.includes('if(!notificationIsUseful(notification)||!S?.p'), 'Only Useful notifications may trigger desktop alerts.');
assert.ok(appSource.includes('function checkTaskCalendarReminders()') && appSource.includes('task:deadline:'), 'Task deadlines must generate deduplicated reminders.');
assert.ok(appSource.includes('calendar:event:'), 'Calendar events must generate deduplicated reminders.');
assert.ok(appSource.includes("calendar.create") && appSource.includes("calendar.update") && appSource.includes("calendar.delete"), 'Google Calendar must expose two-way create, update and delete.');
assert.ok(appSource.includes('function openProfileImageCropper(sourceUrl)') && appSource.includes('profile-crop-preview'), 'Profile photos must have an adjustable circular crop editor.');
assert.ok(!appSource.includes('Unlock with your passphrase to view the eight categories of imported browser data.'), 'Outdated Browser Vault notice must be removed without disabling the vault.');
assert.ok(!appSource.includes('Focus statistics &amp; history'), 'Focus statistics and history panel must be removed.');
assert.ok(!appSource.includes('Start with one thought'), 'The empty Notes promo panel must be removed.');
assert.ok(!appSource.includes('File handling &amp; privacy') && appSource.includes('.psm1') && appSource.includes('.psd1'), 'The collapsible is removed while PowerShell formats remain accepted.');
assert.ok(appSource.includes('function aiOrganiserCompletionEvidenceIsValid(task,completion,sourceById)'), 'Submission auto-completion must use an evidence validator.');

const completionStart = appSource.indexOf('function aiOrganiserCompletionEvidenceIsValid(task,completion,sourceById)');
const completionEnd = appSource.indexOf('\nasync function runAIOrganiser(){', completionStart);
assert.ok(completionStart >= 0 && completionEnd > completionStart);
const completionCheck = vm.runInNewContext('(()=>{' + appSource.slice(completionStart, completionEnd) + '; return aiOrganiserCompletionEvidenceIsValid;})()', {});
const submissionTask = {id:'submit-bio',title:'Submit Biology assignment',notes:'Hand in the final Biology assignment.',aiSources:['mail:biology']};
const submissionSource = {id:'mail:biology',kind:'email',text:'Your Biology assignment has been successfully submitted. Thank you.'};
const completionSources = new Map([['mail:biology',submissionSource]]);
assert.equal(completionCheck(submissionTask,{evidence:'Your Biology assignment has been successfully submitted.',sourceIds:['mail:biology'],confidence:0.98},completionSources),true,'Exact, high-confidence source confirmation should complete a submission.');
assert.equal(completionCheck(submissionTask,{evidence:'Your Biology assignment has not been submitted yet.',sourceIds:['mail:biology'],confidence:0.99},completionSources),false,'A negative submission status must never auto-complete.');
assert.equal(completionCheck(submissionTask,{evidence:'Your Biology assignment has been successfully submitted.',sourceIds:['browser:visit'],confidence:0.99},new Map([['browser:visit',{id:'browser:visit',kind:'browser-visit',text:'Your Biology assignment has been successfully submitted.'}]])),false,'Browser visits alone must never auto-complete a submission.');
assert.equal(completionCheck(submissionTask,{evidence:'Your Biology assignment has been successfully submitted.',sourceIds:['calendar:event'],confidence:0.99},new Map([['calendar:event',{id:'calendar:event',kind:'calendar-event',text:'Your Biology assignment has been successfully submitted.'}]])),false,'Calendar event records must not be accepted as submission proof.');
assert.equal(completionCheck({id:'read',title:'Read Biology chapter',notes:''},{evidence:'Your Biology assignment has been successfully submitted.',sourceIds:['mail:biology'],confidence:0.99},completionSources),false,'Ordinary tasks must not be auto-completed by submission confirmation.');
assert.equal(completionCheck(submissionTask,{evidence:'Your Biology assignment has been successfully submitted.',sourceIds:['mail:biology'],confidence:0.9},completionSources),false,'Low-confidence completion proposals must be rejected.');

assert.doesNotMatch(appSource, /taskChart|task-chart-|TASK_CHART_SERIES|taskOutcomeChart/,
  'Daily and weekly task graph code, controls and styling must be fully removed.');
assert.match(taskStatsSource, /task-outcomes-overview/,
  'The numerical Task Outcomes summary must remain after graph removal.');
assert.match(taskStatsSource, /Daily progress/,
  'The non-graph daily progress indicator must remain.');
assert.ok(appSource.includes('id="lifelink-disclosure-stability-v1"'), 'Stable disclosure overrides must be present.');
assert.ok(appSource.includes('block-size:auto!important;') && appSource.includes('transition:none!important;'), 'Native details-content interpolation must not collapse dropdowns during toggles.');
assert.ok(appSource.includes("details[open]>summary::before{content:'−'!important}"), 'Disclosure plus icons must switch to a minus when expanded.');

const bubbleSource = readUtf8('lifelink-bubble-engine.js');
const bubbleWindow = { URL, console, open(){} };
vm.runInNewContext(bubbleSource, { window:bubbleWindow, globalThis:bubbleWindow, URL, console, Date, Math, Set, Map, Array, String, Number, Object, JSON });
const bubbleApi = bubbleWindow.LifeLinkBubbleEngine;
const bubbleState = {
  p:{automaticBubbles:true},
  tasks:[
    {id:'a',title:'Prepare Biology assignment',notes:'Research cell structure',sid:'course:biology',createdAt:1,links:[{t:'Assignment brief',u:'https://school.example/biology/assignment'}]},
    {id:'b',title:'Complete Biology assignment',notes:'Write cell structure report',sid:'course:biology',createdAt:2,links:[]},
    {id:'c',title:'Book dentist appointment',notes:'Call clinic',createdAt:3,links:[]}
  ],
  pageProgress:[{id:'page-a',taskId:'a',title:'Biology assignment brief',url:'https://school.example/biology/assignment',steps:[]}],
  links:[{t:'Biology course',u:'https://school.example/biology'}],
  customApps:[],apps:[],resources:[],bubbles:[],bubbleSuggestions:[]
};
bubbleApi.bindState(bubbleState);
assert.equal(bubbleApi.reconcile(bubbleState),true,'first reconciliation must create persistent resources and bubbles');
assert.ok(bubbleState.bubbles.length>=2,'unrelated activities must not be merged');
const biologyBubble=bubbleState.bubbles.find(item=>item.taskIds.includes('a'));
assert.ok(biologyBubble && biologyBubble.taskIds.includes('b'),'shared source activity must group related tasks');
assert.ok(bubbleState.resources.some(item=>item.url==='https://school.example/biology/assignment'),'task and PageProgress URLs must enter the Resource Index');
assert.ok(biologyBubble.resourceIds.length>0,'resources attached to a task must be linked to its Bubble');
const stableBubbleIds=bubbleState.bubbles.map(item=>item.id).sort();
bubbleApi.reconcile(bubbleState);
assert.deepEqual(bubbleState.bubbles.map(item=>item.id).sort(),stableBubbleIds,'reconciliation must not create duplicate Bubbles');
assert.ok(bubbleApi.taskGroups(bubbleState.tasks).some(group=>group.tasks.length===2),'Bubble task groups must expose related tasks');
bubbleState.p.automaticBubbles=false;
const manualTask={id:'d',title:'Manual task',createdAt:4,links:[]};
bubbleState.tasks.push(manualTask);
bubbleApi.reconcile(bubbleState);
assert.equal(manualTask.autoBubbleId,undefined,'turning automatic Bubbles off must stop automatic task assignment');
assert.ok(bubbleApi.safeUrl('javascript:alert(1)')==='','resource URLs must reject unsafe schemes');
assert.ok(bubbleApi.safeUrl('https://user:pass@example.com')==='','resource URLs must reject embedded credentials');
assert.ok(bubbleApi.safeUrl('https://example.com/path#section')==='https://example.com/path','resource URLs must remove fragments for canonical identity');
const adaptiveResource=bubbleState.resources.find(item=>item.url==='https://school.example/biology/assignment');
assert.ok(adaptiveResource,'The Biology task resource must be indexed.');
const neutralScore=bubbleApi.resourcePreferenceScore(bubbleState,adaptiveResource);
assert.equal(bubbleApi.recordResourceInteraction(adaptiveResource.id,'opened'),true);
const openedScore=bubbleApi.resourcePreferenceScore(bubbleState,adaptiveResource);
assert.ok(openedScore>neutralScore,'Opening a recommended resource must increase the score for similar resources.');
assert.equal(bubbleApi.recordResourceInteraction(adaptiveResource.id,'accepted'),true);
const acceptedScore=bubbleApi.resourcePreferenceScore(bubbleState,adaptiveResource);
assert.ok(acceptedScore>openedScore,'Accepting a resource must further increase its preference score.');
assert.equal(bubbleApi.recordResourceInteraction(adaptiveResource.id,'dismissed'),true);
assert.ok(bubbleApi.resourcePreferenceScore(bubbleState,adaptiveResource)<acceptedScore,'Dismissing a resource must lower its future recommendation score.');
const priorDay1=new Date(Date.now()-2*86400000).toISOString().slice(0,10);
const priorDay2=new Date(Date.now()-86400000).toISOString().slice(0,10);
const ignoredSuggestion={id:'ignored-suggestion',type:'resource-to-bubble',resourceId:adaptiveResource.id,bubbleId:biologyBubble.id,confidence:.4,reason:'Old low-priority resource',status:'pending',createdAt:Date.now()-8*86400000,surfaceDays:[priorDay1,priorDay2]};
bubbleState.bubbleSuggestions.push(ignoredSuggestion);
bubbleApi.suggestionsHtml();
assert.ok(ignoredSuggestion.ignoredLearnedAt,'Suggestions ignored across repeated exposures must become an adaptive preference signal.');
assert.ok((bubbleState.resourcePreferences||{})[bubbleApi.resourcePreferenceKey(adaptiveResource)].ignored>=1,'Repeated ignored suggestions must reduce preference for that resource type/site.');

assert.ok(idxContent.includes('Launch web version ↗'),'desktop tiles must expose the web launch action when Desktop is primary');
assert.ok(idxContent.includes('lifeLinkDesktopHostReady&&hasExactDesktop'),'a matching installed app should default to Desktop in the desktop runtime');
const bubbleEngineSourceForUI = readUtf8('lifelink-bubble-engine.js');
assert.ok(bubbleEngineSourceForUI.includes('function reconcile(state)') && bubbleEngineSourceForUI.includes('attachResourceToBubble(state, resource, bubble, "auto")'), 'Related resources must be linked to Task Bubbles automatically without an approval prompt.');
assert.ok(bubbleEngineSourceForUI.includes('function linkResourceToBubble') && bubbleEngineSourceForUI.includes('function unlinkResourceFromBubble'), 'Automatic resource links must retain manual link and unlink overrides.');
assert.ok(!idxContent.includes('bubbleSuggestionAccept'), 'Automatic Bubble linking must not require manual suggestion approval.');

// Connectors layout, multi-account Composio ingestion and guaranteed refresh cadence.
const drawerCssStart = appSource.indexOf('<style id="lifelink-app-drawer-browser-layout-v1">');
const drawerCssEnd = appSource.indexOf('</style>', drawerCssStart);
assert.ok(drawerCssStart >= 0 && drawerCssEnd > drawerCssStart, 'Five-tab drawer layout must remain testable.');
const drawerCss = appSource.slice(drawerCssStart, drawerCssEnd);
assert.ok(drawerCss.includes('grid-template-columns:repeat(5,66px)'), 'Desktop App navigation must keep all five circular selectors on one row.');
assert.ok(drawerCss.includes('grid-template-columns:repeat(5,minmax(0,1fr))'), 'Responsive App navigation must keep all five circular selectors on one row.');
assert.doesNotMatch(drawerCss, /grid-template-columns:repeat\(6,/, 'No breakpoint may retain a sixth circular selector after the Resources tab is removed.');

const connectorsStart = appSource.indexOf("if(U.appTab==='connectors'){");
const connectorsEnd = appSource.indexOf("if(U.appTab==='device'){", connectorsStart);
assert.ok(connectorsStart >= 0 && connectorsEnd > connectorsStart, 'Connectors tab renderer must remain discoverable.');
const connectorsMarkup = appSource.slice(connectorsStart, connectorsEnd);
assert.equal((connectorsMarkup.match(/class="glass card ll-connector-panel"/g)||[]).length, 2, 'Connectors must show exactly two provider tiles.');
assert.ok(connectorsMarkup.includes('app-google-manager') && connectorsMarkup.includes('app-microsoft-manager'), 'Both provider tiles must show their account managers.');
assert.match(connectorsMarkup, /<details class="glass card ll-connector-panel"><summary class="ll-connector-collapsed-title">Google<\/summary>/, 'Google must be a collapsed name-only bar by default.');
assert.match(connectorsMarkup, /<details class="glass card ll-connector-panel"><summary class="ll-connector-collapsed-title">Microsoft<\/summary>/, 'Microsoft must be a collapsed name-only bar by default.');
const workspaceGoogleManagerStart = appSource.indexOf('function googleManagerMarkup(){');
const workspaceGoogleManagerEnd = appSource.indexOf('function renderGoogleManager()', workspaceGoogleManagerStart);
assert.ok(workspaceGoogleManagerStart >= 0 && workspaceGoogleManagerEnd > workspaceGoogleManagerStart, 'Google account manager renderer must remain discoverable.');
const workspaceGoogleManagerSource = appSource.slice(workspaceGoogleManagerStart, workspaceGoogleManagerEnd);
assert.ok(workspaceGoogleManagerSource.includes('<b>Accounts</b>'), 'Google expanded view must retain the shared Accounts heading.');
assert.ok(workspaceGoogleManagerSource.includes('data-a="googleconn"'), 'Google expanded view must offer a Personal Google connection.');
assert.ok(workspaceGoogleManagerSource.includes('data-a="googleworkspaceconn"'), 'Google expanded view must offer a Work or school Google Workspace connection.');
const microsoftManagerStart = appSource.indexOf('function microsoftManagerMarkup(){');
const microsoftManagerEnd = appSource.indexOf('function renderMicrosoftManager()', microsoftManagerStart);
assert.ok(microsoftManagerStart >= 0 && microsoftManagerEnd > microsoftManagerStart, 'Microsoft account manager renderer must remain discoverable.');
const microsoftManagerSource = appSource.slice(microsoftManagerStart, microsoftManagerEnd);
assert.ok(microsoftManagerSource.includes('<b>Accounts</b>'), 'Microsoft expanded view must retain the shared Accounts heading.');
assert.ok(microsoftManagerSource.includes('data-a="microsoftadd"'), 'Microsoft expanded view must expose one Add account action.');
const microsoftPickerStart = appSource.indexOf('function showMicrosoftAccountTypePicker(){');
const microsoftPickerEnd = appSource.indexOf('\nfunction renderMicrosoftManager()', microsoftPickerStart);
assert.ok(microsoftPickerStart >= 0 && microsoftPickerEnd > microsoftPickerStart, 'Microsoft Add account must open a dedicated account-type picker.');
const microsoftPickerSource = appSource.slice(microsoftPickerStart, microsoftPickerEnd);
assert.ok(microsoftPickerSource.includes('data-a="microsoftconnect" data-k="personal"'), 'Microsoft account picker must offer Personal.');
assert.ok(microsoftPickerSource.includes('data-a="microsoftconnect" data-k="work"'), 'Microsoft account picker must offer School or work.');
assert.ok(microsoftPickerSource.includes('aria-label="Choose Microsoft account type"'), 'Microsoft account type must be selected before the sign-in redirect.');
assert.match(appSource, /Scanning connected Google accounts/);
assert.match(appSource, /Scanning connected Microsoft accounts/);
assert.match(appSource, /data-a="connectoraccounttoggle"/, 'Both providers must support per-account activation and deactivation.');
assert.match(appSource, /data-a="connectoraccountrefresh"/, 'Both providers must support per-account refresh.');
assert.doesNotMatch(connectorsMarkup, /google-services-collapsible|Add Google services/, 'The Connectors page must not show an Add services feature.');

const googleManagerStart = appSource.indexOf('function googleManagerMarkup(){');
const googleManagerEnd = appSource.indexOf('\nfunction renderGoogleManager()', googleManagerStart);
assert.ok(googleManagerStart >= 0 && googleManagerEnd > googleManagerStart, 'Google account manager renderer must remain testable.');
const googleManagerSource = appSource.slice(googleManagerStart, googleManagerEnd);
assert.ok(googleManagerSource.includes('data-a="googleconn"') && googleManagerSource.includes('googledisc'), 'Google account connect and disconnect actions must remain available.');
assert.doesNotMatch(googleManagerSource, /Google services|google-services-collapsible|google-service-card|Add to Apps|<details/, 'Google connection UI must not render an add-services dropdown.');

assert.ok(appSource.includes('async function requestGoogleService(operation,params={},accountIdOverride=null)'), 'Google reads must support an explicit connected-account ID.');
assert.ok(appSource.includes('async function googleServiceApiCall(serviceId,path,method=\'GET\',query={},data,accountIdOverride=null)'), 'Google Tasks requests must pass through the selected account ID.');
const googleCollectorStart = appSource.indexOf('async function aiOrganiserCollectGoogle(sources,warnings,fullScan=false){');
const googleCollectorEnd = appSource.indexOf('\n\n\nasync function aiOrganiserCollectTeams', googleCollectorStart);
assert.ok(googleCollectorStart >= 0 && googleCollectorEnd > googleCollectorStart, 'Google Composio collector must remain testable.');
const googleCollector = appSource.slice(googleCollectorStart, googleCollectorEnd);
assert.ok(googleCollector.includes('.filter(account=>String(account.status||"").toUpperCase()==="ACTIVE"&&connectorAccountIsEnabled("google",account.id))') && googleCollector.includes('for(const account of accounts)'), 'Google ingestion must visit every active, enabled connected account, not only the selected account.');
assert.ok(googleCollector.includes('if(aiOrganiserContextEnabled("googleGmail"))work.push') && googleCollector.includes('requestGoogleService("gmail.list"') && googleCollector.includes('requestGoogleService("gmail.get"'), 'Gmail reads must be separately permission-gated for each Google account.');
assert.ok(googleCollector.includes('if(aiOrganiserContextEnabled("googleTasks"))work.push') && googleCollector.includes('googleServiceApiCall("tasks"') && googleCollector.includes('kind:"existing-task"'), 'Google Tasks reads must be separately permission-gated through the account-scoped Composio path.');
assert.ok(googleCollector.includes('if(fullScan)') && googleCollector.includes('if(aiOrganiserContextEnabled("googleCalendar"))work.push') && googleCollector.includes('if(aiOrganiserContextEnabled("googleDrive"))work.push') && googleCollector.includes('calendar.list') && googleCollector.includes('drive.list'), 'Calendar and Drive context must be separately permission-gated and confined to the slower deep scan.');
assert.ok(googleCollector.includes('google:"+account.id+":gmail:') && googleCollector.includes('google:"+account.id+":task:'), 'Google source identifiers must be account-scoped to prevent cross-account collisions.');
assert.ok(googleCollector.includes('googleMessagePreviewHashes'), 'Repeated Gmail scans must avoid re-fetching unchanged full message bodies.');

const microsoftCollectorStart = appSource.indexOf('async function aiOrganiserCollectMicrosoft(sources,warnings,fullScan=false){');
const microsoftCollectorEnd = appSource.indexOf('\n\n\nlet aiOrganiserIngestionBusy', microsoftCollectorStart);
assert.ok(microsoftCollectorStart >= 0 && microsoftCollectorEnd > microsoftCollectorStart, 'Microsoft Composio collector must remain testable.');
const microsoftCollector = appSource.slice(microsoftCollectorStart, microsoftCollectorEnd);
assert.ok(microsoftCollector.includes('const mailAndCalendar=[]') && microsoftCollector.includes('if(aiOrganiserContextEnabled("microsoftMail"))mailAndCalendar.push(') && microsoftCollector.includes('if(fullScan&&aiOrganiserContextEnabled("microsoftCalendar"))mailAndCalendar.push('), 'Outlook messages and calendar must each require their own context permission.');
assert.ok(microsoftCollector.includes('if(toolkit==="microsoft_365"&&aiOrganiserContextEnabled("microsoftTasks"))') && microsoftCollector.includes('MICROSOFT_365_LIST_TASK_LISTS') && microsoftCollector.includes('MICROSOFT_365_LIST_TASKS'), 'Microsoft To Do task lists must require their own context permission.');
assert.ok(microsoftCollector.includes('if(!fullScan)continue;') && microsoftCollector.includes('aiOrganiserContextEnabled("microsoftTeams")') && microsoftCollector.includes('aiOrganiserContextEnabled("microsoftFiles")'), 'Microsoft Teams, OneDrive and Excel scans must be permission-gated and held to the deep scan.');
assert.ok(microsoftCollector.includes('microsoftMessagePreviewHashes'), 'Repeated Outlook scans must avoid re-fetching unchanged full message bodies.');

assert.ok(appSource.includes('intervalSeconds:60') && appSource.includes('S.aiOrganizer.intervalSeconds=60;'), 'Existing accounts must migrate to the lower-cost sixty-second active organiser baseline.');
assert.ok(appSource.includes('aiOrganiserTimer=setTimeout(poll,delay)') && appSource.includes('return visible?(hasExternalContext?60000:180000):300000;'), 'the organiser must use recursive adaptive polling: 60 seconds for active connected sources, 3 minutes for local-only work, and 5 minutes while hidden.');
assert.ok(appSource.includes('document.addEventListener("visibilitychange",aiOrganiserWakeHandler)') && appSource.includes('window.addEventListener("focus",aiOrganiserWakeHandler)'), 'the organiser must wake promptly when the workspace becomes active.');
assert.ok(appSource.includes('async function refreshConnectedAccountSources(fullScan=false)'), 'Composio ingestion must run independently of AI analysis.');
assert.ok(appSource.includes('await refreshConnectedAccountSources(fullScan);'), 'each scheduler tick must await the provider data refresh before AI analysis.');
assert.ok(appSource.includes('if(!aiOrganiserBusy)await runAIOrganiser();'), 'each completed ingestion cycle must trigger at most one organiser analysis.');
assert.ok(appSource.includes('pendingConnectorSources'), 'fresh account data must be queued until the AI analysis pass can process it.');
assert.ok(appSource.includes('if(sources.length>=400||!source||!source.id)return;'), 'the collector capacity must match the 400-record pending queue so connected providers are not silently starved.');
assert.ok(appSource.includes('if(aiOrganiserIngestionBusy){'), 'provider polls must avoid overlapping one another without being blocked by AI analysis.');
assert.ok(appSource.includes('state.pendingConnectorSources=next'), 'new connector snapshots must be retained for subsequent AI analysis.');
assert.ok(appSource.includes('now-aiOrganiserLastFullScanAt>=5*60*1000'), 'Broad contextual sources must be scanned at a separate five-minute cadence.');
assert.doesNotMatch(appSource, /id="ai-org-interval"/, 'The fixed refresh cadence must not remain user-selectable.');
assert.ok(appSource.includes('aiOrganiserStageProposal("task-create"') && appSource.includes('addTask({title,src:"AI · "+services.join(" + "),pri:item.priority'), 'Connector findings must enter the native task-creation pipeline through the approval-aware proposal path.');


assert.doesNotMatch(appSource, /taskChart|task-chart-(?:wrap|svg|line|legend)/,
  'Task outcome graphs and their rendering code must be removed; the compact numerical summary remains.');
assert.ok(appSource.includes('id="af-model"') && appSource.includes('id="ai-full"'),
  'LifeLink AI must remain inside its native chat interface with the native model selector.');
assert.ok(appSource.includes("LL_CONFIG.apiUrl+'/api/chat'") && appSource.includes("model:($('#af-model')&&$('#af-model').value)||'auto'"),
  'Native AI chat requests must use the selected LifeLink model through the existing authenticated chat endpoint.');
assert.ok(appSource.includes('passiveTaskFeedback') && appSource.includes('ignored_after_repeated_exposure'),
  'Task bubble learning must account for cautious repeated non-engagement, not just explicit dismissals.');
assert.ok(appSource.includes('explicitTaskFeedback') && appSource.includes('Deleted') && appSource.includes('Too Tired') && appSource.includes('Blocked'),
  'Task feedback must distinguish deletion/irrelevance from fatigue or blockers.');
assert.ok(appSource.includes('When the pass is driven only by task feedback') && appSource.includes('update learnedPreferences only'),
  'A feedback-only learning pass must not create, update or dismiss tasks.');
assert.ok(appSource.includes("copy.append(title);") &&
  !appSource.includes("description.length>52") && !appSource.includes("description.length>76"),
  'All app card modes must show the app name without descriptions or category/description subtitles.');

console.log('LifeLink deferred-feature tests passed.');
