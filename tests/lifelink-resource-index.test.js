const assert=require('node:assert/strict');const fs=require('node:fs');const vm=require('node:vm');
const window={};vm.runInNewContext(fs.readFileSync('lifelink-resource-index.js','utf8'),{window,URL,Date,Math,String,Number,Array,Set,Object});
const index=window.LifeLinkResourceIndex;assert.ok(index);
const state={resources:[],bubbles:[{id:'b1'}]};
let result=index.syncSource(state,'edge-profile-1','bookmark',[{id:'a',title:'School Portal',url:'https://school.example/home#top'},{id:'b',title:'Assignment',url:'https://school.example/assignment?id=4'}]);
assert.equal(result.ok,true);assert.equal(result.added,2);
const portal=state.resources.find(r=>r.title==='School Portal');portal.bubbleIds.push('b1');portal.taskIds.push('t1');
result=index.syncSource(state,'edge-profile-1','bookmark',[{id:'a',title:'Portal refreshed',url:'https://school.example/home'}]);
assert.equal(result.missing,1);assert.equal(state.resources.length,2);assert.equal(portal.availability,'available');assert.deepEqual(Array.from(portal.bubbleIds),['b1']);assert.deepEqual(Array.from(portal.taskIds),['t1']);assert.equal(portal.title,'School Portal');
const availabilityState={resources:[
 {id:'affected',availability:'available',sourceObservations:[{key:'edge:a',sourceId:'edge-profile-1',status:'present'}]},
 {id:'unrelated',availability:'available',sourceObservations:[{key:'other:b',sourceId:'other-source',status:'present'}]},
 {id:'legacy',availability:'available',sourceObservations:[]},
 {id:'shared',availability:'available',sourceObservations:[{key:'edge:c',sourceId:'edge-profile-1',status:'present'},{key:'other:c',sourceId:'other-source',status:'present'}]}
]};
index.markSourceUnavailable(availabilityState,'edge-profile-1','disconnected');
assert.equal(availabilityState.resources[0].availability,'source-unavailable');
assert.equal(availabilityState.resources[1].availability,'available','a disconnected source must not mark an unrelated source resource unavailable');
assert.equal(availabilityState.resources[2].availability,'available','a disconnected source must not alter a legacy resource with no source observations');
assert.equal(availabilityState.resources[3].availability,'available','a resource with another live source must remain available when one source disconnects');
index.markSourceUnavailable(state,'edge-profile-1','disconnected');assert.equal(portal.availability,'source-unavailable');
index.syncSource(state,'manual-apps','app',[{id:'pwa',title:'School Portal',url:'https://school.example/home'}]);assert.equal(portal.availability,'available');
assert.equal(index.list(state,{sourceId:'manual-apps'}).length,1);assert.equal(index.list(state,{query:'assignment'}).length,1);
assert.equal(index.removeSourceObservation(state,'manual-apps','pwa'),true);assert.equal(state.resources.length,2);assert.equal(portal.availability,'source-unavailable','one disconnected source must not be hidden by removing the last live observation from another source');
index.syncSource(state,'edge-profile-1','bookmark',[]);assert.equal(portal.availability,'not-detected','a resource becomes not-detected only after every source is known absent');
assert.equal(index.safeUrl('javascript:alert(1)'),'');assert.equal(index.safeUrl('https://u:p@school.example/'),'');
assert.equal(index.safeUrl('https://school.example/home#x'),'https://school.example/home','ordinary anchors must not create separate resources');
assert.equal(index.safeUrl('https://mail.google.com/mail/u/0/#inbox/THREAD-1'),'https://mail.google.com/mail/u/0/#inbox/THREAD-1','Gmail message routes retain identity');
assert.equal(index.safeUrl('https://mail.google.com/mail/u/0/#!inbox/THREAD-2'),'https://mail.google.com/mail/u/0/#!inbox/THREAD-2','hashbang routes retain identity');
assert.equal(index.safeUrl('https://example.test/callback#access_token=secret'),'https://example.test/callback','credential fragments are stripped');
assert.equal(index.safeUrl('https://example.test/callback#%61ccess_token=secret'),'https://example.test/callback','encoded credential names are stripped');
assert.equal(index.safeUrl('https://example.test/callback#/route?%61ccess_token=secret'),'https://example.test/callback','encoded credentials in route queries are stripped');
const supersededState={resources:[
 {id:'legacy-route',url:'https://mail.example/',supersededByRoute:true},
 {id:'routed-message',url:'https://mail.example/#inbox/THREAD-1'}
]};
assert.equal(index.list(supersededState).length,1,'superseded base aliases are hidden from normal Resource Index lists');
assert.equal(index.list(supersededState,{includeSuperseded:true}).length,2,'superseded aliases remain available for explicit inspection');
const reactivated=index.upsert(supersededState,{sourceId:'lifelink:quicklinks',sourceItemId:'saved-base',type:'quicklink',url:'https://mail.example/'});
assert.equal(reactivated.resource.supersededByRoute,undefined,'a live source reactivates a legacy base resource');
const refreshIsolationState={resources:[
 {id:'legacy-untracked',url:'https://legacy.example/saved',title:'Saved before source indexing',availability:'available',sourceObservations:[]},
 {id:'other-source-resource',url:'https://other.example/saved',title:'Other source saved item',availability:'available',sourceObservations:[{key:'other-source:item',sourceId:'other-source',status:'present'}]}
],resourceIndex:{sources:{}}};
index.syncSource(refreshIsolationState,'edge-profile-1','bookmark',[{id:'edge-item',title:'Edge bookmark',url:'https://edge.example/bookmark'}]);
assert.equal(refreshIsolationState.resources[0].availability,'available','refreshing one source must not mark legacy resources with no source observations as not detected');
assert.equal(refreshIsolationState.resources[1].availability,'available','refreshing one source must not alter resources observed only by another source');

