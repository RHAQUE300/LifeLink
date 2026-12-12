const assert = require('node:assert/strict');
const fs = require('node:fs');

const index = fs.readFileSync('index.html', 'utf8');
const worker = fs.readFileSync('cloudflare-worker.js', 'utf8');
const companion = fs.readFileSync('browser-extension/service-worker.js', 'utf8');
const chromeManifest = JSON.parse(fs.readFileSync('browser-extension/manifest.json', 'utf8'));
const firefoxManifest = JSON.parse(fs.readFileSync('browser-extension/manifest.firefox.json', 'utf8'));

// Browser navigation uses the shared Apps heading, without the old suffix or
// a self-handoff CTA inside the native desktop host.
assert.ok(index.includes("pageTitle.textContent='Apps'"));
assert.equal(index.includes('Apps · Browser'), false);
assert.equal(index.includes('Open in LifeLink Desktop ↗'), false);
assert.equal(index.includes('data-lifelink-desktop-open'), false);

// Remove page-intro helper copy while retaining useful live state and page data.
for (const phrase of [
  'A single place for upcoming events and the tasks you need to finish.',
  'Your notes stay saved automatically.',
  'Catch up on overdue work.',
  'Swipe a notification left or right to toggle its read status.',
  'Browser Data Library · eight independently collapsible categories in each profile'
]) assert.equal(index.includes(phrase), false, 'obsolete grey explanation remains: ' + phrase);

// Both destructive actions are available from the locked and unlocked vault
// views and use the existing explicit confirmation modal.
assert.ok(index.includes('function lifeLinkBrowserVaultResetControls()'));
assert.equal((index.match(/lifeLinkBrowserVaultResetControls\(\)/g) || []).length, 3);
assert.ok(index.includes("remove.textContent='Delete vault'"));
assert.ok(index.includes("reset.textContent='Complete data reset'"));
assert.ok(index.includes('askConfirm(title,message'));
assert.ok(index.includes('function lifeLinkBrowserVaultClearRemoteProfileStatus()'));
assert.ok(index.includes("method:'DELETE'"));
assert.ok(index.includes('S.browserVaultDeletedAt=deletedAt'));
assert.ok(index.includes('lifeLinkBrowserVaultRemoveLocalCopies()'));
assert.ok(index.includes('lifeLinkBrowserPublicRemoveLocalCopies()'));
assert.ok(index.includes('S.browserLibraryPublic=[]'));
assert.ok(index.includes("S.browserImportSync={version:1,updatedAt:deletedAt,profiles:[]}"));
assert.ok(index.includes('if(deletedAt&&deletedAt>=Number(remoteVault?.updatedAt||0))'),
  'a newer deletion tombstone must prevent stale cloud snapshots from returning');

// The Worker exposes the authenticated GET/DELETE endpoint used for background
// profile status, and the companion refuses to write a snapshot older than a
// deletion tombstone and disables its scheduled sync.
assert.ok(worker.includes('return browserSyncStatusRoute(request, env, url, user)'));
assert.ok(worker.includes('if (request.method === "DELETE")'));
assert.ok(worker.includes('env.GOOGLE_TOKENS.delete(name)'));
assert.ok(companion.includes('latestData.browserVaultDeletedAt'));
assert.ok(companion.includes('LIFELINK_BROWSER_VAULT_DELETED'));
assert.ok(companion.includes('forgetDeletedBrowserVaultSession'));
assert.ok(chromeManifest.version === '1.6.1');
assert.ok(firefoxManifest.version === '1.6.1');

console.log('LifeLink Browser Vault delete/reset and interface regression tests passed.');
