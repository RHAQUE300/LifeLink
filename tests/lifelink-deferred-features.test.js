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
assert.ok(appSource.includes('lpeSemanticStepToggle:()=>'), 'Native Page Engine must provide a working handler for semantic checklist checkboxes.');
assert.ok(pageSource.includes('lpe-intelligence-checklist-item'), 'Semantic suggestions must render as persisted checklist items once saved.');
const chartStart = appSource.indexOf('function taskOutcomeChart(period){');
const chartEnd = appSource.indexOf('function taskCalendarActivitiesHtml(){', chartStart);
assert.ok(chartStart >= 0 && chartEnd > chartStart, 'Task outcome chart renderer must remain discoverable for regression tests.');
const chartSource = appSource.slice(chartStart, chartEnd);
assert.ok(appSource.includes('.task-chart-svg[data-point-count="7"] .task-chart-line'), 'Seven-point weekly lines must not remain hidden behind the long monthly draw offset.');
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
assert.ok(idxContent.includes('Launch web version ↗'),'desktop tiles must expose the web launch action when Desktop is primary');
assert.ok(idxContent.includes('lifeLinkDesktopHostReady&&hasExactDesktop'),'a matching installed app should default to Desktop in the desktop runtime');
assert.ok(idxContent.includes('bubbleSuggestionAccept'),'Bubble resource suggestions must be reviewable from the UI');

console.log('LifeLink deferred-feature tests passed.');