const legacyState={resources:[{id:'legacy-resource-42',url:'https://legacy.example/guide',title:'Saved guide',bubbleIds:['bubble-old'],taskIds:['task-old']}],bubbles:[]};
const legacy=index.upsert(legacyState,{sourceId:'task-links',sourceItemId:'task-old-link',type:'task-link',title:'Updated guide',url:'https://legacy.example/guide'});
assert.equal(legacy.resource.id,'legacy-resource-42','URL reconciliation must preserve a pre-index resource ID');
assert.equal(legacyState.resources.length,1,'legacy URL matches must update the existing resource instead of creating a duplicate');
assert.deepEqual(Array.from(legacy.resource.bubbleIds),['bubble-old'],'legacy Bubble relationships must survive source reconciliation');
assert.deepEqual(Array.from(legacy.resource.taskIds),['task-old'],'legacy task relationships must survive source reconciliation');
console.log('LifeLink Resource Index reconciliation tests passed.');
const appHtml = fs.readFileSync('index.html','utf8');
assert.ok(appHtml.includes("if(U.appTab==='resources')"),'Apps must expose a first-class Resource Index tab');
assert.ok(appHtml.includes('resourceadd:()=>'),'users must be able to add resources manually');
assert.ok(appHtml.includes('resourcelink:()=>') && appHtml.includes('resourceunlink:()=>'),'users must be able to manage resource-to-Bubble links');
assert.ok(appHtml.includes('resourcerename:()=>'),'users must be able to rename indexed resources');
assert.ok(appHtml.includes('function lifeLinkSyncResourceIndexSources('),'Resource Index must reconcile approved browser bookmarks/history, quicklinks and installed PWA sources');
assert.ok(appHtml.includes('index.syncSource(S,sourceId,snapshot.type,snapshot.items)'),'source snapshots must use non-destructive reconciliation');
assert.ok(appHtml.includes('lifeLinkBrowserVaultIsUnlocked()'),'locked Browser Vault must not be treated as an empty source snapshot');
assert.ok(appHtml.includes("index.markSourceUnavailable(S,id,'vault-locked')"),'locking the Browser Vault must mark imported browser observations unavailable without clearing resources');
assert.ok(appHtml.includes('app.isPwa&&(app.startUrl||app.url)'),'installed PWAs must be indexed from their native startUrl field');
assert.ok(appHtml.includes("index.markSourceUnavailable(S,'windows:installed-pwas','desktop-unavailable')"),'the installed PWA source must become unavailable when the desktop host is disconnected instead of displaying stale availability');
console.log('LifeLink Resource Index in-app management regressions passed.');