'use strict';
const assert=require('node:assert/strict');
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
console.log('LifeLink AI governance permission and action-policy regressions passed.');
