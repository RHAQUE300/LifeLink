'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const { create } = require('../lifelink-ui-state.js');

class FakeElement {
  static templates = new Map();
  constructor(tag, id = '') {
    this.tagName = tag.toUpperCase();
    this.id = id;
    this.type = '';
    this.name = '';
    this.value = '';
    this.checked = false;
    this.open = false;
    this.multiple = false;
    this.selectedOptions = [];
    this.options = [];
    this.scrollTop = 0;
    this.scrollHeight = 0;
    this.clientHeight = 0;
    this.parentElement = null;
    this.children = [];
    this.attributes = new Map();
    this.classes = new Set();
    this.classList = {
      contains: name => this.classes.has(name),
      add: name => this.classes.add(name),
      remove: name => this.classes.delete(name)
    };
  }
  appendChild(child) { child.parentElement = this; this.children.push(child); return child; }
  querySelectorAll() {
    const found = [];
    const visit = node => node.children.forEach(child => { found.push(child); visit(child); });
    visit(this);
    return found;
  }
  contains(target) { return this === target || this.children.some(child => child.contains(target)); }
  hasAttribute(name) { return this.attributes.has(name); }
  getAttribute(name) { return this.attributes.has(name) ? this.attributes.get(name) : null; }
  setAttribute(name, value) { this.attributes.set(name, String(value)); }
  closest() { return null; }
  replaceChildren(...nodes) {
    this.children.forEach(child => { child.parentElement = null; });
    this.children = [];
    nodes.forEach(node => this.appendChild(node));
  }
  get innerHTML() { return this._html || ''; }
  set innerHTML(value) {
    this._html = String(value);
    this.children.forEach(child => { child.parentElement = null; });
    this.children = [];
    (FakeElement.templates.get(this._html) || []).forEach(node => this.appendChild(node));
  }
}
function makePanel() {
  const panel = new FakeElement('div', 'connector-panel');
  const details = panel.appendChild(new FakeElement('details', 'account-details'));
  const input = panel.appendChild(new FakeElement('input', 'account-label'));
  input.type = 'text'; input.name = 'accountLabel';
  const secret = panel.appendChild(new FakeElement('input', 'account-secret'));
  secret.type = 'password'; secret.name = 'apiKey';
  return { panel, details, input, secret };
}
function makeMain() {
  const main = new FakeElement('main');
  main.innerHTML = 'page';
  return main;
}
const storageMap = new Map();
const storage = {
  getItem(key) { return storageMap.has(key) ? storageMap.get(key) : null; },
  setItem(key, value) { storageMap.set(key, String(value)); }
};
const main = makeMain();
const body = new FakeElement('body');
body.appendChild(main);
const document = {
  body,
  querySelector(selector) { return selector === 'main' ? main : null; },
  addEventListener() {}
};
const host = {
  Element: FakeElement, document, localStorage: storage,
  location: { hash: '#/apps' }, scrollY: 73,
  addEventListener() {}, scrollTo(x, y) { this.scrollY = y; }
};
const first = makePanel();
FakeElement.templates.set('page', [first.panel]);
const ui = create({ window: host, document, storage, getAccount: () => 'rayyan@example.com' });
ui.afterRender('apps');
first.details.open = true;
first.details.classList.add('is-collapsed');
first.details.setAttribute('aria-expanded', 'true');
first.input.value = 'Unsaved connector label';
first.secret.value = 'must never be persisted';
ui.capture('apps');

const second = makePanel();
FakeElement.templates.set('full-refresh', [second.panel]);
main.innerHTML = 'full-refresh';
ui.afterRender('apps');
assert.equal(second.details.open, true, 'expanded browser/account sections survive a full page render');
assert.equal(second.details.classList.contains('is-collapsed'), true, 'collapsed/expanded visual state survives');
assert.equal(second.details.getAttribute('aria-expanded'), 'true', 'ARIA disclosure state survives');
assert.equal(second.input.value, 'Unsaved connector label', 'unfinished text fields survive a full page render');
assert.equal(second.secret.value, '', 'password and API-secret fields are never restored');

const third = makePanel();
FakeElement.templates.set('partial-refresh', [third.details, third.input, third.secret]);
second.panel.innerHTML = 'partial-refresh';
assert.equal(third.details.open, true, 'component-level innerHTML refreshes preserve disclosure state');
assert.equal(third.input.value, 'Unsaved connector label', 'component-level refreshes preserve unfinished forms');
assert.equal(third.secret.value, '', 'component refreshes do not restore secrets');

const fourth = makePanel();
FakeElement.templates.set('chained-refresh', [fourth.details, fourth.input, fourth.secret]);
third.panel.replaceChildren();
third.panel.innerHTML = 'chained-refresh';
assert.equal(fourth.details.open, true, 'replaceChildren followed by innerHTML retains the original snapshot');
assert.equal(fourth.input.value, 'Unsaved connector label', 'chained DOM rebuilds retain form drafts');

const routeKey = [...storageMap.keys()].find(key => key.includes('rayyan%40example.com') && key.endsWith(':apps'));
assert.ok(routeKey, 'UI state is stored per signed-in account and route');

const html = fs.readFileSync('index.html', 'utf8');
assert.ok(html.includes('<script src="./lifelink-ui-state.js"></script>'));
assert.ok(html.includes('LifeLinkUIState?.beforeRender()'));
assert.ok(html.includes("LifeLinkUIState?.afterRender('auth')"));
assert.ok(html.includes('LifeLinkUIState?.afterRender(rt)'));
assert.ok(html.indexOf('const U={q:') < html.indexOf('try{loadUserSession();}'),
  'U must be initialized before session restoration reads it');
assert.ok(html.includes('lifeLinkRememberOAuthReturnRoute'));
assert.ok(html.includes('lifeLinkRestoreOAuthReturnRoute'));
assert.ok(!html.includes("render();if(location.hash==='#/settings')refreshMicrosoftConnectionStatus();scrollTo(0,0);"),
  'route changes must not unconditionally discard restored scroll position');

const worker = fs.readFileSync('service-worker.js', 'utf8');
assert.ok(worker.includes('lifelink-ui-state.js'));
assert.ok(worker.includes('v14-global-ui-state'));
console.log('LifeLink global UI-state persistence regressions passed.');
