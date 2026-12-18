const fs = require('node:fs');
const vm = require('node:vm');
const assert = require('node:assert/strict');
const pageSource = fs.readFileSync('lifelink-page-intelligence.js', 'utf8');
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
const integrationsSource = fs.readFileSync('lifelink-integrations.js', 'utf8');
const oauthStart = integrationsSource.slice(integrationsSource.indexOf('async function startOAuth'), integrationsSource.indexOf('async function finishOAuth'));
assert.ok(oauthStart.indexOf("root.open('about:blank'") < oauthStart.indexOf('await root.crypto.subtle.digest'), 'Browser OAuth tab must be reserved before the first asynchronous PKCE operation.');
const integrationWindow = {
  crypto: { getRandomValues: a => a }, location: { search:'', origin:'https://example.test', pathname:'/LifeLink/' },
  localStorage: { getItem:()=>null }, sessionStorage: { getItem:()=>null }
};
vm.runInNewContext(fs.readFileSync('lifelink-integrations.js', 'utf8'), { window:integrationWindow, globalThis:integrationWindow, URL, URLSearchParams, TextEncoder, AbortSignal, console });
const api = integrationWindow.LifeLinkIntegrations;
assert.equal(api.validateConnector({name:'Example',baseUrl:'https://api.example.com/',authType:'none'}).ok,true);
assert.equal(api.validateConnector({name:'Bad',baseUrl:'http://api.example.com/',authType:'none'}).ok,false);
assert.equal(api.validateConnector({name:'Bad',baseUrl:'https://u:p@api.example.com/',authType:'none'}).ok,false);
assert.throws(()=>api.safeEndpoint({baseUrl:'https://api.example.com/'},'https://evil.example/x'),/relative API path/);
assert.throws(()=>api.safeEndpoint({baseUrl:'https://api.example.com/'},'//evil.example/x'),/relative API path/);
assert.equal(api.safeEndpoint({baseUrl:'https://api.example.com/v1/'},'tasks',{limit:5}).href,'https://api.example.com/v1/tasks?limit=5');
assert.deepEqual(JSON.parse(JSON.stringify(api.redact({title:'safe',access_token:'secret',nested:{api_key:'hidden'}},0))),{title:'safe',access_token:'[redacted]',nested:{api_key:'[redacted]'}});
const appSource = fs.readFileSync('index.html', 'utf8');
const idxContent = appSource;
const workerSource = fs.readFileSync('cloudflare-worker.js', 'utf8');
assert.ok(workerSource.includes('if (operation === "calendar.list")') && workerSource.includes('if (["calendar.create", "calendar.update"].includes(operation))') && workerSource.includes('if (operation === "calendar.delete")'), 'Google Calendar list, create, update and delete must share the validated Worker API.');
assert.equal((workerSource.match(/if \(\["calendar\.create", "calendar\.update"\]\.includes\(operation\)\)/g)||[]).length,1,'Only one Google Calendar create/update handler may be active.');
assert.ok(workerSource.includes('Event end must be after its start'), 'Google Calendar writes must validate event end/start ordering.');
assert.ok(workerSource.includes('const localId = typeof body.localId === "string"') && workerSource.includes('calendarEvent.id = "ll" + hex.slice(0, 40)'), 'Google Calendar event creation must use a stable user-scoped ID for safe retries.');
assert.ok(workerSource.includes('error.status = response.status') && workerSource.includes('error.status !== 409'), 'Google Calendar create retries must detect an existing event instead of creating duplicates.');
assert.equal((appSource.match(/requestGoogleService\('calendar\.create',\{localId:String\((?:event|local)\.id\),event:payload\}\)/g)||[]).length,2, 'Both normal save and manual Sync must use the same stable local event ID.');
assert.ok(workerSource.includes('new Date(Date.UTC(year, month - 1, day))'), 'Date-only Google Calendar dates must reject impossible days such as February 30.');
assert.ok(workerSource.includes('async function askMuse(messages, env)') && workerSource.includes('env.META_MODEL_API_KEY') && workerSource.includes('muse: askMuse'), 'Meta Muse must be supported as an optional API provider.');
assert.ok(workerSource.includes('model: env.META_MODEL_NAME || "muse-spark-1.3"'), 'Muse requests must use the current Spark model or a Worker override.');
assert.ok(workerSource.includes('const order = requested === "auto"') && workerSource.includes('? ["groq", "gemini", "openai", "anthropic"]'), 'Muse must never be auto-selected and incur spend without an explicit choice.');
assert.ok(workerSource.includes('model: env.OPENAI_MODEL || "gpt-6.3-astra"') && workerSource.includes('https://api.openai.com/v1/responses') && workerSource.includes('max_output_tokens: 2048') && workerSource.includes('model: env.ANTHROPIC_MODEL || "claude-sonnet-5-5"'), 'OpenAI and Claude model choices must be current and configurable by Worker secret.');
assert.ok(appSource.includes('<option value="muse" data-label="Meta Muse Spark">'), 'Muse must be selectable in the LifeLink AI panel.');
assert.ok(appSource.includes('.psm1,.psd1,.ps1xml,.bat,.cmd,.reg,.ahk,.vbs,.wsf') && appSource.includes('.csproj,.sln,.props,.targets'), 'The upload picker must accept PowerShell and project formats.');
assert.ok(appSource.includes('lpeSemanticStepToggle:()=>'), 'Native Page Engine must provide a working handler for semantic checklist checkboxes.');
assert.ok(pageSource.includes('lpe-intelligence-checklist-item'), 'Semantic suggestions must render as persisted checklist items once saved.');
const taskStatsStart = appSource.indexOf('function taskStatsHtml(){');
const taskStatsEnd = appSource.indexOf('function addTask(', taskStatsStart);
assert.ok(taskStatsStart >= 0 && taskStatsEnd > taskStatsStart, 'Home Task Outcomes renderer must remain testable.');
const taskStatsSource = appSource.slice(taskStatsStart, taskStatsEnd);
assert.ok(taskStatsSource.includes("taskOutcomeChart('daily')"), 'Home must show the daily task graph.');
assert.doesNotMatch(taskStatsSource, /taskOutcomeChart\('(weekly|monthly)'\)|task-period-selector|task-outcomes-tabs|Weekly|Monthly/, 'Home must not show weekly/monthly graphs or a period selector.');
assert.ok(taskStatsSource.includes('task-outcomes-disclosure'), 'Overall Task Outcomes metrics must be collapsed by default.');
assert.ok(taskStatsSource.includes('Overall stats · expand for today'), 'Collapsed Task Outcomes summary must focus on overall stats.');
assert.ok(appSource.includes('U.taskStatsExpanded&&window.LifeLinkBubbleEngine?window.LifeLinkBubbleEngine.suggestionsHtml()'), 'Collapsed recommendations must not be counted as ignored before the user can see them.');
assert.ok(appSource.includes("(U.taskStatsExpanded?' open':'')"), 'Task Outcomes expanded state must survive homepage rerenders.');
assert.ok(appSource.includes("disclosure.querySelector('#task-bubble-suggestions')") && appSource.includes('slot.innerHTML=window.LifeLinkBubbleEngine.suggestionsHtml()'), 'Recommendations must only be surfaced after the user opens Task Outcomes.');
assert.ok(appSource.includes('recentlyOpenedHtml()') && appSource.includes('recentopen:()=>openRecentItem(i)'), 'Home Recents must list and reopen recently used items.');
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
assert.ok(appSource.includes('File handling &amp; privacy') && appSource.includes('.psm1') && appSource.includes('.psd1'), 'PowerShell and privacy-aware local file processing must be exposed.');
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

