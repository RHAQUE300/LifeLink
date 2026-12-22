const fs = require("node:fs");
const assert = require("node:assert/strict");

const worker = fs.readFileSync("cloudflare-worker.js", "utf8");
const html = fs.readFileSync("index.html", "utf8");

assert.match(worker, /COMPOSIO_API_BASE_V3\s*=\s*"https:\/\/backend\.composio\.dev\/api\/v3"/);
assert.match(worker, /COMPOSIO_API_BASE_V31\s*=\s*"https:\/\/backend\.composio\.dev\/api\/v3\.1"/);
assert.match(worker, /apiVersion === "v3\.1" \? COMPOSIO_API_BASE_V31 : COMPOSIO_API_BASE_V3/);
assert.match(worker, /auth_config_id: authConfigId,[\s\S]{0,180}user_id: user\.id/);
assert.match(worker, /const selection = \{ toolkit: COMPOSIO_MICROSOFT_TOOLKIT, alias: composioMicrosoftAccountAlias\(\) \}/);
assert.match(worker,/function composioMicrosoftAccountAlias\(\)/);
assert.match(worker, /async function composioMicrosoftAccounts\(userId, env\)/);
assert.match(worker, /const ownerId = item\.user_id \?\? item\.user\?\.id \?\? item\.userId \?\? null/);
assert.match(worker, /if \(ownerId !== null && String\(ownerId\) !== String\(userId\)\) continue/);
assert.match(worker, /Array\.isArray\(result\?\.data\?\.items\)/);
assert.match(worker, /returnedToolkit !== toolkitSlug/);
assert.match(worker, /const unique = new Map\(\)/);
assert.match(worker, /String\(item\.status \|\| ""\)\.toUpperCase\(\) === "ACTIVE"/);
assert.match(worker, /String\(item\.toolkit_slug \|\| item\.toolkit\?\.slug \|\| ""\)\.toLowerCase\(\) === requiredToolkit/);
assert.match(worker, /String\(item\.toolkit_slug \|\| item\.toolkit\?\.slug \|\| ""\)\.toLowerCase\(\) === "microsoft_365"/);
assert.match(worker, /apiVersion: "v3\.1"/);

const manager = html.slice(html.indexOf("function microsoftManagerMarkup"), html.indexOf("function renderMicrosoftManager"));
assert.match(manager, /data-k="microsoft_365"/);
assert.match(manager, /ll-connector-manager-heading.*Accounts/);
assert.match(manager, /data-a="microsoftconnect" data-k="microsoft_365"/);
assert.match(manager, /data-a="connectoraccounttoggle"/);
assert.match(manager, /data-a="connectoraccountrefresh"/);
assert.match(manager, /Add Microsoft account/);
assert.doesNotMatch(manager, /data-k="personal_outlook"|data-k="personal_onedrive"|data-k="personal_excel"|data-k="teams"|data-k="work"/);

const organiser = html.slice(html.indexOf("async function aiOrganiserCollectTeams"), html.indexOf("function aiOrganiserNormaliseTitle"));
for (const slug of [
  "MICROSOFT_365_CHATS_GET_ALL_CHATS",
  "MICROSOFT_365_LIST_CHAT_MESSAGES",
  "MICROSOFT_365_LIST_USER_JOINED_TEAMS",
  "MICROSOFT_365_TEAMS_LIST_CHANNELS",
  "MICROSOFT_365_TEAMS_LIST_CHANNEL_MESSAGES"
]) assert.ok(organiser.includes(slug), "Teams collector must use the Microsoft 365 toolkit tool " + slug);
assert.doesNotMatch(organiser, /MICROSOFT_TEAMS_/);
assert.match(html, /if\(toolkit==="microsoft_teams"\)/);
assert.match(html, /if\(toolkit==="microsoft_365"\)/);
assert.match(html, /toolkit==="one_drive"\|\|toolkit==="microsoft_365"/);
assert.match(html, /toolkit==="excel"\|\|toolkit==="microsoft_365"/);
assert.match(html, /worksheet_id_or_name:sheetName/);
assert.match(html, /search_scope:"drive"/);
assert.match(organiser, /MICROSOFT_365_SEARCH_ITEMS/);
assert.match(organiser, /MICROSOFT_365_EXCEL_SEARCH_FILES/);
assert.match(organiser, /MICROSOFT_365_LIST_WORKSHEETS/);
assert.match(organiser, /MICROSOFT_365_GET_WORKBOOK_USED_RANGE/);
assert.match(organiser, /2,100,"skiptoken"/);
assert.match(html, /if\(toolkit==="microsoft_365"&&fullScan\)\{\s*try\{await aiOrganiserCollectTeams/);


assert.match(worker,/params\.append\("cursor", cursor\)/,'Microsoft connected account listing must follow Composio cursors');
assert.match(worker,/result\?\.next_cursor \|\| result\?\.nextCursor/,'Microsoft connected account listing must detect another page');
assert.match(worker,/displayName: account\.state\?\.val\?\.displayName/,'Microsoft status must expose the provider-side account identity');
assert.match(manager,/a\.displayName\|\|a\.alias/,'Settings must identify each connected Microsoft account');
assert.match(manager,/String\(a\.toolkit\|\|a\.toolkit_slug\|\|""\)\.toLowerCase\(\)==="microsoft_365"&&String\(a\.status\|\|""\)\.toUpperCase\(\)==="ACTIVE"/,'the Microsoft 365 count must include only active unified accounts');

console.log("Microsoft 365 multi-account regression tests passed.");
