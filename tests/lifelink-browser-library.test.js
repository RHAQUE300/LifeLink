const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const html = fs.readFileSync('index.html', 'utf8');

function extractFunction(name, nextName) {
  const start = html.indexOf('function ' + name + '(');
  assert.notEqual(start, -1, name + ' must exist');
  const end = html.indexOf('function ' + nextName + '(', start + 1);
  assert.notEqual(end, -1, 'next function boundary for ' + name + ' must exist');
  return html.slice(start, end);
}

const canonicalSource = extractFunction('lifeLinkBrowserCanonicalSite', 'lifeLinkBrowserIsDuplicateSite');
const duplicateSource = extractFunction('lifeLinkBrowserIsDuplicateSite', 'lifeLinkBrowserNormaliseName');
const normaliseSource = extractFunction('lifeLinkBrowserNormaliseName', 'lifeLinkBrowserLibraryEntries');
const filterSource = extractFunction('lifeLinkUnaddedDeviceApps', 'addDeviceAppToShelf');
const context = vm.createContext({ URL, Date, Set, Array, String, Math });
vm.runInContext([canonicalSource, duplicateSource, normaliseSource, filterSource].join('\n'), context);

assert.equal(context.lifeLinkBrowserCanonicalSite('https://www.example.com/path?q=1'), 'example.com');
assert.equal(context.lifeLinkBrowserCanonicalSite('http://example.com/another-path'), 'example.com');
assert.equal(context.lifeLinkBrowserCanonicalSite('file:///C:/secret'), '');
assert.equal(context.lifeLinkBrowserCanonicalSite('javascript:alert(1)'), '');
assert.equal(context.lifeLinkBrowserCanonicalSite('https://user:pass@example.com'), '');

assert.equal(context.lifeLinkBrowserIsDuplicateSite('https://www.example.com/a', [
  'https://example.com/b', 'https://other.example/'
]), true, 'same host should be treated as one website across browser sources');
assert.equal(context.lifeLinkBrowserIsDuplicateSite('https://different.example/', [
  'https://example.com/'
]), false);
assert.equal(context.lifeLinkBrowserNormaliseName('Example Web App'), 'example');
assert.equal(context.lifeLinkBrowserNormaliseName('Example PWA'), 'example');

const installed = [
  { id:'edge', name:'Microsoft Edge' },
  { id:'notepad', name:'Notepad' },
  { id:'pwa-mail', name:'Mail PWA', isPwa:true },
  { id:'calculator', name:'Calculator' }
];
const deviceTiles = [{ id:'device:edge', localAppId:'edge' }];
const selectedIds = ['device:edge'];
assert.deepEqual(
  Array.from(context.lifeLinkUnaddedDeviceApps(installed, deviceTiles, selectedIds), app => app.id),
  ['calculator', 'notepad'],
  'On device should exclude PWAs and apps already added to My apps'
);

assert.match(html, /id="app-tab-mine">My apps/);
assert.match(html, /id="app-tab-discover">Discover/);
assert.match(html, /id="app-tab-browser">Browser/);
assert.match(html, /id="app-tab-device">On device/);
assert.match(html, /function lifeLinkBrowserRuntimeCard\(/);
assert.match(html, /function lifeLinkBrowserSiteCard\(/);
assert.match(html, /function lifeLinkBrowserSetRuntimeAssignment\(/);
assert.match(html, /function lifeLinkBrowserAddEntryToMyApps\(/);
assert.match(html, /\.ll-vault-dialog-form\{display:grid/);
assert.match(html, /data-ll-reveal/);
console.log('LifeLink browser library regression tests passed.');