const chartStart = appSource.indexOf('function taskOutcomeChart(period){');
const chartEnd = appSource.indexOf("document.addEventListener('change',event=>{", chartStart);
assert.ok(chartStart >= 0 && chartEnd > chartStart, 'Task outcome chart renderer must remain discoverable for regression tests.');
const chartSource = appSource.slice(chartStart, chartEnd);
assert.ok(taskStatsSource.includes("taskOutcomeChart('daily')") && !taskStatsSource.includes('task-period-selector'), 'Home Task Outcomes must show daily only with no period selector.');
assert.ok(appSource.includes('function animateTaskChart(from,svg)'), 'Weekly and monthly charts must use the shared JavaScript line animation.');
assert.ok(appSource.includes('taskChartAnimationFrameId=requestAnimationFrame(frame)'), 'The chart must animate each line through one cancellable animation frame loop.');
assert.ok(appSource.includes('cancelAnimationFrame(taskChartAnimationFrameId)'), 'Changing chart settings must cancel the previous animation before drawing a new one.');
assert.ok(appSource.includes('data-animation-duration'), 'The chart SVG must expose its validated animation duration.');
assert.ok(!appSource.includes('.task-chart-svg[data-point-count="7"] .task-chart-line,'), 'Weekly lines must not have their draw animation forcibly disabled.');
assert.ok(appSource.includes('data-display-offsets'), 'Coincident series must have independent display offsets so their colours remain visible.');
assert.ok(appSource.includes('data-task-chart-color='), 'Each chart series must expose its own colour control.');
assert.ok(appSource.includes('taskChartOverlapOffsets('), 'The renderer must apply overlap separation without mutating source values.');
assert.ok(appSource.includes('case \'set_task_chart\':return setTaskChartPreferencesFromAI(a);'), 'LifeLink AI must be able to update chart preferences.');
assert.ok(appSource.includes('set_task_chart{period?'), 'The AI system prompt must document the Task Outcomes chart operation.');

