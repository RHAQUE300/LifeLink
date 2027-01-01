'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const source = fs.readFileSync('service-worker.js', 'utf8');
const listeners = new Map();
const cacheStore = new Map();
let skippedWaiting = false;
let claimedClients = false;
let networkAvailable = true;

function cacheFor(name) {
  if (!cacheStore.has(name)) {
    const entries = new Map();
    cacheStore.set(name, {
      entries,
      async addAll(urls) {
        for (const url of urls) entries.set(String(url), new Response('cached:' + url, { status: 200 }));
      },
      async put(key, response) { entries.set(typeof key === 'string' ? key : key.url, response); },
      async match(key) { return entries.get(typeof key === 'string' ? key : key.url); }
    });
  }
  return cacheStore.get(name);
}
const caches = {
  async open(name) { return cacheFor(name); },
  async keys() { return [...cacheStore.keys()]; },
  async delete(name) { return cacheStore.delete(name); },
  async match(key) {
    for (const cache of cacheStore.values()) {
      const found = await cache.match(key);
      if (found) return found;
    }
    return undefined;
  }
};
const self = {
  location: { origin: 'https://example.test' },
  registration: { scope: 'https://example.test/lifelink/' },
  clients: {
    async claim() { claimedClients = true; },
    async matchAll() { return []; },
    async openWindow() {}
  },
  addEventListener(type, callback) { listeners.set(type, callback); },
  async skipWaiting() { skippedWaiting = true; }
};
const context = {
  self, caches, URL, Response,
  fetch: async request => {
    if (!networkAvailable) throw new Error('offline');
    return new Response('network:' + request.url, { status: 200 });
  },
  console
};
vm.runInNewContext(source, context, { filename: 'service-worker.js' });

async function dispatchLifecycle(type) {
  const waits = [];
  listeners.get(type)({ waitUntil(promise) { waits.push(Promise.resolve(promise)); } });
  await Promise.all(waits);
}
async function dispatchFetch(request) {
  let responsePromise = null;
  const waits = [];
  listeners.get('fetch')({
    request,
    respondWith(promise) { responsePromise = Promise.resolve(promise); },
    waitUntil(promise) { waits.push(Promise.resolve(promise)); }
  });
  return { responsePromise, waits };
}

(async () => {
  const unrelatedCache = cacheFor('unrelated-app-cache');
  unrelatedCache.entries.set('https://example.test/lifelink/lifelink-ui-state.js',
    new Response('foreign-cache-content', { status: 200 }));
  unrelatedCache.entries.set('https://example.test/lifelink/',
    new Response('foreign-navigation-content', { status: 200 }));
  await dispatchLifecycle('install');
  assert.equal(skippedWaiting, true, 'install activates the updated shell promptly');
  const shell = [...cacheStore.keys()].find(name => name.startsWith('lifelink-shell-'));
  assert.ok(shell, 'install creates a versioned shell cache');
  const cachedShell = cacheFor(shell);
  const coreUrls = [...cachedShell.entries.keys()];
  assert.ok(coreUrls.includes('https://example.test/lifelink/lifelink-ui-state.js'),
    'the UI-state module is part of the offline application shell');
  assert.ok(coreUrls.includes('https://example.test/lifelink/lifelink-ai-governance.js'),
    'the AI governance module is part of the offline application shell');
  assert.ok(coreUrls.includes('https://example.test/lifelink/lifelink-resource-index.js'),
    'the Resource Index module is part of the offline application shell');
  assert.ok(coreUrls.includes('https://example.test/lifelink/lifelink-resource-graph.js'),
    'the Resource Graph module is part of the offline application shell');
  assert.ok(coreUrls.includes('https://example.test/lifelink/lifelink-microsoft-workspace.js'),
    'the Microsoft Contacts and OneNote workspace module is part of the offline application shell');
  assert.ok(coreUrls.includes('https://example.test/lifelink/lifelink-bubble-engine.js'),
    'the Bubble Engine module is part of the offline application shell');
  assert.ok(coreUrls.includes('https://example.test/lifelink/search.html'),
    'the standalone Search page is available in the offline shell');
  assert.ok(coreUrls.includes('https://example.test/lifelink/offline.html'),
    'the offline fallback page is precached');

  cacheStore.set('lifelink-shell-old', { entries: new Map(), async match() {} });
  await dispatchLifecycle('activate');
  assert.equal(claimedClients, true, 'activation claims existing clients');
  assert.equal(cacheStore.has('lifelink-shell-old'), false, 'activation removes stale LifeLink shell caches');

  networkAvailable = false;
  const navigation = await dispatchFetch({ url: 'https://example.test/lifelink/', method: 'GET', mode: 'navigate' });
  assert.ok(navigation.responsePromise, 'same-origin navigation is intercepted');
  const navigationResponse = await navigation.responsePromise;
  const navigationText = await navigationResponse.clone().text();
  assert.match(navigationText, /cached:/,
    'offline navigation falls back to the cached application shell');
  assert.doesNotMatch(navigationText, /foreign-navigation-content/,
    'offline navigation must not return a matching entry from an unrelated origin cache');

  networkAvailable = true;
  const searchNavigation = await dispatchFetch({ url: 'https://example.test/lifelink/search.html', method: 'GET', mode: 'navigate' });
  const searchNavigationResponse = await searchNavigation.responsePromise;
  assert.match(await searchNavigationResponse.text(), /search\.html/,
    'standalone Search navigation loads its own page');
  const cachedSearchPage = await cachedShell.match('https://example.test/lifelink/search.html');
  assert.match(await cachedSearchPage.clone().text(), /search\.html/,
    'standalone Search page is cached under its own URL');
  const cachedMainShell = await cachedShell.match('https://example.test/lifelink/');
  assert.match(await cachedMainShell.text(), /cached:/,
    'opening Search must not overwrite the offline main app shell');
  networkAvailable = false;
  const offlineSearch = await dispatchFetch({ url: 'https://example.test/lifelink/search.html', method: 'GET', mode: 'navigate' });
  assert.match(await (await offlineSearch.responsePromise).text(), /search\.html/,
    'the standalone Search page remains available offline after first visit');

  const asset = await dispatchFetch({ url: 'https://example.test/lifelink/lifelink-ui-state.js', method: 'GET', mode: 'cors' });
  assert.ok(asset.responsePromise, 'same-origin static assets are intercepted');
  const assetResponse = await asset.responsePromise;
  const assetText = await assetResponse.text();
  assert.match(assetText, /cached:/,
    'offline static assets are served from the asset or shell cache');
  assert.doesNotMatch(assetText, /foreign-cache-content/,
    'static asset fallback must not return a matching entry from an unrelated origin cache');

  const api = await dispatchFetch({ url: 'https://example.test/lifelink/api/google/status', method: 'GET', mode: 'cors' });
  assert.equal(api.responsePromise, null, 'API requests are never intercepted or cached');
  const external = await dispatchFetch({ url: 'https://accounts.google.com/', method: 'GET', mode: 'navigate' });
  assert.equal(external.responsePromise, null, 'cross-origin requests are never intercepted');
  await Promise.all([...navigation.waits, ...asset.waits]);
  console.log('LifeLink service-worker offline shell regressions passed.');
})().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
