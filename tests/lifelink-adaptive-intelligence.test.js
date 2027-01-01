const fs=require('node:fs');
const vm=require('node:vm');
const assert=require('node:assert/strict');
const source=fs.readFileSync('lifelink-adaptive-intelligence.js','utf8');
const window={URL};
vm.runInNewContext(source,{window,globalThis:window,URL,Math,Date});
const api=window.LifeLinkAdaptiveIntelligence;
const state={aiOrganizer:{}};
api.ensure(state);
assert.equal(state.aiOrganizer.approvalMode,'review','new and legacy accounts default to review-before-apply');
assert.equal(api.canAutoApply(state,'task-create'),false);
const deniedStage=api.stage(state,{kind:'task-create',fingerprint:'denied-source',title:'Denied',sourceIds:['denied-mail'],sources:[{id:'denied-mail',kind:'email',service:'Google Gmail',title:'Unapproved mail'}]},900);
assert.equal(deniedStage.reason,'source-not-permitted','the proposal engine itself must reject unapproved source context');
state.aiOrganizer.contextPermissions.googleGmail=true;
const staged=api.stage(state,{kind:'task-create',fingerprint:'task:create:1',title:'Submit assignment',rationale:'A clear obligation was found.',brief:'Prepare and submit the assignment.',priority:'High',due:'2027-01-12',dueEvidence:'The deadline is Friday 9 January.',confidence:.91,sourceIds:['mail:1'],sources:[{id:'mail:1',kind:'email',service:'Google Gmail',title:'Assignment request',url:'https://mail.example/message/1?access_token=secret'}]},1000);
assert.equal(staged.ok,true);
assert.equal(staged.duplicate,false);
assert.equal(staged.item.status,'pending');
assert.equal(staged.item.dueEvidence,'The deadline is Friday 9 January.','deadline evidence must remain visible in the review record');
assert.equal(staged.item.sources[0].url,'https://mail.example/message/1');
assert.equal(Object.hasOwn(staged.item.sources[0],'text'),false,'the review queue must not retain full connector message bodies');
assert.equal(api.pending(state).length,1);
const duplicate=api.stage(state,{kind:'task-create',fingerprint:'task:create:1',title:'Submit assignment',sourceIds:['mail:1'],sources:[{id:'mail:1',kind:'email',service:'Google Gmail',title:'Assignment request'}]},1100);
assert.equal(duplicate.duplicate,true,'repeated source analysis must not create duplicate review cards');
assert.equal(duplicate.item.id,staged.item.id);
assert.equal(api.resolve(state,staged.item.id,'approved',1200),true);
assert.equal(api.resolve(state,staged.item.id,'rejected',1300),false,'resolved proposals cannot be resolved twice');
assert.equal(api.pending(state).length,0);
assert.equal(api.resolve(state,'missing','approved'),false);
state.aiOrganizer.approvalMode='automatic';
assert.equal(api.canAutoApply(state,'task-create'),true);
assert.equal(api.canAutoApply(state,'task-update'),true);
assert.equal(api.canAutoApply(state,'task-complete'),false,'task completion remains approval-gated by default');
state.aiOrganizer.autoCompleteEnabled=true;
assert.equal(api.canAutoApply(state,'task-complete'),true,'completion automation requires its own explicit opt-in');