// Exercise the chart preference/overlap helpers and the actual weekly SVG renderer.
const chartHelpersStart = appSource.indexOf('const TASK_CHART_SERIES=[');
const chartHelpersEnd = appSource.indexOf('function taskChartSnapshot(svg){', chartHelpersStart);
assert.ok(chartHelpersStart >= 0 && chartHelpersEnd > chartHelpersStart, 'Chart preference helpers must remain extractable for regression tests.');
const chartHelpersSource = appSource.slice(chartHelpersStart, chartHelpersEnd);
const chartRuntime = vm.runInNewContext('(()=>{' + chartHelpersSource + '\n' + chartSource + '\nreturn {preferences:taskChartPreferences,overlap:taskChartOverlapOffsets,setFromAI:setTaskChartPreferencesFromAI,render:taskOutcomeChart};})()', {
  S:{p:{wk:'Mon'},tasks:[],taskHistory:[],calendarActivityOutcomes:[]},
  U:{taskPeriod:'weekly'},
  taskChartPendingSnapshot:null,
  taskChartRenderSequence:0,
  requestAnimationFrame:()=>1,
  document:{querySelector:()=>null},
  taskOutcomeDataset:()=>[],
  ymd:d=>d.getFullYear()+'-'+String(d.getMonth()+1).padStart(2,'0')+'-'+String(d.getDate()).padStart(2,'0'),
  isDate:d=>/^\\d{4}-\\d{2}-\\d{2}$/.test(String(d)),
  recoveryModeIsActive:()=>false,
  esc:v=>String(v),
  save:()=>{}
});
const overlap = chartRuntime.overlap([
  {key:'completed',values:[0,2,5]},
  {key:'dismissed',values:[0,2,4]},
  {key:'overdue',values:[0,3,5]}
],3,'separate');
assert.deepEqual(Array.from(overlap.completed),[-6,-3,-3], 'coincident markers should be separated horizontally with deterministic offsets');
assert.deepEqual(Array.from(overlap.dismissed),[0,3,0], 'middle coincident marker should remain centred when it has no overlap');
assert.deepEqual(Array.from(overlap.overdue),[6,0,3], 'last coincident marker should remain independently visible');
const weeklyHtml=chartRuntime.render('weekly');
assert.ok(weeklyHtml.includes('data-point-count="7"'), 'internal weekly renderer regression must remain stable');
assert.equal((weeklyHtml.match(/class="task-chart-line /g)||[]).length,4, 'weekly chart must render all four visible lines by default');
assert.ok(weeklyHtml.includes('data-display-offsets="'), 'weekly chart must serialize horizontal marker offsets without altering plotted y-values');
const aiResult=chartRuntime.setFromAI({period:'weekly',series:{completed:true,dismissed:false,overdue:true,notCompleted:false},colors:{completed:'#123456',overdue:'#abcdef'},animation:false,overlap:'natural'});
assert.ok(aiResult && aiResult.includes('Updated Task Outcomes chart'), 'AI chart preference operation must apply valid settings');
const savedChart=chartRuntime.preferences();
assert.equal(savedChart.period,'weekly');
assert.equal(savedChart.series.dismissed,false);
assert.equal(savedChart.colors.completed,'#123456');
assert.equal(savedChart.colors.overdue,'#abcdef');
assert.equal(savedChart.animation,false);
assert.equal(savedChart.overlap,'natural');
const styledWeeklyHtml=chartRuntime.render('weekly');
assert.equal((styledWeeklyHtml.match(/class="task-chart-line /g)||[]).length,2,'saved series visibility must affect the rendered weekly graph');
assert.ok(styledWeeklyHtml.includes('stroke="#123456"') && styledWeeklyHtml.includes('stroke="#abcdef"'),'saved AI colour choices must be used by the matching SVG series');
assert.ok(styledWeeklyHtml.includes('no-animation'),'saved animation-off preference must disable chart animation');
assert.match(chartRuntime.setFromAI({colors:{completed:'red'}}),/six-digit hex color/i,'AI must reject unsafe/non-hex colour strings');
assert.match(chartRuntime.setFromAI({series:[]}),/at least one chart series/i,'AI must not hide every series');
assert.ok(appSource.includes('id="lifelink-disclosure-stability-v1"'), 'Stable disclosure overrides must be present.');
assert.ok(appSource.includes('block-size:auto!important;') && appSource.includes('transition:none!important;'), 'Native details-content interpolation must not collapse dropdowns during toggles.');
assert.ok(appSource.includes("details[open]>summary::before{content:'−'!important}"), 'Disclosure plus icons must switch to a minus when expanded.');

const bubbleSource = fs.readFileSync('lifelink-bubble-engine.js', 'utf8');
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
assert.ok(idxContent.includes('bubbleSuggestionAccept'),'Bubble resource suggestions must be reviewable from the UI');

console.log('LifeLink deferred-feature tests passed.');
