const fs = require("node:fs");
const assert = require("node:assert/strict");

const worker = fs.readFileSync("cloudflare-worker.js", "utf8");
const html = fs.readFileSync("index.html", "utf8");

assert.match(worker, /COMPOSIO_API_BASE_V3\s*=\s*"https:\/\/backend\.composio\.dev\/api\/v3"/);
assert.match(worker, /COMPOSIO_API_BASE_V31\s*=\s*"https:\/\/backend\.composio\.dev\/api\/v3\.1"/);
assert.match(worker, /apiVersion === "v3\.1" \? COMPOSIO_API_BASE_V31 : COMPOSIO_API_BASE_V3/);
assert.match(worker, /auth_config_id: authConfigId,[\s\S]{0,180}user_id: user\.id/);
assert.match(worker, /const selection = COMPOSIO_MICROSOFT_CONNECT_OPTIONS\[connectType\]/, "The selected account type must choose its own Composio toolkit.");
assert.match(worker, /const alias = composioMicrosoftAccountAlias\(connectType\)/, "Aliases must be generated for the selected account type.");
assert.match(worker, /const selectedConnection = \{ toolkit: selection\.toolkit, alias \}/);
assert.match(worker,/function composioMicrosoftAccountAlias\(accountType = "work"\)/);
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
assert.match(manager, /data-a="microsoftadd"/, "The Microsoft manager must expose one Add account entry point.");
assert.match(html, /function showMicrosoftAccountTypePicker\(\)/);
assert.match(html, /aria-label="Choose Microsoft account type"/);
assert.match(html, /data-a="microsoftconnect" data-k="personal"/);
assert.match(html, /data-a="microsoftconnect" data-k="work"/);
assert.match(html, /Personal Microsoft account/);
assert.doesNotMatch(manager, />＋ Add<\/button>/, "Microsoft must not show a generic Add account button.");
assert.match(html, /\.ll-connectors-layout\{grid-column:1\/-1;width:100%;min-width:0/);
assert.match(worker, /personal: \{ toolkit: "microsoft_365", alias: "LifeLink Personal Microsoft 365" \}/);
assert.match(worker, /work: \{ toolkit: "microsoft_365", alias: "LifeLink Microsoft 365" \}/);
assert.match(worker, /const connectType = requestedType === "microsoft_365" \? "work" : requestedType/);
assert.match(worker, /composioMicrosoftAuthConfig\(selection\.toolkit, env, connectType\)/);
assert.match(worker, /COMPOSIO_PERSONAL_SCOPES/);
assert.match(worker, /connectType === "personal" \|\| connectType === "family"[\s\S]{0,150}issuer: "consumers"/,
  "Personal and family-managed Microsoft accounts must use the consumer identity authority.");
assert.match(worker, /issuer: "organizations"/,
  "Work and school Microsoft accounts must use the organisational Entra authority.");
assert.match(worker, /family: \{ toolkit: "outlook"/,
  "Family-managed Microsoft accounts must use the consumer Outlook toolkit.");
assert.match(html, /data-k="family"/,
  "Microsoft account picker must expose a family-managed account path.");
assert.match(worker, /LifeLink Family Microsoft/,
  "Family-managed Microsoft accounts must have a distinct alias.");
assert.match(worker, /microsoft_365: "Calendars\.ReadWrite,Contacts\.ReadWrite,Files\.ReadWrite,Mail\.ReadWrite,Mail\.Send,Notes\.ReadWrite,Tasks\.ReadWrite,User\.Read,offline_access"/,
  "Personal Microsoft 365 must request the smallest delegated set needed by supported consumer services.");
assert.match(worker, /type: "use_composio_managed_auth"/, "Personal Microsoft 365 must use the existing Composio-managed OAuth flow.");
assert.match(worker, /credentials: scopes \? \{ scopes \} : \{\}/);
assert.match(worker, /connection_data: \{ issuer: "consumers" \}/);
assert.doesNotMatch(worker.match(/microsoft_365: "([^"]+)"/)?.[1]||"", /Chat\.Read|ChannelMessage|Sites\.Read|Bookings|Team\.Read/,
  "Personal Microsoft scopes must not request organisation-only services.");
assert.match(worker, /outlook: "Calendars\.Read,Calendars\.ReadWrite,Contacts\.ReadWrite,Mail\.Read,Mail\.ReadWrite,Mail\.Send,offline_access,User\.Read"/,
  "Personal Outlook must request only delegated scopes supported by personal accounts.");
assert.doesNotMatch(worker.slice(worker.indexOf('outlook: "Calendars.'), worker.indexOf('one_drive:')),
  /Chat\.ReadWrite|ChannelMessage\.Read\.All|Team\.ReadBasic\.All/,
  "Personal Outlook auth must not request organisation-only Teams permissions.");

assert.match(worker, /family-managed child account/);
assert.match(worker, /COMPOSIO_GOOGLE_WORKSPACE_AUTH_CONFIG_ID/,
  "Google Workspace must support a separately approved custom OAuth config.");
assert.match(worker, /accountType === "workspace"/,
  "Google Workspace sign-in must use the dedicated account path.");
assert.match(html, /googleworkspaceconn:.*'workspace'/,
  "Google manager must expose a dedicated Workspace connection path.");
assert.match(html, /School or work account/);
assert.match(worker, /authConfigId = await composioGoogleAuthConfig\(env\)/,
  "Personal Google connections must continue using the existing managed auth config.");
assert.match(manager, /data-a="connectoraccounttoggle"/);
assert.match(manager, /data-a="connectoraccountrefresh"/);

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
assert.match(html, /if\(toolkit==="microsoft_365"&&aiOrganiserContextEnabled\("microsoftTasks"\)\)/);
assert.match(html, /aiOrganiserContextEnabled\("microsoftFiles"\)&&\(toolkit==="one_drive"\|\|toolkit==="microsoft_365"\)/);
assert.match(html, /aiOrganiserContextEnabled\("microsoftFiles"\)&&\(toolkit==="excel"\|\|toolkit==="microsoft_365"\)/);
assert.match(html, /worksheet_id_or_name:sheetName/);
assert.match(html, /search_scope:"drive"/);
assert.match(organiser, /MICROSOFT_365_SEARCH_ITEMS/);
assert.match(organiser, /MICROSOFT_365_EXCEL_SEARCH_FILES/);
assert.match(organiser, /MICROSOFT_365_LIST_WORKSHEETS/);
assert.match(organiser, /MICROSOFT_365_GET_WORKBOOK_USED_RANGE/);
assert.match(organiser, /2,100,"skiptoken"/);
assert.match(html, /if\(toolkit==="microsoft_365"&&fullScan&&aiOrganiserContextEnabled\("microsoftTeams"\)&&microsoftAccountSupportsOrganisationServices\(account\)\)/);
assert.match(html, /function microsoftAccountSupportsOrganisationServices\(account\)/);


assert.match(worker,/params\.append\("cursor", cursor\)/,'Microsoft connected account listing must follow Composio cursors');
assert.match(worker,/result\?\.next_cursor \|\| result\?\.nextCursor/,'Microsoft connected account listing must detect another page');
assert.match(worker,/displayName: account\.state\?\.val\?\.displayName/,'Microsoft status must expose the provider-side account identity');
assert.match(manager,/a\.displayName\|\|a\.alias/,'Settings must identify each connected Microsoft account');
assert.match(manager,/const rows=accounts\.map\(a=>/,"Microsoft manager must list every connected account row.");

console.log("Microsoft 365 multi-account regression tests passed.");