const context={aiOrganizer:{pendingConnectorSources:[{id:'gmail-1',service:'Google Gmail',kind:'email'},{id:'drive-1',service:'Google Drive',kind:'file'},{id:'browser-1',service:'Browser Vault',kind:'browser-visit'}]}};
const permissions=api.contextPermissions(context);
assert.equal(permissions.lifeLinkTasks,true);
assert.equal(permissions.lifeLinkCalendar,true);
assert.equal(permissions.taskOutcomes,true);
assert.equal(permissions.googleGmail,false,'connected account content must not be AI context without explicit opt-in');
assert.equal(permissions.googleDrive,false);
assert.equal(permissions.microsoftMail,false);
assert.equal(permissions.browserMetadata,false);
assert.equal(api.sourceAllowed(context,{service:'Google Gmail',kind:'email'}),false);
assert.equal(api.sourceAllowed(context,{service:'LifeLink Calendar',kind:'event'}),true);
assert.equal(context.aiOrganizer.pendingConnectorSources.length,0,'legacy queued connector content must be purged when its source permission defaults to off');
assert.equal(api.setContextPermission(context,'googleGmail',true),true);
assert.equal(api.setContextPermission(context,'googleDrive',true),true);
context.aiOrganizer.pendingConnectorSources=[{id:'gmail-1',service:'Google Gmail',kind:'email'},{id:'drive-1',service:'Google Drive',kind:'file'}];
assert.equal(api.sourceAllowed(context,{service:'Google Gmail',kind:'email'}),true);
const revocable=api.stage(context,{kind:'task-create',fingerprint:'revocable-gmail-proposal',title:'Review email',sourceIds:['gmail-pending'],sources:[{id:'gmail-pending',kind:'email',service:'Google Gmail',title:'New email'}]},1500);
assert.equal(revocable.ok,true);
assert.equal(api.pending(context).length,1);
assert.equal(api.setContextPermission(context,'googleGmail',false),true);
assert.equal(revocable.item.status,'rejected','revoking a source must reject its pending proposals');
assert.equal(api.pending(context).length,0,'revoked-source proposals must no longer be actionable');
assert.equal(api.sourceAllowed(context,{service:'Google Gmail',kind:'email'}),false);
assert.equal(api.sourcePermissionKey({service:'Browser · Edge',kind:'browser-page'}),'pageIntelligence','saved page content must not inherit passive browser metadata permission');
assert.equal(api.sourcePermissionKey({service:'Browser · Edge',kind:'browser-visit'}),'browserMetadata');
assert.equal(context.aiOrganizer.pendingConnectorSources.some(item=>item.id==='gmail-1'),false,'revoking access must clear queued content from that source');
assert.equal(context.aiOrganizer.pendingConnectorSources.some(item=>item.id==='drive-1'),true,'revoking one category must not clear another enabled category');
assert.equal(api.setContextPermission(context,'unknown',true),false);

