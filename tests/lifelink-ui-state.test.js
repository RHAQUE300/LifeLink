'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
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
  focus() { if (this.ownerDocument) this.ownerDocument.activeElement = this; }
  replaceChild(newChild, oldChild) {
    const index = this.children.indexOf(oldChild);
    if (index < 0) throw new Error('NotFoundError');
    oldChild.parentElement = null; newChild.parentElement = this;
    this.children.splice(index, 1, newChild); return oldChild;
  }
  replaceChildren(...nodes) {
    this.children.forEach(child => { child.parentElement = null; });
    this.children = [];
    nodes.forEach(node => this.appendChild(node));
  }
  replaceWith(node) {
    const parent = this.parentElement; if (!parent) return;
    const index = parent.children.indexOf(this);
    this.parentElement = null; node.parentElement = parent;
    parent.children.splice(index, 1, node);
  }
  remove() {
    const parent = this.parentElement; if (!parent) return;
    const index = parent.children.indexOf(this);
    if (index >= 0) parent.children.splice(index, 1);
    this.parentElement = null;
  }
  insertAdjacentElement(position, node) {
    const before = String(position).toLowerCase();
    const parent = before === 'afterbegin' || before === 'beforeend' ? this : this.parentElement;
    if (!parent) return null;
    const index = before === 'afterbegin' ? 0 : before === 'beforeend' ? parent.children.length :
      before === 'beforebegin' ? parent.children.indexOf(this) : parent.children.indexOf(this) + 1;
    node.parentElement = parent; parent.children.splice(index, 0, node); return node;
  }
  insertAdjacentHTML(position, html) {
    const nodes = FakeElement.templates.get(String(html)) || [];
    nodes.forEach(node => this.insertAdjacentElement(position, node));
  }
  get innerHTML() { return this._html || ''; }
  set innerHTML(value) {
    this._html = String(value);
    this.children.forEach(child => { child.parentElement = null; });
    this.children = [];
    (FakeElement.templates.get(this._html) || []).forEach(node => this.appendChild(node));
  }
}
Object.defineProperty(FakeElement.prototype, 'outerHTML', {
  configurable: true,
  get() { return this._outerHTML || ''; },
  set(value) {
    const parent = this.parentElement; if (!parent) return;
    const index = parent.children.indexOf(this);
    const nodes = FakeElement.templates.get(String(value)) || [];
    this.parentElement = null;
    nodes.forEach(node => { node.parentElement = parent; });
    parent.children.splice(index, 1, ...nodes);
  }
});
function makePanel() {
  const panel = new FakeElement('div', 'connector-panel');
  const details = panel.appendChild(new FakeElement('details', 'account-details'));
  const input = panel.appendChild(new FakeElement('input', 'account-label'));
  input.type = 'text'; input.name = 'accountLabel';
  const secret = panel.appendChild(new FakeElement('input', 'account-secret'));
  secret.type = 'password'; secret.name = 'apiKey';
  const markedSecret = panel.appendChild(new FakeElement('input', 'provider-private-field'));
  markedSecret.type = 'text'; markedSecret.value = 'sensitive-value';
  markedSecret.setAttribute('data-sensitive', '');
  const authRedirect = panel.appendChild(new FakeElement('input', 'oauth-redirect'));
  authRedirect.type = 'url'; authRedirect.setAttribute('placeholder', 'Paste the full redirect URL after sign-in');
  const vaultPassphrase = panel.appendChild(new FakeElement('input', 'vault-passphrase'));
  vaultPassphrase.type = 'text'; vaultPassphrase.setAttribute('placeholder', 'Vault passphrase');
  const verificationCode = panel.appendChild(new FakeElement('input', 'verification-code'));
  verificationCode.type = 'text'; verificationCode.name = 'verificationCode';
  return { panel, details, input, secret, markedSecret, authRedirect, vaultPassphrase, verificationCode };
}
const storageMap = new Map();
const storage = {
  getItem(key) { return storageMap.has(key) ? storageMap.get(key) : null; },
  setItem(key, value) { storageMap.set(key, String(value)); }
};
const listeners = new Map();
const main = new FakeElement('main');
const first = makePanel();
FakeElement.templates.set('page-a', [first.panel]);
main.innerHTML = 'page-a';
const body = new FakeElement('body');
body.appendChild(main);
const modal = new FakeElement('div', 'modal-card');
body.appendChild(modal);
const island = new FakeElement('div', 'island-body');
body.appendChild(island);
const aiMain = new FakeElement('section', 'af-main');
body.appendChild(aiMain);
const nativePreview = new FakeElement('div', 'lpe-native-view');
body.appendChild(nativePreview);
const document = {
  body, activeElement: null,
  querySelector(selector) { return selector === 'main' ? main : selector === '#modal-card' ? modal : selector === '#island-body' ? island : selector === '#af-main' ? aiMain : selector === '#lpe-native-view' ? nativePreview : null; },
  addEventListener(type, fn) { if (!listeners.has(type)) listeners.set(type, []); listeners.get(type).push(fn); },
  dispatchEvent(event) { (listeners.get(event.type) || []).forEach(fn => fn(event)); }
};
const host = {
  Element: FakeElement, document, localStorage: storage,
  location: { hash: '#/apps' }, scrollY: 73,
  addEventListener() {}, scrollTo(x, y) { this.scrollY = y; }
};
let account = 'alpha@example.com';
const ui = create({ window: host, document, storage, getAccount: () => account });
ui.afterRender('apps');
first.details.open = true;
first.details.classList.add('is-collapsed');
first.details.setAttribute('aria-expanded', 'true');
first.input.value = 'Unsaved connector label';
document.dispatchEvent({ type: 'input', target: first.input });
first.authRedirect.value = 'https://example.test/callback?code=authorization-code-value&state=oauth-state-value';
document.dispatchEvent({ type: 'input', target: first.authRedirect });
first.vaultPassphrase.value = 'private-vault-passphrase';
document.dispatchEvent({ type: 'input', target: first.vaultPassphrase });
first.verificationCode.value = 'one-time-value-654321';
document.dispatchEvent({ type: 'input', target: first.verificationCode });
first.secret.value = 'must never be persisted';
first.markedSecret.value = 'must not be persisted either';
const oauthRedirect = first.panel.appendChild(new FakeElement('input', 'oauth-redirect'));
oauthRedirect.type = 'text'; oauthRedirect.value = 'https://example.test/callback?code=private-auth-code&state=private-state';
const bearerInput = first.panel.appendChild(new FakeElement('input', 'authorization-header'));
bearerInput.type = 'text'; bearerInput.value = 'Bearer private-access-token';
document.dispatchEvent({ type: 'input', target: oauthRedirect });
document.dispatchEvent({ type: 'input', target: bearerInput });
ui.capture('apps');

