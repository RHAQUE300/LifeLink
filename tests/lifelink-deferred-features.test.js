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
assert.ok(appSource.includes('lpeSemanticStepToggle:()=>'), 'Native Page Engine must provide a working handler for semantic checklist checkboxes.');
assert.ok(pageSource.includes('lpe-intelligence-checklist-item'), 'Semantic suggestions must render as persisted checklist items once saved.');
const chartStart = appSource.indexOf('function taskOutcomeChart(period){');
const chartEnd = appSource.indexOf('function taskCalendarActivitiesHtml(){', chartStart);
assert.ok(chartStart >= 0 && chartEnd > chartStart, 'Task outcome chart renderer must remain discoverable for regression tests.');
const chartSource = appSource.slice(chartStart, chartEnd);
const chartContext = {
  S: { p: { wk: 'Mon' } },
  Date,
  taskOutcomeDataset: () => [],
  ymd: value => value.toISOString().slice(0, 10),
  isDate: value => /^\\d{4}-\\d{2}-\\d{2}$/.test(value),
  recoveryModeIsActive: () => false,
  esc: value => String(value)
};
vm.runInNewContext(chartSource + '\\nglobalThis.__taskOutcomeChart = taskOutcomeChart;', chartContext);
const weeklyChart = chartContext.__taskOutcomeChart('weekly');
assert.match(weeklyChart, /data-point-count="7"/, 'Weekly analytics must render all seven buckets.');
assert.equal((weeklyChart.match(/<path class="task-chart-line/g) || []).length, 4, 'Weekly analytics must render all four outcome series.');
assert.ok(appSource.includes('.task-chart-svg[data-point-count="7"] .task-chart-line'), 'Seven-point weekly lines must not remain hidden behind the long monthly draw offset.');
assert.ok(appSource.includes('id="lifelink-disclosure-stability-v1"'), 'Stable disclosure overrides must be present.');
assert.ok(appSource.includes('block-size:auto!important;') && appSource.includes('transition:none!important;'), 'Native details-content interpolation must not collapse dropdowns during toggles.');
assert.ok(appSource.includes("details[open]>summary::before{content:'−'!important}"), 'Disclosure plus icons must switch to a minus when expanded.');
console.log('LifeLink deferred-feature tests passed.');