assert.equal(api.safeUrl('javascript:alert(1)'), '');
assert.equal(api.safeUrl('https://user:pass@example.com/'), '');
const limited={aiOrganizer:{approvalMode:'review',pendingApprovals:[],contextPermissions:{googleGmail:true}}};
for(let i=0;i<100;i++)assert.equal(api.stage(limited,{kind:'task-create',fingerprint:'unique-'+i,sourceIds:['s'+i],sources:[{id:'s'+i,kind:'email',service:'Google Gmail',title:'Source '+i}],title:'Task '+i},2000+i).ok,true);
assert.equal(api.stage(limited,{kind:'task-create',fingerprint:'overflow',sourceIds:['overflow'],sources:[{id:'overflow',kind:'email',service:'Google Gmail',title:'Overflow'}]},3000).reason,'queue-full','the review queue must be bounded');
const mixed={aiOrganizer:{pendingApprovals:Array.from({length:160},(_,i)=>({id:'resolved-'+i,kind:'task-create',status:'approved'})).concat([{id:'old-pending',kind:'task-create',status:'pending'}])}};
api.ensure(mixed);
assert.ok(mixed.aiOrganizer.pendingApprovals.some(item=>item.id==='old-pending'),'history compaction must never discard unresolved proposals');
const index=fs.readFileSync('index.html','utf8');
assert.ok(index.includes('function aiOrganiserApplyProposal(item)'), 'AI task mutations must flow through one approval-aware apply function');
assert.ok(index.includes('currentSourceHashes[source.id]!==source.hash') && index.includes('A source changed after this suggestion was prepared'), 'proposals must be revalidated against the latest source hash before approval');
assert.ok(index.includes('if(sources.some(source=>!aiOrganiserSourceAllowed(source)))'), 'applying a queued suggestion must re-check current source permissions');
const explicitCalendarFeedback = index.slice(index.indexOf('const explicitCalendarFeedback='), index.indexOf('const passiveCalendarFeedback='));
const passiveCalendarFeedback = index.slice(index.indexOf('const passiveCalendarFeedback='), index.indexOf('const taskFeedback='));
assert.ok(explicitCalendarFeedback.includes('aiOrganiserSourceAllowed({service:item.service||"LifeLink Calendar",kind:"event"})'), 'explicit calendar feedback must respect the originating calendar permission');
assert.ok(passiveCalendarFeedback.includes('aiOrganiserSourceAllowed({service:item.service||"LifeLink Calendar",kind:"event"})'), 'passive calendar feedback must respect the originating calendar permission');
assert.ok(index.includes('manager?manager.pending(S).slice().reverse():[]'), 'every pending proposal must remain visible in the review queue');
assert.ok(index.includes('Review before applying') && index.includes('Automatically complete confirmed submissions'));
assert.ok(index.includes('Context access') && index.includes('data-ai-context='));
assert.ok(['googleGmail','googleTasks','googleCalendar','googleDrive','microsoftMail','microsoftCalendar','microsoftTasks','microsoftTeams','microsoftFiles','microsoftContacts','microsoftOneNote','browserMetadata','pageIntelligence','lifeLinkTasks','lifeLinkCalendar','taskOutcomes'].every(key=>index.includes('aiOrganiserContextEnabled("'+key+'")')||index.includes('aiOrganiserContextEnabled(key)')), 'each context category must be permission-gated before AI ingestion');
assert.ok(index.includes('data-a="aiapprovalaccept"') && index.includes('data-a="aiapprovalreject"'));
assert.ok(index.includes('Review task changes') && index.includes('Review task details') && index.includes('Review completion evidence'), 'the user must be able to inspect the complete proposed task changes and evidence before approval');
assert.ok(index.includes('item.dueEvidence'), 'exact deadline evidence must be visible in task review details');
assert.equal(index.includes('No pending changes.'), false, 'the empty review queue must not add grey helper copy');
const worker=fs.readFileSync('service-worker.js','utf8');
assert.ok(worker.includes('lifelink-adaptive-intelligence.js'),'the adaptive approval policy must be available offline');

const chatContextStart=index.indexOf('function aiCrossChatContext(){');
const chatContextEnd=index.indexOf('function aiSystemPrompt(){',chatContextStart);
const learningStart=index.indexOf('function aiLearningPromptText(){');
const learningEnd=index.indexOf('function learnExplicitPreference(',learningStart);
assert.ok(chatContextStart>=0&&chatContextEnd>chatContextStart&&learningStart>=0&&learningEnd>learningStart,'AI context permission functions must remain independently testable');
const contextFunctions=index.slice(chatContextStart,chatContextEnd)+'\n'+index.slice(learningStart,learningEnd);
const contextVm={S:{p:{aiHistory:true,aiCrossChatContext:false},chats:[{id:'old',title:'Earlier project',msgs:[{role:'user',text:'Remember the resource plan'}]},{id:'active',title:'Current',msgs:[{role:'user',text:'Current chat must not be included'}]}],aiLearning:{enabled:false,memories:[{text:'Private old preference'}],feedback:[]}},aiChatId:'active'};
vm.runInNewContext(contextFunctions,contextVm);
assert.equal(contextVm.aiCrossChatContext(),'Cross-chat context is disabled.','saved chats must not be shared with new chats without a separate opt-in');
assert.equal(contextVm.aiLearningPromptText(),'Personal learning is disabled.','disabling adaptive learning must stop sending previously saved memories to the model');
contextVm.S.p.aiCrossChatContext=true;
assert.match(contextVm.aiCrossChatContext(),/Remember the resource plan/,'explicit cross-chat opt-in should make recent saved chat context available');
assert.doesNotMatch(contextVm.aiCrossChatContext(),/Current chat must not be included/,'the active chat must not be duplicated as cross-chat context');
contextVm.S.p.aiHistory=false;
assert.equal(contextVm.aiCrossChatContext(),'Cross-chat context is disabled.','disabling chat history must also disable cross-chat context');
contextVm.S.p.aiHistory=true;
contextVm.S.aiLearning.enabled=true;
assert.match(contextVm.aiLearningPromptText(),/Private old preference/,'enabled adaptive learning may use saved preferences');
assert.ok(index.includes('aiCrossChatContext:false')&&index.includes('Share recent saved chats as AI context (up to six chats)'));
assert.ok(index.includes("aiHistory:'b',aiCrossChatContext:'b'"));


