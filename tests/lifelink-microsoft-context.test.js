const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const readUtf8 = path => fs.readFileSync(path, 'utf8').replace(/\r\n/g, '\n');

const html = readUtf8('index.html');

async function main(){

const tokenStart = html.indexOf('function aiOrganiserFindPageToken(value,depth=0){');
const tokenEnd = html.indexOf('async function aiOrganiserMicrosoftPages', tokenStart);
assert.ok(tokenStart >= 0 && tokenEnd > tokenStart, 'Microsoft pagination token helper must remain testable');
const tokenHelper = html.slice(tokenStart, tokenEnd);
const tokenContext = {};
vm.runInNewContext(tokenHelper + '\nthis.findPageToken=aiOrganiserFindPageToken;', tokenContext);
const findPageToken = tokenContext.findPageToken;
assert.equal(findPageToken({ data: { '@odata.nextLink': 'https://graph.microsoft.com/v1.0/me/onenote/notebooks?$skip=8' } }),
  'https://graph.microsoft.com/v1.0/me/onenote/notebooks?$skip=8',
  'OneNote Graph continuation URLs must be read without reconstructing or editing them');
assert.equal(findPageToken({ data: { next_page_token: 'contact-page-2' } }),
  'contact-page-2', 'existing Composio token pagination must remain supported');

const collectorStart = html.indexOf('async function aiOrganiserCollectMicrosoftContactsAndOneNote(account,sources,warnings){');
const collectorEnd = html.indexOf('\nasync function aiOrganiserCollectMicrosoft(sources,warnings,fullScan=false){', collectorStart);
assert.ok(collectorStart >= 0 && collectorEnd > collectorStart,
  'Microsoft Contacts and OneNote deep-scan collector must remain discoverable');
const collector = html.slice(collectorStart, collectorEnd);

const calls = [];
const contact = {
  id: 'contact-1',
  displayName: 'Alex Example',
  jobTitle: 'Maths Teacher',
  companyName: 'Example College',
  emailAddresses: [{ address: 'private@example.test' }],
  mobilePhone: '+61 400 000 000',
  personalNotes: 'This must not be copied into AI context.'
};
const pages = Array.from({ length: 15 }, (_, index) => ({
  id: 'page-' + index,
  title: 'Revision notes ' + index,
  createdDateTime: '2026-01-01T00:00:00Z',
  lastModifiedDateTime: new Date(Date.UTC(2026, 0, 1 + index)).toISOString(),
  links: { oneNoteWebUrl: { href: 'https://www.onenote.com/page/' + index } }
}));

const context = {
  aiOrganiserContextEnabled: key => key === 'microsoftContacts' || key === 'microsoftOneNote',
  aiOrganiserMicrosoftPages: async (account, toolSlug, args, arrayKeys, maxPages, maxItems, tokenField) => {
    calls.push({ toolSlug, args, arrayKeys, maxPages, maxItems, tokenField });
    if (toolSlug === 'MICROSOFT_365_LIST_USER_CONTACTS') return { items: [contact] };
    if (toolSlug === 'MICROSOFT_365_LIST_USER_NOTEBOOKS') return { items: [{ id: 'notebook-1', displayName: 'HSC Revision' }] };
    if (toolSlug === 'MICROSOFT_365_LIST_USER_NOTEBOOK_SECTIONS') return { items: [{ id: 'section-1', displayName: 'Mathematics' }] };
    if (toolSlug === 'MICROSOFT_365_LIST_ME_SECTIONS_PAGES4') return { items: pages };
    throw new Error('Unexpected page-list tool: ' + toolSlug);
  },
  aiOrganiserMicrosoft: async (account, toolSlug, args) => {
    calls.push({ toolSlug, args });
    if (toolSlug === 'MICROSOFT_365_GET_ME_SECTION_PAGE_CONTENT') {
      return { data: { content: '<html><body><p>Algebra revision content</p><script>OneNote-secret-script</script></body></html>' } };
    }
    throw new Error('Unexpected Microsoft tool: ' + toolSlug);
  },
  aiOrganiserClean: (value, max = 5000) => String(value || '')
    .replace(/<script[\s\S]*?<\/script>/gi, ' ')
    .replace(/<style[\s\S]*?<\/style>/gi, ' ')
    .replace(/<[^>]+>/g, ' ')
    .replace(/\s+/g, ' ').trim().slice(0, max),
  aiOrganiserAddSource: (sources, source) => sources.push(source)
};
const runCollector = vm.runInNewContext(collector + '\nthis.collect=aiOrganiserCollectMicrosoftContactsAndOneNote;', context);
const sources = [];
const warnings = [];
await runCollector({ id: 'acct-1', alias: 'LifeLink Personal Microsoft 365' }, sources, warnings);

const contactSource = sources.find(source => source.kind === 'contact');
assert.ok(contactSource, 'the collector must add the contact as account context');
assert.equal(contactSource.id, 'microsoft:acct-1:contact:contact-1',
  'contact source IDs must be scoped by the connected Microsoft account');
assert.match(contactSource.text, /Alex Example/);
assert.match(contactSource.text, /Maths Teacher/);
assert.match(contactSource.text, /Example College/);
assert.doesNotMatch(contactSource.text, /private@example\.test|400 000 000|OneNote-secret|personal notes/i,
  'contact context must not ingest email addresses, phone numbers or personal contact notes');

const noteSources = sources.filter(source => source.kind === 'note');
assert.equal(noteSources.length, 10, 'deep scan must cap OneNote page content at ten pages');
assert.ok(noteSources.every(source => source.service === 'Microsoft OneNote'));
assert.ok(noteSources.every(source => source.id.startsWith('microsoft:acct-1:onenote:')),
  'OneNote source IDs must be scoped by the connected Microsoft account');
assert.ok(noteSources.some(source => source.url === 'https://www.onenote.com/page/14'),
  'recent OneNote pages must be prioritised by lastModifiedDateTime');
assert.ok(noteSources.every(source => source.text.includes('Algebra revision content')));
assert.ok(noteSources.every(source => !source.text.includes('OneNote-secret-script')),
  'OneNote HTML must be sanitised before it becomes AI context');

const contactCall = calls.find(call => call.toolSlug === 'MICROSOFT_365_LIST_USER_CONTACTS');
assert.ok(contactCall, 'the Contacts Graph list tool must be used');
assert.equal(contactCall.args.user_id, 'me');
assert.equal(contactCall.args.top, 40);
assert.ok(!contactCall.args.select.includes('emailAddresses'));
assert.ok(!contactCall.args.select.includes('mobilePhone'));
assert.ok(!contactCall.args.select.includes('personalNotes'));

const notebookCall = calls.find(call => call.toolSlug === 'MICROSOFT_365_LIST_USER_NOTEBOOKS');
const sectionCall = calls.find(call => call.toolSlug === 'MICROSOFT_365_LIST_USER_NOTEBOOK_SECTIONS');
const pageCall = calls.find(call => call.toolSlug === 'MICROSOFT_365_LIST_ME_SECTIONS_PAGES4');
assert.equal(notebookCall.tokenField, 'next_link');
assert.equal(sectionCall.tokenField, 'next_link');
assert.equal(pageCall.tokenField, 'next_link');
assert.equal(notebookCall.args.user_id, 'me');
assert.equal(sectionCall.args.notebook_id, 'notebook-1');
assert.equal(pageCall.args.section_id, 'section-1');
assert.equal(calls.filter(call => call.toolSlug === 'MICROSOFT_365_GET_ME_SECTION_PAGE_CONTENT').length, 10,
  'the collector must fetch content only for the ten-page bounded set');
assert.equal(warnings.length, 0, 'a successful personal-account scan must not emit connector warnings');
const deniedCalls=[];
const deniedCollector=vm.runInNewContext(collector+'\nthis.collect=aiOrganiserCollectMicrosoftContactsAndOneNote;',{
  aiOrganiserContextEnabled:()=>false,
  aiOrganiserMicrosoftPages:async(...args)=>{deniedCalls.push(args);throw new Error('Permission should block this call');},
  aiOrganiserMicrosoft:async(...args)=>{deniedCalls.push(args);throw new Error('Permission should block this call');}
});
await deniedCollector({id:'acct-2',alias:'LifeLink Personal Microsoft 365'},[],[]);
assert.equal(deniedCalls.length,0,'disabled Microsoft Contacts and OneNote permissions must block provider reads entirely');


assert.ok(collector.includes('if(page.content)') || collector.includes('page.content'));
assert.ok(html.includes('if(toolkit==="microsoft_365"&&fullScan&&(aiOrganiserContextEnabled("microsoftContacts")||aiOrganiserContextEnabled("microsoftOneNote"))){\n      await aiOrganiserCollectMicrosoftContactsAndOneNote'),
  'Contacts and OneNote must run only during the deep scan for a unified Microsoft 365 account');

console.log('Microsoft personal Contacts and OneNote context regressions passed.');

}
main().catch(error=>{console.error(error);process.exitCode=1});