const accountAStorageKey = [...storageMap.keys()][0];
assert.ok(accountAStorageKey && accountAStorageKey.startsWith('lifelink.ui-state.v2:'));
assert.ok(!accountAStorageKey.includes('alpha%40example.com'), 'storage keys must not expose account email addresses');
const stored = [...storageMap.values()].join('\\n');
assert.ok(!stored.includes('must never be persisted'));
assert.ok(!stored.includes('must not be persisted either'));
assert.ok(!stored.includes('sensitive-value'));
assert.ok(!stored.includes('authorization-code-value'), 'OAuth redirect codes must never be persisted');
assert.ok(!stored.includes('oauth-state-value'), 'OAuth state values must never be persisted');
assert.ok(!stored.includes('private-vault-passphrase'), 'vault passphrases must never be persisted');
assert.ok(!stored.includes('one-time-value-654321'), 'verification codes must never be persisted');
assert.ok(!stored.includes('private-auth-code') && !stored.includes('private-state'));
assert.ok(!stored.includes('private-access-token'));

const second = makePanel();
FakeElement.templates.set('full-refresh', [second.panel]);
main.innerHTML = 'full-refresh';
ui.afterRender('apps');
assert.equal(second.details.open, true, 'expanded sections survive a full page render');
assert.equal(second.details.classList.contains('is-collapsed'), true, 'expanded/collapsed visual state survives');
assert.equal(second.details.getAttribute('aria-expanded'), 'true', 'ARIA disclosure state survives');
assert.equal(second.input.value, 'Unsaved connector label', 'unfinished user-edited fields survive a full page render');
assert.equal(second.secret.value, '', 'password and API-secret fields are never restored');
assert.equal(second.markedSecret.value, 'sensitive-value', 'data-sensitive fields are not overwritten');
assert.equal(second.authRedirect.value, '', 'OAuth redirect URLs are never restored into the UI');
assert.equal(second.vaultPassphrase.value, '', 'vault passphrases are never restored into the UI');
assert.equal(second.verificationCode.value, '', 'verification codes are never restored into the UI');

const third = makePanel();
FakeElement.templates.set('partial-refresh', [third.details, third.input, third.secret, third.markedSecret]);
second.panel.innerHTML = 'partial-refresh';
assert.equal(third.details.open, true, 'component-level innerHTML refreshes preserve disclosure state');
assert.equal(third.input.value, 'Unsaved connector label', 'component refreshes preserve unfinished forms');
assert.equal(third.secret.value, '', 'component refreshes do not restore secrets');

const fourth = makePanel();
FakeElement.templates.set('chained-refresh', [fourth.details, fourth.input, fourth.secret, fourth.markedSecret]);
second.panel.replaceChildren();
second.panel.innerHTML = 'chained-refresh';
assert.equal(fourth.details.open, true, 'replaceChildren followed by innerHTML retains the original snapshot');
assert.equal(fourth.input.value, 'Unsaved connector label', 'chained DOM rebuilds retain form drafts');

