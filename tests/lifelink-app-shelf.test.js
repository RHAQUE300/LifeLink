const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const html = fs.readFileSync('index.html', 'utf8');
const match = html.match(/function lifeLinkUnaddedDeviceApps\([\s\S]*?\n\}/);
assert.ok(match, 'the shared installed-app filter must exist');
const filter = vm.runInNewContext('(()=>{' + match[0] + ';return lifeLinkUnaddedDeviceApps})()');

const localApps = [
  { id:'edge', name:'Microsoft Edge' },
  { id:'notepad', name:'Notepad' },
  { id:'calculator', name:'Calculator' },
  { id:'paint', name:'Paint' }
];
const deviceTiles = [
  { id:'device:edge', localAppId:'edge' },
  { id:'device:calculator', localAppId:'calculator' },
  { id:'device:paint', localAppId:'paint' }
];
const selectedIds = ['device:edge', 'device:paint'];
const result = filter(localApps, deviceTiles, selectedIds);
assert.deepEqual(Array.from(result, app => app.id), ['calculator', 'notepad'],
  'On this device must show only apps not explicitly added to My Apps');
assert.deepEqual(Array.from(filter(localApps, deviceTiles, []), app => app.id),
  ['calculator', 'edge', 'notepad', 'paint'],
  'unselected device tiles must remain available to add');
assert.deepEqual(Array.from(filter([], deviceTiles, selectedIds), app => app.id), [],
  'an empty inventory should stay empty');

const disclosureStyleStart = html.indexOf('<style id="lifelink-unified-disclosure-plus-minus-v1">');
assert.ok(disclosureStyleStart >= 0, 'the shared plus/minus disclosure stylesheet must exist');
const disclosureStyleEnd = html.indexOf('</style>', disclosureStyleStart);
assert.ok(disclosureStyleEnd > disclosureStyleStart, 'the disclosure stylesheet must be closed');
const disclosureCss = html.slice(disclosureStyleStart, disclosureStyleEnd);
for (const selector of [
  '#al .ll-app-tile>summary::before',
  '#al .ll-browser-site-tile>summary::before',
  '.ll-browser-source-profile>summary::before',
  '.ll-browser-library-category>summary::before'
]) {
  assert.ok(disclosureCss.includes(selector), 'plus/minus indicator must cover ' + selector);
}
assert.ok(disclosureCss.includes("content:'+'!important"), 'closed disclosures must show a plus');
assert.ok(disclosureCss.includes("content:'−'!important"), 'open disclosures must show a minus');
assert.ok(disclosureCss.includes('summary::after{content:none!important;display:none!important}'),
  'the old rotating chevron must be hidden on the updated disclosure controls');
assert.ok(disclosureCss.includes('max-width:420px') && disclosureCss.includes('max-width:620px'),
  'the disclosure indicator layout must remain defined at mobile breakpoints');


const shelfFunctionStart = html.indexOf('function appShelfRecords(){');
const shelfFunctionEnd = html.indexOf('function lifeLinkBrowserCanonicalSite', shelfFunctionStart);
assert.ok(shelfFunctionStart >= 0 && shelfFunctionEnd > shelfFunctionStart,
  'the My apps shelf record function must exist');
const shelfFunctionSource = html.slice(shelfFunctionStart, shelfFunctionEnd);
assert.ok(shelfFunctionSource.includes(".sort((a,b)=>String(a.name||'').localeCompare(String(b.name||''),undefined,{sensitivity:'base',numeric:true}))"),
  'My apps records must be sorted alphabetically, case-insensitively, with natural number ordering');
const shelfMotionStart = html.indexOf('<style id="lifelink-app-shelf-motion-v1">');
assert.ok(shelfMotionStart >= 0, 'smooth app shelf disclosure motion styles must exist');
const shelfMotionEnd = html.indexOf('</style>', shelfMotionStart);
assert.ok(shelfMotionEnd > shelfMotionStart, 'the app shelf motion stylesheet must close');
const shelfMotionCss = html.slice(shelfMotionStart, shelfMotionEnd);
assert.ok(shelfMotionCss.includes('block-size 380ms cubic-bezier(.2,.8,.2,1)'),
  'app shelf expansion must use a smooth height transition');
assert.ok(shelfMotionCss.includes('opacity 240ms ease'),
  'app shelf expansion must fade smoothly');
assert.ok(shelfMotionCss.includes('prefers-reduced-motion:reduce'),
  'app shelf motion must respect reduced-motion preferences');

assert.ok(!html.includes('</style>\\n</head>'), 'the page must not render a stray literal \\n before the document body');
console.log('LifeLink app shelf separation tests passed.');
