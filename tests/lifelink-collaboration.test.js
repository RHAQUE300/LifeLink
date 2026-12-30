const fs = require('node:fs');
const vm = require('node:vm');
const assert = require('node:assert/strict');

const source = fs.readFileSync('lifelink-collaboration.js', 'utf8');
const appSource = fs.readFileSync('index.html', 'utf8');
const window = { crypto: { randomUUID: () => 'test-id', getRandomValues: bytes => bytes.fill(7) }, location: { href: 'https://example.test/LifeLink/' }, document: { body: { appendChild() {}, classList: { add() {}, remove() {} } }, createElement() { return { addEventListener() {}, setAttribute() {}, appendChild() {}, classList: { add() {}, remove() {} } }; } }, navigator: {}, addEventListener() {}, removeEventListener() {} };
vm.runInNewContext(source, { window, URL, URLSearchParams, Map, Set, Date, Math, JSON, String, Number, Array, Object, Promise, console, CSS: { escape: value => value }, RTCPeerConnection: function () {} });

const api = window.LifeLinkCollaboration;
assert.ok(api, 'Collaboration Mode must expose its public API');
assert.equal(api.version, '1.0.0');

const merged = api.mergeWorkspace(
  { tasks: [{ id: 'a', title: 'old', updatedAt: 1 }, { id: 'b', title: 'keep', updatedAt: 2 }], events: [], notes: [], updatedAt: 2 },
  { tasks: [{ id: 'a', title: 'new', updatedAt: 3 }, { id: 'c', title: 'new task', updatedAt: 4 }], events: [{ id: 'e', title: 'event', updatedAt: 5 }], notes: [{ id: 'n', title: 'note', updatedAt: 6 }], updatedAt: 6 }
);
assert.equal(merged.tasks.length, 3, 'Shared task merge must deduplicate by stable ID');
assert.equal(merged.tasks.find(item => item.id === 'a').title, 'new', 'Newest shared task version must win');
assert.equal(merged.events.length, 1);
assert.equal(merged.notes.length, 1);

const deduped = api.mergeList([{ id: 'x', title: 'one', updatedAt: 10 }], [{ id: 'x', title: 'two', updatedAt: 9 }]);
assert.equal(deduped.length, 1);
assert.equal(deduped[0].title, 'one', 'Older updates must not overwrite newer shared data');

assert.ok(source.includes('getDisplayMedia'), 'Screen sharing must use the browser-native screen picker');
assert.ok(source.includes('RTCPeerConnection'), 'Live sharing must use WebRTC peer connections');
assert.ok(source.includes('The host relays participant screen streams to the rest of the room') &&
  source.includes('record.pc.addTrack(track, stream)'),
  'participant screen shares must be relayed to the rest of the room through the host.');
assert.ok(source.includes('HEARTBEAT_MS = 30000'), 'Collaboration must use a low-frequency recovery heartbeat on free Realtime quotas.');
assert.ok(!source.slice(source.indexOf('heartbeat = setInterval'), source.indexOf('renderWorkspace();', source.indexOf('heartbeat = setInterval'))).includes('broadcastPresence()'),
  'Collaboration must not rebroadcast presence every heartbeat.');
assert.ok(source.includes('supabaseClient.auth.getSession()'), 'Collaboration must read the persisted LifeLink auth session before connecting.');
assert.ok(source.includes('supabaseClient.realtime.setAuth(session.access_token)'), 'Collaboration must explicitly provide the signed-in JWT to Supabase Realtime before channel subscription.');
assert.ok(source.includes('Your LifeLink sign-in session is missing or expired.'), 'Missing auth must produce a clear LifeLink sign-in recovery message.');
assert.ok(source.includes('syncWorkspaceIntoAccount'), 'Shared data must sync into each signed-in participant account');
const accountSyncStart = source.indexOf('function syncWorkspaceIntoAccount()');
const accountSyncEnd = source.indexOf('function persistSharedWorkspace()', accountSyncStart);
assert.ok(accountSyncStart >= 0 && accountSyncEnd > accountSyncStart);
const accountSync = source.slice(accountSyncStart, accountSyncEnd);
assert.ok(accountSync.includes('S.tasks') && accountSync.includes('S.events') && accountSync.includes('S.notes'),
  'shared tasks, calendar events and notes must be mirrored into the participant account.');
assert.ok(accountSync.includes('collaborationRoomCode') && accountSync.includes('collaborationItemId') && accountSync.includes('save()'),
  'account mirrors must use stable room/item identities and persist through LifeLink cloud sync.');
assert.ok(source.includes('Browser Vault passwords, cookies, autofill and payment details are never shared'), 'Sensitive Vault data must be excluded from collaboration');
assert.ok(source.includes('setRemoteDescription(message.payload.description)'), 'WebRTC renegotiation must retain the existing connection');
assert.ok(source.includes('room.invitedEmails'), 'Host invitations must be checked against selected participant accounts');
assert.match(appSource, /await refreshConnectedAccountSources\(fullScan\);[\s\S]{0,180}await runAIOrganiser\(\)/, 'Task discovery must analyse only after the all-account ingestion pass completes');
assert.doesNotMatch(appSource.slice(appSource.indexOf('function startAIOrganiserLoop(){'), appSource.indexOf('function googleServiceMarkup(){')), /const ingestion=refreshConnectedAccountSources\(fullScan\);[\s\S]{0,300}runAIOrganiser\(\)[\s\S]{0,180}ingestion\.then/, 'Task discovery must not launch duplicate parallel analyses against stale connector data');

const renderStart = source.indexOf('function renderWorkspace()');
const renderEnd = source.indexOf('function bindWorkspace()', renderStart);
assert.ok(renderStart >= 0 && renderEnd > renderStart);
const renderSource = source.slice(renderStart, renderEnd);
assert.ok(renderSource.includes("if (!$('#ll-collab-shell', rootEl))"),
  'collaboration must build the shell once and then update lists in place');
assert.ok(renderSource.includes('paintWorkspaceLists()'),
  'workspace sync must refresh tasks, events and notes without rebuilding screen share or chat');
assert.ok(source.includes('let lastSent = \'\', pendingOffer = new Set(), uiBusy = false, workspaceEventsBound = false;'));
const bindStart = source.indexOf('function bindWorkspace()');
const bindEnd = source.indexOf('function broadcastWorkspace()', bindStart);
const bindSource = source.slice(bindStart, bindEnd);
assert.ok(bindSource.includes('if (workspaceEventsBound || !rootEl) return;') && bindSource.includes('workspaceEventsBound = true;'),
  'collaboration shell listeners must be attached once so each sync does not duplicate tasks or leave clicks');
const closeStart = source.indexOf('async function close()');
assert.ok(source.slice(closeStart, closeStart + 180).includes('workspaceEventsBound = false;'),
  'leaving a collaboration space must allow the next session to bind its own shell');

console.log('LifeLink Collaboration Mode tests passed.');