// Modal forms are outside <main> but must survive component-level dialog refreshes.
const modalInput = new FakeElement('input', 'modal-draft');
modalInput.type = 'text'; modalInput.name = 'modalDraft';
const modalReplacement = new FakeElement('input', 'modal-draft');
modalReplacement.type = 'text'; modalReplacement.name = 'modalDraft';
FakeElement.templates.set('modal-page', [modalInput]);
FakeElement.templates.set('modal-refresh', [modalReplacement]);
modal.innerHTML = 'modal-page';
modalInput.value = 'Unsaved modal form value';
document.dispatchEvent({ type: 'input', target: modalInput });
modal.innerHTML = 'modal-refresh';
assert.equal(modalReplacement.value, 'Unsaved modal form value',
  'modal form drafts survive nested dialog innerHTML refreshes');

// Side-island service views are also outside <main> and must retain active drafts.
const islandInput = new FakeElement('input', 'island-draft');
islandInput.type = 'text'; islandInput.name = 'islandDraft';
const islandReplacement = new FakeElement('input', 'island-draft');
islandReplacement.type = 'text'; islandReplacement.name = 'islandDraft';
FakeElement.templates.set('island-page', [islandInput]);
FakeElement.templates.set('island-refresh', [islandReplacement]);
island.innerHTML = 'island-page';
islandInput.value = 'Unsaved service-island draft';
document.dispatchEvent({ type: 'input', target: islandInput });
island.innerHTML = 'island-refresh';
assert.equal(islandReplacement.value, 'Unsaved service-island draft',
  'Google service-island drafts survive background content refreshes');

// The full AI composer and native browser preview are separate overlays.
const aiInput = new FakeElement('textarea', 'ai-composer-draft');
const aiReplacement = new FakeElement('textarea', 'ai-composer-draft');
FakeElement.templates.set('ai-composer', [aiInput]);
FakeElement.templates.set('ai-refresh', [aiReplacement]);
aiMain.innerHTML = 'ai-composer';
aiInput.value = 'Unsaved AI prompt draft';
document.dispatchEvent({ type: 'input', target: aiInput });
aiMain.innerHTML = 'ai-refresh';
assert.equal(aiReplacement.value, 'Unsaved AI prompt draft',
  'AI composer drafts survive background message refreshes');

const previewInput = new FakeElement('input', 'preview-checklist');
const previewReplacement = new FakeElement('input', 'preview-checklist');
previewInput.type = previewReplacement.type = 'checkbox';
FakeElement.templates.set('preview-page', [previewInput]);
FakeElement.templates.set('preview-refresh', [previewReplacement]);
nativePreview.innerHTML = 'preview-page';
previewInput.checked = true;
document.dispatchEvent({ type: 'change', target: previewInput });
nativePreview.innerHTML = 'preview-refresh';
assert.equal(previewReplacement.checked, true,
  'native browser preview checklist state survives component refreshes');

// Repeated field names in separate cards must not collide during restoration.
function duplicateFieldLayout(prefix){
  const root = new FakeElement('section', prefix + '-root');
  const left = root.appendChild(new FakeElement('div', prefix + '-left'));
  const right = root.appendChild(new FakeElement('div', prefix + '-right'));
  const firstField = left.appendChild(new FakeElement('input'));
  firstField.type = 'text'; firstField.name = 'sharedLabel';
  const secondField = right.appendChild(new FakeElement('input'));
  secondField.type = 'text'; secondField.name = 'sharedLabel';
  return { root, firstField, secondField };
}
const duplicateFirst = duplicateFieldLayout('first');
ui.beforeRender();
ui.afterRender('duplicate-test');
FakeElement.templates.set('duplicate-page', [duplicateFirst.root]);
main.innerHTML = 'duplicate-page';
ui.afterRender('duplicate-test');
duplicateFirst.firstField.value = 'Left card draft';
duplicateFirst.secondField.value = 'Right card draft';
document.dispatchEvent({ type: 'input', target: duplicateFirst.firstField });
document.dispatchEvent({ type: 'input', target: duplicateFirst.secondField });
ui.capture('duplicate-test');
const duplicateSecond = duplicateFieldLayout('second');
FakeElement.templates.set('duplicate-refresh', [duplicateSecond.root]);
main.innerHTML = 'duplicate-refresh';
ui.afterRender('duplicate-test');
assert.equal(duplicateSecond.firstField.value, 'Left card draft');
assert.equal(duplicateSecond.secondField.value, 'Right card draft',
  'identically named fields in different cards restore independently');
ui.beforeRender();
ui.afterRender('apps');