const resourceFnStart=index.indexOf('function aiRelevantResourceContext(query){');
const resourceFnEnd=index.indexOf('function aiCrossChatContext(){',resourceFnStart);
assert.ok(resourceFnStart>=0&&resourceFnEnd>resourceFnStart,'query-scoped Resource Index context must be implemented');
const resourceFn=index.slice(resourceFnStart,resourceFnEnd);
const resourceVm={
  S:{p:{aiResourceContext:true},tasks:[{id:'task-1',n:1,title:'Biology assignment'}],events:[],bubbles:[{id:'bubble-1',title:'Biology work'}],chats:[{id:'current',msgs:[{role:'user',text:'older saved message'}]}]},
  window:{
    LifeLinkResourceIndex:{ensure(){},list(){return[
      {id:'resource-1',title:'Biology reading list',type:'document',sourceTypes:['browser'],taskIds:['task-1'],eventIds:[],bubbleIds:['bubble-1']},
      {id:'resource-2',title:'Math formula sheet',type:'document',sourceTypes:['drive'],taskIds:[],eventIds:[],bubbleIds:[]}
    ]}},
    LifeLinkResourceGraph:{relatedTo(_state,id){return id==='resource-1'?[{resource:{id:'resource-2',title:'Math formula sheet'}}]:[]}}
  }
};
resourceVm.aiChatId='current';resourceVm.U={chat:[{role:'user',text:'biology reading assignment'}]};
vm.runInNewContext(resourceFn,resourceVm);
const relevantResources=resourceVm.aiRelevantResourceContext('biology assignment reading');
assert.match(relevantResources,/resourceId:resource-1/);
assert.match(resourceVm.aiRelevantResourceContext('open that'),/resourceId:resource-1/,'follow-up requests should reuse the current chat context for local resource retrieval');
assert.match(relevantResources,/Biology assignment/);
assert.match(relevantResources,/Biology work/);
assert.match(relevantResources,/bubbleId:bubble-1/);
assert.match(relevantResources,/resourceId:resource-2/);
assert.match(relevantResources,/Math formula sheet/);
assert.doesNotMatch(relevantResources,/https?:\/\//,'Resource Index context must not expose resource URLs to the model');
resourceVm.S.p.aiResourceContext=false;
assert.equal(resourceVm.aiRelevantResourceContext('biology assignment reading'),'','resource context must remain off until the user opts in');
assert.ok(index.includes('const resourceContext=aiRelevantResourceContext(displayText)'));
assert.ok(index.includes('add("resource:"+resource.id,"Resource"')&&index.includes("if(kind==='resource')"),'opted-in workspace search must surface and open Resource Index entries');
assert.ok(index.includes('Use relevant Resource Index items as AI context'));
assert.ok(index.includes("case 'open_resource':") && index.includes('Resource Index: open_resource{resourceId}'), 'AI must be able to open an exact, opted-in Resource Index item without receiving its URL in the prompt');

console.log('LifeLink Adaptive Intelligence approval and authority-policy tests passed.');
