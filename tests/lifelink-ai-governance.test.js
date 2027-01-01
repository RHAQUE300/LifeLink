'use strict';
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const governance=require('../lifelink-ai-governance.js');
const defaults=governance.normaliseSourcePermissions({});
assert.deepEqual(defaults,{google:true,microsoft:true,browser:true,page:true,calendar:true,tasks:true});
assert.equal(governance.isSourceAllowed('google',{google:false}),false);
assert.equal(governance.isSourceAllowed('google',{}),true);
assert.equal(governance.sourceCategory({kind:'email',service:'Gmail'}),'google');
assert.equal(governance.sourceCategory({kind:'teams-message',service:'Microsoft Teams'}),'microsoft');
assert.equal(governance.sourceCategory({kind:'browser-page',service:'LifeLink Browser'}),'browser');
assert.equal(governance.sourceCategory({kind:'page-intelligence',service:'LifeLink Page Engine'}),'page');
assert.equal(governance.sourceCategory({kind:'event',service:'LifeLink Calendar'}),'calendar');
assert.equal(governance.sourceCategory({kind:'existing-task',service:'LifeLink'}),'tasks');
assert.equal(governance.sourceCategory({kind:'unknown',service:'unknown'}),null);
const filtered=governance.filterPermittedSources([
 {id:'g',kind:'email',service:'Gmail'},
 {id:'m',kind:'teams-message',service:'Microsoft Teams'},
 {id:'b',kind:'browser-page',service:'LifeLink Browser'},
 {id:'c',kind:'event',service:'LifeLink Calendar'}
],{google:false,browser:false});
assert.deepEqual(filtered.map(x=>x.id),['m','c']);
for(const action of governance.ACTIONS)assert.equal(governance.actionRequiresApproval(action,{}),true);
assert.equal(governance.canAutoApply('createTask',{createTask:true}),true);
assert.equal(governance.canAutoApply('updateTask',{updateTask:true}),true);
assert.equal(governance.canAutoApply('classifyCalendar',{classifyCalendar:true}),true);
assert.equal(governance.canAutoApply('completeTask',{completeTask:true}),false,'meaningful task completion always requires user confirmation');
assert.equal(governance.actionRequiresApproval('deleteData',{deleteData:true}),true,'unknown actions fail closed');

const app=fs.readFileSync(path.join(__dirname,'..','index.html'),'utf8');
assert.ok(app.includes('<script src="./lifelink-ai-governance.js"></script>'),'governance must load before the application script');
assert.ok(app.includes("sourcePermissions:{google:false,microsoft:false,browser:false,page:false,calendar:false,tasks:false}"),'new accounts must explicitly opt in to every AI source category');
assert.ok(app.includes("isSourceAllowed('google',sourcePermissions)")&&app.includes("isSourceAllowed('microsoft',sourcePermissions)"),'Google and Microsoft ingestion must be permission-gated');
assert.ok(app.includes('isSourceAllowed("tasks",sourcePermissions)'),'task creation, updates and completion must stop when task context access is disabled');
assert.ok(app.includes("isSourceAllowed('browser',sourcePermissions)")&&app.includes("isSourceAllowed('page',sourcePermissions)")&&app.includes("isSourceAllowed('calendar',sourcePermissions)")&&app.includes("isSourceAllowed('tasks',sourcePermissions)"),'local and browser source categories must be permission-gated');
assert.ok(app.includes("actionRequiresApproval('completeTask',state.actionPolicy)"),'AI completion must pass through the approval policy');
assert.ok(app.includes('data-a="aiapproval"')&&app.includes('Confirm completion')&&app.includes('Keep task open'),'completion proposals must expose explicit approve and reject controls');

console.log('LifeLink AI governance permission and action-policy regressions passed.');