// A programmatic default that the user has not edited must not be overwritten by stale storage.
const clean = new FakeElement('input', 'clean-default');
clean.type = 'text'; clean.value = 'fresh server value';
const cleanPanel = new FakeElement('div', 'clean-panel');
cleanPanel.appendChild(clean);
FakeElement.templates.set('clean-page', [cleanPanel]);
main.innerHTML = 'clean-page';
ui.afterRender('settings');
assert.equal(clean.value, 'fresh server value', 'clean programmatic defaults are not overwritten by stale drafts');

// Switching accounts must capture the outgoing account before reading the new account's snapshot.
ui.beforeRender();
account = 'beta@example.com';
const betaPanel = makePanel();
betaPanel.input.value = 'Beta default';
FakeElement.templates.set('beta-page', [betaPanel.panel]);
main.innerHTML = 'beta-page';
ui.afterRender('apps');
assert.equal(betaPanel.input.value, 'Beta default', 'one account never receives another account’s draft');
betaPanel.input.value = 'Beta draft';
document.dispatchEvent({ type: 'input', target: betaPanel.input });
ui.capture('apps');

ui.beforeRender();
account = 'alpha@example.com';
const alphaReturn = makePanel();
FakeElement.templates.set('alpha-return', [alphaReturn.panel]);
main.innerHTML = 'alpha-return';
ui.afterRender('apps');
assert.equal(alphaReturn.input.value, 'Unsaved connector label', 'switching back restores only the original account draft');

// A hidden tab is the reliable lifecycle checkpoint; it must flush the latest draft.
alphaReturn.input.value = 'Saved on visibility change';
document.dispatchEvent({ type: 'input', target: alphaReturn.input });
document.visibilityState = 'hidden';
document.dispatchEvent({ type: 'visibilitychange' });
const alphaSnapshot = ui.read('apps');
assert.ok(alphaSnapshot.fields.some(field => field.value === 'Saved on visibility change'),
  'visibilitychange persists the latest user-edited field');

// Storage denial/quota failure must not crash the app or discard the in-memory snapshot.
const unavailableStorage = { getItem() { throw new Error('Storage blocked'); }, setItem() { throw new Error('QuotaExceededError'); } };
const memoryUi = create({ window: host, document, storage: unavailableStorage, getAccount: () => 'memory-only@example.com' });
memoryUi.afterRender('apps');
alphaReturn.input.value = 'Memory fallback draft';
document.dispatchEvent({ type: 'input', target: alphaReturn.input });
assert.equal(memoryUi.capture('apps'), false, 'blocked storage reports a non-persistent write');
assert.ok(memoryUi.read('apps'), 'blocked storage still retains an in-memory snapshot');
memoryUi.destroy();

// Stored UI state is untrusted input: malformed records and injected attributes
// must be rejected rather than restored into live DOM elements.
const poisonedSnapshot = {
  version: 2, fields: [], disclosures: [],
  states: [{ key: 'id:account-label', attrs: { onclick: 'alert(1)' } }],
  scroll: [], scopeScrollTop: 0, windowScroll: 0
};
const poisonedStorage = { getItem() { return JSON.stringify(poisonedSnapshot); }, setItem() {} };
const poisonedUi = create({ window: host, document, storage: poisonedStorage, getAccount: () => 'poisoned@example.com' });
assert.equal(poisonedUi.read('apps'), null, 'unknown DOM attributes in persisted state are rejected');
assert.equal(poisonedUi.restore('apps'), false, 'rejected snapshots cannot mutate the workspace');
poisonedUi.destroy();
const malformedStorage = { getItem() { return JSON.stringify({ version: 2, fields: [], disclosures: {}, states: [], scroll: [] }); }, setItem() {} };
const malformedUi = create({ window: host, document, storage: malformedStorage, getAccount: () => 'malformed@example.com' });
assert.equal(malformedUi.read('apps'), null, 'malformed snapshot collections are rejected safely');
malformedUi.destroy();

const routeKey = [...storageMap.keys()].find(key => key.endsWith(':apps'));
assert.ok(routeKey, 'UI state is stored by account and route');
// The clean programmatic default above remains untouched; no stale draft is applied.

const html = fs.readFileSync('index.html', 'utf8');
assert.equal(html.includes('name="robots" content="noindex, follow">'), true,
  'the application shell retains its established noindex policy while the separate public landing page remains indexable');
assert.ok(html.includes('<script src="./lifelink-ui-state.js"></script>'));
assert.ok(html.includes('LifeLinkUIState?.beforeRender()'));
assert.ok(html.includes("LifeLinkUIState?.afterRender('auth')"));
assert.ok(html.includes('LifeLinkUIState?.afterRender(rt)'));
assert.ok(html.indexOf('const U={q:') < html.indexOf('try{loadUserSession();}'),
  'U must be initialized before session restoration reads it');
