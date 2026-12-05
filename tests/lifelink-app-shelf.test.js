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
console.log('LifeLink app shelf separation tests passed.');
