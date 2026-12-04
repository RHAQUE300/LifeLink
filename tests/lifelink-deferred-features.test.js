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
console.log('LifeLink deferred-feature tests passed.');