assert.ok(html.includes('lifeLinkRememberOAuthReturnRoute'));
assert.ok(html.includes('lifeLinkRestoreOAuthReturnRoute'));
const routeRestoreStart = html.indexOf('function lifeLinkRestoreOAuthReturnRoute(){');
const routeRestoreEnd = html.indexOf('\n}', routeRestoreStart) + 2;
assert.ok(routeRestoreStart >= 0 && routeRestoreEnd > routeRestoreStart);
const routeStorage = new Map([['lifelink.oauth.returnRoute', '#/apps']]);
const routeLocation = { hash: '#/login', pathname: '/lifelink/', search: '?from=oauth' };
const routeHistory = { replaceState(_state, _title, url) { routeLocation.hash = url.slice(url.indexOf('#')); } };
const routeSession = {
  getItem(key) { return routeStorage.get(key) || null; },
  removeItem(key) { routeStorage.delete(key); }
};
const restoreOAuthRoute = vm.runInNewContext(
  '(' + html.slice(routeRestoreStart, routeRestoreEnd) + ')',
  { location: routeLocation, history: routeHistory, sessionStorage: routeSession, document: { title: 'LifeLink' }, console }
);
assert.equal(restoreOAuthRoute(), true);
assert.equal(routeLocation.hash, '#/apps', 'OAuth restores the original page even if the callback supplies a default #/login route');
assert.equal(routeStorage.has('lifelink.oauth.returnRoute'), false, 'OAuth return route is consumed after restoration');

const githubCallbackStart = html.indexOf('(async function handleOAuthCallback(){');
const githubCallbackEnd = html.indexOf('// ===== LifeLink interface language support =====', githubCallbackStart);
assert.ok(githubCallbackStart >= 0 && githubCallbackEnd > githubCallbackStart,
  'the GitHub OAuth callback must remain independently testable');
const githubCallbackSource = html.slice(githubCallbackStart, githubCallbackEnd);
assert.ok(githubCallbackSource.includes('lifeLinkFinishGitHubOAuthCallback()'),
  'GitHub OAuth must restore the page that initiated authorization');
assert.ok(githubCallbackSource.includes("lifeLinkGitHubOAuthCallbackActive=true"),
  'GitHub PKCE callbacks mark themselves active before clearing OAuth state');
assert.ok(githubCallbackSource.includes('lifeLinkFinishGitHubOAuthCallback()'),
  'GitHub callback success, failure and early exits clear the in-memory callback lock after route restoration');
assert.ok(html.includes('finally{lifeLinkGitHubOAuthCallbackActive=false}'), 'the in-memory callback lock is always cleared after route restoration');
assert.ok(!html.includes('lifelink.oauth.github_callback_active'), 'the callback lock does not persist across page reloads');
assert.ok(html.includes("function lifeLinkFinishGitHubOAuthCallback(){\n try{return lifeLinkRestoreOAuthReturnRoute()}"),
  'the GitHub callback finisher restores the saved route before clearing its in-memory callback lock');
assert.ok(githubCallbackSource.indexOf("lifeLinkGitHubOAuthCallbackActive=true") <
  githubCallbackSource.indexOf("sessionStorage.removeItem('lifelink.oauth_state')"),
  'the active callback marker is stored before OAuth state is consumed');
const bootAuthStart = html.indexOf('(async function bootAuth(){');
const bootAuthEnd = html.indexOf('finishLifeLinkStartup();', bootAuthStart);
const bootAuthSource = html.slice(bootAuthStart, bootAuthEnd);
assert.ok(bootAuthStart >= 0 && bootAuthEnd > bootAuthStart);
assert.ok(bootAuthSource.includes("if(!lifeLinkGitHubOAuthCallbackActive)lifeLinkRestoreOAuthReturnRoute()"),
  'bootAuth must not consume the saved route while the GitHub code exchange is active');

assert.ok(githubCallbackSource.includes("if(!returnedToSavedRoute)location.hash='#/apps'"),
  'GitHub OAuth falls back to Apps only when no saved route exists');

assert.ok(html.includes("if(!sessionStorage.getItem('lifelink.oauth_state'))lifeLinkRestoreOAuthReturnRoute()"),
  'Composio Google/Microsoft hand-offs restore the saved route on normal app startup');
assert.ok(githubCallbackSource.includes("}catch(err){\n    lifeLinkFinishGitHubOAuthCallback();\n    render();"),
  'a failed GitHub authorization returns to the page that initiated it');
assert.ok(!html.includes("render();if(location.hash==='#/settings')refreshMicrosoftConnectionStatus();scrollTo(0,0);"),
  'route changes must not unconditionally discard restored scroll position');

