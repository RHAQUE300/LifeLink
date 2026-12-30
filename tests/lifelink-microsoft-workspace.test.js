const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const source=fs.readFileSync('lifelink-microsoft-workspace.js','utf8');
const window={};vm.runInNewContext(source,{window,URL,Date,Math,String,Number,Array,Set,Object,Map});
const workspace=window.LifeLinkMicrosoftWorkspace;assert.ok(workspace);
assert.deepEqual(Array.from(workspace.helpers.normaliseEmails('A@Example.com; b@example.com')).map(x=>x.address),['a@example.com','b@example.com']);
assert.deepEqual(Array.from(workspace.helpers.normalisePhones('+61 400; +61 401')),['+61 400','+61 401']);
assert.deepEqual(Array.from(workspace.helpers.findArray({data:{value:[{id:'x'}]}},['value'])).map(x=>x.id),['x']);
assert.equal(workspace.helpers.findToken({data:{'@odata.nextLink':'https://graph.microsoft.com/next'}}),'https://graph.microsoft.com/next');
assert.equal(workspace.helpers.escapeHtml('<script>'),'&lt;script&gt;');
for(const tool of ['MICROSOFT_365_LIST_USER_CONTACTS','MICROSOFT_365_CREATE_CONTACT','MICROSOFT_365_UPDATE_CONTACT','MICROSOFT_365_DELETE_CONTACT'])assert.ok(source.includes(tool),'missing Outlook Contacts action '+tool);
for(const tool of ['MICROSOFT_365_LIST_USER_NOTEBOOKS','MICROSOFT_365_LIST_USER_NOTEBOOK_SECTIONS','MICROSOFT_365_LIST_ME_SECTIONS_PAGES4','MICROSOFT_365_CREATE_ME_SECTIONS_PAGES','MICROSOFT_365_UPDATE_ME_PAGE_CONTENT','MICROSOFT_365_DELETE_USER_SECTIONS_PAGES'])assert.ok(source.includes(tool),'missing OneNote action '+tool);
assert.ok(source.includes('data-a="microsoftworkspace"'),'Microsoft workspace actions must be wired into the app action dispatcher');
console.log('LifeLink Microsoft Contacts and OneNote workspace tests passed.');
assert.ok(source.includes("const content='<p>'") && source.includes('page_title:data.title') &&
  source.includes("'MICROSOFT_365_CREATE_ME_SECTIONS_PAGES',{section_id:state.selectedSectionId,page_title:data.title,html_content:content}"),
  'OneNote page creation must pass an HTML body fragment and title separately because the connector wraps the fragment in a complete document');
assert.ok(source.includes("const display=name||emails[0].address||'New contact'"),'email-only Outlook contacts must receive a usable display name');
assert.match(source,/const v=\{given,surname,display,emails,mobile:/,'Outlook contact create and update payloads must retain normalized email addresses');
assert.match(source,/email_addresses:v\.emails/,'Outlook contact update must send the retained email address list');

assert.equal(workspace.helpers.textToHtml('One <script>alert(1)</script>\nSecond line'),
  '<p>One &lt;script&gt;alert(1)&lt;/script&gt;<br>Second line</p>',
  'OneNote text replacement must escape markup before constructing page HTML');
assert.ok(source.includes("data-k=\"pageedit\""),'the OneNote page preview must expose an edit action');
assert.ok(source.includes("commands:[{action:'replace',target:'body',content:textToHtml(data.body)}]"),
  'OneNote edit must use the connector page-content replace action');
assert.ok(source.includes("Existing rich formatting, images and embedded objects in the page body may be removed."),
  'the page editor must warn before replacing rich content');
assert.ok(source.includes("if(action==='pageopen')return openPage(id);if(action==='pagenew')return createPage();if(action==='pageedit')return editPage(id)"),
  'the OneNote edit control must be connected to the Microsoft workspace dispatcher');
