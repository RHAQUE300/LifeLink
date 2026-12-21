const assert = require('node:assert/strict');
const fs = require('node:fs');
const html = fs.readFileSync('index.html', 'utf8');
const worker = fs.readFileSync('cloudflare-worker.js', 'utf8');

assert.ok(html.includes("fetch(LL_CONFIG.apiUrl+'/api/chat'"));
assert.ok(html.includes("model:($('#af-model')&&$('#af-model').value)||'auto'"));
assert.ok(worker.includes('"microsoft_teams"'));
assert.ok(worker.includes('Chat.Read,ChannelMessage.Read.All,Channel.ReadBasic.All,Team.ReadBasic.All,offline_access,User.Read'));
assert.ok(worker.includes('teams: { toolkit: "microsoft_teams", alias: "LifeLink Microsoft Teams" }'));
assert.ok(worker.includes('["MICROSOFT_TEAMS_", "microsoft_teams"]'));

// Microsoft is now a multi-account connection manager: users add independently
// authorised accounts instead of seeing the former single-account connect CTA.
assert.ok(html.includes('＋ Add Microsoft account'));
assert.ok(html.includes('function microsoftSyncAccounts(){'));
assert.ok(html.includes('async function microsoftSyncNow(options={})'));
assert.ok(html.includes('Sync all Microsoft accounts'));

assert.ok(html.includes('async function aiOrganiserCollectTeams('));
assert.ok(html.includes('"MICROSOFT_365_CHATS_GET_ALL_CHATS"'));
assert.ok(html.includes('"MICROSOFT_365_LIST_CHAT_MESSAGES"'));
assert.ok(html.includes('"MICROSOFT_365_LIST_USER_JOINED_TEAMS"'));
assert.ok(html.includes('"MICROSOFT_365_TEAMS_LIST_CHANNELS"'));
assert.ok(html.includes('"MICROSOFT_365_TEAMS_LIST_CHANNEL_MESSAGES"'));
assert.ok(html.includes('message.messageType||message.message_type||"message"'));
assert.ok(html.includes('message.deletedDateTime||message.deleted_date_time'));
assert.ok(html.includes('expand:"replies"'));
assert.ok(html.includes('message.webUrl||message.web_url||channel.webUrl||chat.webUrl||"'));
assert.ok(html.includes('"teams-message":6'));
assert.ok(html.includes('Teams chat and channel messages may contain direct requests'));
console.log('LifeLink Vault and browser-intelligence regression tests passed.');