// Connector status polling must not replace a manager while the user is editing it.
const indexSource = fs.readFileSync('index.html', 'utf8');
const helperStart = indexSource.indexOf('function lifeLinkRefreshBlocked(node){');
const helperEnd = indexSource.indexOf('function renderGoogleManager()', helperStart);
assert.ok(helperStart >= 0 && helperEnd > helperStart, 'connector refresh guards exist');
const managerHelperSource = indexSource.slice(helperStart, helperEnd);
const pendingTimers = [];
const managerDocument = { activeElement: null };
const appRegionHandlers = new Map();
const makeAppRegion = () => ({
  hovered: false,
  contains(target) { return target === this; },
  matches(selector) { return selector === ':hover' && this.hovered; },
  addEventListener(type, callback) {
    if (!appRegionHandlers.has(this)) appRegionHandlers.set(this, new Map());
    const handlers = appRegionHandlers.get(this);
    if (!handlers.has(type)) handlers.set(type, []);
    handlers.get(type).push(callback);
  },
  dispatch(type) { (appRegionHandlers.get(this)?.get(type) || []).forEach(callback => callback({ type })); }
});
const appRegionNodes = new Map([['#al', makeAppRegion()], ['#app-tabs', makeAppRegion()], ['#app-tools', makeAppRegion()]]);
let appsRefreshCalls = 0;
const managerSandbox = {
  document: managerDocument,
  setTimeout: callback => pendingTimers.push(callback),
  clearTimeout() {},
  location: { hash: '#/apps' },
  $(selector) { return appRegionNodes.get(selector) || null; },
  al() { appsRefreshCalls++; }
};
const managerHelpers = vm.runInNewContext('(()=>{' + managerHelperSource +
  ';return {lifeLinkRefreshBlocked,lifeLinkBindRefreshTracking,lifeLinkFlushManagerMarkup,lifeLinkSetManagerMarkup,lifeLinkRefreshAppsWorkspace,lifeLinkFlushAppsWorkspace};})()', managerSandbox);
const eventHandlers = new Map();
const editingControl = {};
let hovered = false;
const managerNode = {
  innerHTML: 'original manager',
  contains(target) { return target === editingControl; },
  matches(selector) { return selector === ':hover' && hovered; },
  addEventListener(type, callback) {
    if (!eventHandlers.has(type)) eventHandlers.set(type, []);
    eventHandlers.get(type).push(callback);
  },
  dispatch(type) { (eventHandlers.get(type) || []).forEach(callback => callback({ type })); }
};
const flushTimers = () => { while (pendingTimers.length) pendingTimers.shift()(); };
managerDocument.activeElement = editingControl;
managerHelpers.lifeLinkSetManagerMarkup(managerNode, 'stale status');
managerHelpers.lifeLinkSetManagerMarkup(managerNode, 'latest status');
assert.equal(managerNode.innerHTML, 'original manager', 'background refreshes do not destroy the active form');
assert.equal(managerNode.__lifeLinkPendingMarkup, 'latest status', 'only the newest pending refresh is retained');
managerDocument.activeElement = {};
managerNode.dispatch('focusout');
flushTimers();
assert.equal(managerNode.innerHTML, 'latest status', 'latest status markup applies after the user leaves the form');
assert.equal(managerHelpers.lifeLinkRefreshBlocked(managerNode), false, 'a released pointer and focus leave the manager safe to refresh');

const hoveredAppRegion = appRegionNodes.get('#al');
hoveredAppRegion.hovered = true;
managerHelpers.lifeLinkRefreshAppsWorkspace();
assert.equal(appsRefreshCalls, 0, 'the Apps workspace is not rebuilt while its region is hovered');
hoveredAppRegion.hovered = false;
hoveredAppRegion.dispatch('pointerleave');
hoveredAppRegion.dispatch('focusout');
flushTimers();
assert.equal(appsRefreshCalls, 1, 'simultaneous pointer and focus release events cause only one Apps refresh');

const settingsTabRegion = appRegionNodes.get('#app-tabs');
settingsTabRegion.hovered = true;
managerHelpers.lifeLinkRefreshAppsWorkspace();
managerSandbox.location.hash = '#/settings';
settingsTabRegion.hovered = false;
settingsTabRegion.dispatch('pointerleave');
flushTimers();
assert.equal(appsRefreshCalls, 1, 'a deferred Apps refresh is discarded after leaving the Apps route');

hovered = true;
managerNode.dispatch('pointerenter');
managerHelpers.lifeLinkSetManagerMarkup(managerNode, 'hover stale status');
managerHelpers.lifeLinkSetManagerMarkup(managerNode, 'hover latest status');
assert.equal(managerNode.innerHTML, 'latest status', 'a pointer hovering over a button prevents background replacement before click');
assert.equal(managerNode.__lifeLinkPendingMarkup, 'hover latest status', 'hovered panels retain only the newest status refresh');
hovered = false;
managerNode.dispatch('pointerleave');
flushTimers();
assert.equal(managerNode.innerHTML, 'hover latest status', 'pending manager markup applies after the pointer leaves');
const googleRefreshStart = indexSource.indexOf('async function refreshGoogleConnectionStatus(){');
const googleRefreshEnd = indexSource.indexOf('async function startGoogleConnect(', googleRefreshStart);
assert.ok(googleRefreshStart >= 0 && googleRefreshEnd > googleRefreshStart);
const googleRefreshSource = indexSource.slice(googleRefreshStart, googleRefreshEnd);
assert.ok(googleRefreshSource.includes('const accountKey=String(currentEmail||\'\').toLowerCase();'),
  'Google status requests are scoped to the LifeLink account that initiated them');
assert.ok(googleRefreshSource.includes('googleStatusPromiseAccount===accountKey'),
  'Google status refreshes only share an in-flight request for the same LifeLink account');
assert.ok(googleRefreshSource.indexOf('renderGoogleManager();') < googleRefreshSource.indexOf("await googleApi('/api/google/composio/status')"),
  'Google displays its loading state before the status request completes');
assert.ok(googleRefreshSource.includes('String(currentEmail||\'\').toLowerCase()!==accountKey'),
  'Google responses from a previous account are discarded');
assert.ok(indexSource.includes('function lifeLinkResetConnectorStatusForAccount(nextEmail){'),
  'switching LifeLink accounts clears the cached Google and Microsoft connection status');
assert.ok(indexSource.includes('lifeLinkResetConnectorStatusForAccount(nextEmail);'),
  'both interactive sign-in and restored sessions reset connector state when the LifeLink identity changes');
assert.ok(indexSource.includes('lifeLinkResetConnectorStatusForAccount(null);'),
  'sign-out clears cached connector account details');
const earlyWorkspaceRecoveryStart = indexSource.indexOf('try{loadUserSession();}');
const earlyWorkspaceRecoveryEnd = indexSource.indexOf('// Composio connector hand-offs', earlyWorkspaceRecoveryStart);
assert.ok(earlyWorkspaceRecoveryStart >= 0 && earlyWorkspaceRecoveryEnd > earlyWorkspaceRecoveryStart);
assert.ok(!indexSource.slice(earlyWorkspaceRecoveryStart, earlyWorkspaceRecoveryEnd).includes('lifeLinkResetConnectorStatusForAccount'),
  'the early local-workspace recovery path must not access provider state before its declarations initialize');
assert.ok(indexSource.includes("googleConnectionStatus=null;googleConnectionError='';") &&
  indexSource.includes("microsoftConnectionStatus=null;microsoftConnectionLoading=false;microsoftConnectionError='';"),
  'the connector reset clears both provider status and stale loading/error state');


const microsoftRefreshStart = indexSource.indexOf('async function refreshMicrosoftConnectionStatus(){');
const microsoftRefreshEnd = indexSource.indexOf('async function startMicrosoftConnect(', microsoftRefreshStart);
assert.ok(microsoftRefreshStart >= 0 && microsoftRefreshEnd > microsoftRefreshStart);
const microsoftRefreshSource = indexSource.slice(microsoftRefreshStart, microsoftRefreshEnd);
assert.ok(microsoftRefreshSource.includes('if(microsoftStatusPromise&&microsoftStatusPromiseAccount===accountKey)return microsoftStatusPromise;'),
  'overlapping Microsoft status refreshes share one in-flight request per LifeLink account');
assert.ok(microsoftRefreshSource.indexOf('renderMicrosoftManager();') < microsoftRefreshSource.indexOf('await microsoftApi("/api/microsoft/status")'),
  'Microsoft displays its loading state before the status request completes');
assert.ok(microsoftRefreshSource.includes('String(currentEmail||\'\').toLowerCase()!==accountKey'),
  'Microsoft responses from a previous account are discarded');
assert.ok(microsoftRefreshSource.includes('if(microsoftStatusPromise===request){microsoftStatusPromise=null;microsoftStatusPromiseAccount=null}'),
  'the Microsoft refresh lock and account key release after the request settles');
assert.ok(indexSource.includes('lifeLinkSetManagerMarkup(settings,markup)'));
assert.ok(indexSource.includes('lifeLinkSetManagerMarkup(apps,markup)'));
assert.ok(indexSource.includes('lifeLinkRefreshAppsWorkspace()'));
assert.ok(indexSource.includes('function lifeLinkRefreshAppsWorkspace()'));
assert.ok(indexSource.includes('regions.some(lifeLinkRefreshBlocked)'),
  'the Apps shelf, tabs and tools defer refresh while focused or hovered');


assert.ok(html.includes('function lifeLinkSetManagerMarkup(node,markup)'),
  'Google and Microsoft account managers must share the active-control refresh guard');
assert.ok(html.includes('if(lifeLinkRefreshBlocked(node)){'),
  'background account refreshes must defer replacement while a user is focused in or hovering over the panel');
assert.ok(html.includes("if(location.hash.includes('/apps'))lifeLinkRefreshAppsWorkspace();"),
  'Google status polling must defer Apps workspace refresh while a control is focused or hovered');
assert.ok(html.includes('lifeLinkSetManagerMarkup(settings,markup)'));
assert.ok(html.includes('lifeLinkSetManagerMarkup(apps,markup)'));
assert.ok(html.includes('lifeLinkSetManagerMarkup(settings,markup);lifeLinkSetManagerMarkup(apps,markup)'));
assert.ok(html.includes("lifeLinkSetManagerMarkup($('#island-body'),googleServiceMarkup())"));
const uiModule = fs.readFileSync('lifelink-ui-state.js', 'utf8');
assert.ok(uiModule.includes('STATE_ATTRIBUTES.includes(n)'), 'only the recorded ARIA attributes may be restored');
assert.ok(uiModule.includes("const outerDescriptor=Object.getOwnPropertyDescriptor(proto,'outerHTML')"));
assert.ok(uiModule.includes("['replaceWith','insertAdjacentHTML','insertAdjacentElement','remove']"));
assert.ok(uiModule.includes('const replaceChild=proto.replaceChild'), 'replaceChild DOM mutations must preserve active UI state');
assert.ok(uiModule.includes("querySelectorAll('[role=\"dialog\"],dialog')"),
  'accessible dialogs must be included in nested replacement protection');
assert.ok(uiModule.includes("'#browser-modal'"));
assert.ok(uiModule.includes("'#af-main'"));
(async () => {
  const structuralBase = makePanel();
  FakeElement.templates.set('structural-base', [structuralBase.panel]);
  main.innerHTML = 'structural-base';
  ui.afterRender('apps');
  structuralBase.input.value = 'Structural replacement draft';
  document.dispatchEvent({ type: 'input', target: structuralBase.input });
  ui.capture('apps');

  const outerReplacement = makePanel();
  FakeElement.templates.set('structural-outer', [outerReplacement.panel]);
  structuralBase.panel.outerHTML = 'structural-outer';
  await Promise.resolve();
  assert.equal(outerReplacement.input.value, 'Structural replacement draft',
    'outerHTML replacement preserves drafts on direct children of main');

  const withReplacement = makePanel();
  outerReplacement.panel.replaceWith(withReplacement.panel);
  await Promise.resolve();
  assert.equal(withReplacement.input.value, 'Structural replacement draft',
    'replaceWith preserves drafts on direct children of main');

  FakeElement.templates.set('inserted-html', [new FakeElement('div', 'inserted-html-child')]);
  withReplacement.panel.insertAdjacentHTML('beforeend', 'inserted-html');
  await Promise.resolve();
  assert.equal(withReplacement.input.value, 'Structural replacement draft',
    'insertAdjacentHTML preserves existing component drafts');

  const replaceChildDraft = withReplacement.input;
  replaceChildDraft.value = 'replaceChild preserves this draft';
  document.dispatchEvent({ type: 'input', target: replaceChildDraft });
  const replacementInput = new FakeElement('input', 'account-label');
  replacementInput.type = 'text'; replacementInput.name = 'accountLabel';
  withReplacement.panel.replaceChild(replacementInput, replaceChildDraft);
  await Promise.resolve();
  assert.equal(replacementInput.value, 'replaceChild preserves this draft',
    'replaceChild preserves user-edited form drafts');

  const insertedElement = new FakeElement('div', 'inserted-element-child');
  withReplacement.panel.insertAdjacentElement('beforeend', insertedElement);
  await Promise.resolve();
  assert.equal(withReplacement.input.value, 'replaceChild preserves this draft',
    'insertAdjacentElement preserves the latest user-edited component draft');

  withReplacement.details.remove();
  await Promise.resolve();
  assert.equal(withReplacement.input.value, 'replaceChild preserves this draft',
    'removing a sibling does not reset the latest surviving component draft');
})().then(() => {
  console.log('LifeLink global UI-state persistence regressions passed.');
}).catch(error => {
  console.error(error);
  process.exitCode = 1;
});

const worker = fs.readFileSync('service-worker.js', 'utf8');
assert.ok(worker.includes('lifelink-ui-state.js'));
assert.ok(worker.includes('lifelink-resource-index.js'),
  'the offline shell must precache the shared Resource Index module.');
assert.ok(worker.includes('lifelink-resource-graph.js'),
  'the offline shell must precache the Resource Graph module.');
assert.ok(worker.includes('lifelink-microsoft-workspace.js'),
  'the offline shell must precache the Microsoft workspace module.');
assert.ok(worker.includes('lifelink-resource-graph.js'),
  'the offline shell must precache the shared Resource Graph module.');
assert.ok(worker.includes('lifelink-microsoft-workspace.js'),
  'the offline shell must precache the Microsoft workspace module.');
assert.ok(worker.includes('v49-adaptive-ai-governance'),
  'the shell cache version must advance when the AI governance module is added.');
assert.ok(worker.includes('lifelink-ai-governance.js'),
  'the offline shell must precache the AI governance module.');
assert.ok(worker.includes('lifelink-search-ui.js'),
  'the offline shell must precache the native Search UI module.');

