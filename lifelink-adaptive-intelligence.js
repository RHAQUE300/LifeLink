/* LifeLink Adaptive Intelligence — proposal lifecycle and user-authority policy. */
(function(root){
  'use strict';
  const MAX_PENDING=100,MAX_HISTORY=160;
  const clean=(value,max=500)=>String(value==null?'':value).replace(/\s+/g,' ').trim().slice(0,max);
  const unique=values=>Array.from(new Set((Array.isArray(values)?values:[]).map(value=>String(value||'')).filter(Boolean))).slice(0,20);
  function safeUrl(value){
    try{
      const url=new URL(String(value||''));
      if(!['http:','https:'].includes(url.protocol)||url.username||url.password)return '';
      for(const key of Array.from(url.searchParams.keys()))if(/token|secret|password|session|auth|authorization|api.?key|signature|(^|_)key$/i.test(key))url.searchParams.delete(key);
      const fragment=decodeURIComponent(url.hash.slice(1));
      if(/(?:^|[&;])(?:access[_-]?token|id[_-]?token|refresh[_-]?token|token|secret|password|session|code|auth|key)=/i.test(fragment))url.hash='';
      return url.href;
    }catch(_){return '';}
  }
  function ensure(state){
    if(!state||typeof state!=='object')return null;
    if(!state.aiOrganizer||typeof state.aiOrganizer!=='object'||Array.isArray(state.aiOrganizer))state.aiOrganizer={};
    const ai=state.aiOrganizer;
    if(!Array.isArray(ai.pendingApprovals))ai.pendingApprovals=[];
    if(!['review','automatic'].includes(ai.approvalMode))ai.approvalMode='review';
    ai.autoCompleteEnabled=ai.autoCompleteEnabled===true;
    const valid=ai.pendingApprovals.filter(item=>item&&typeof item==='object'&&item.id&&['task-create','task-update','task-complete'].includes(item.kind)&&['pending','approved','rejected'].includes(item.status));
    const waiting=valid.filter(item=>item.status==='pending'),history=valid.filter(item=>item.status!=='pending').slice(-MAX_HISTORY);
    ai.pendingApprovals=[...history,...waiting];
    return ai;
  }
  function stage(state,input,now=Date.now()){
    const ai=ensure(state);
    if(!ai||!input||!['task-create','task-update','task-complete'].includes(input.kind))return {ok:false,reason:'invalid-proposal'};
    const kind=input.kind,requestedSourceIds=unique(input.sourceIds);
    if(!requestedSourceIds.length)return {ok:false,reason:'missing-sources'};
    const sources=(Array.isArray(input.sources)?input.sources:[]).slice(0,8).map(source=>({
      id:clean(source&&source.id,240),kind:clean(source&&source.kind,60),
      service:clean(source&&source.service,100),title:clean(source&&source.title,180),
      when:clean(source&&source.when,80),url:safeUrl(source&&source.url),hash:clean(source&&source.hash,80)
    })).filter(source=>source.id&&requestedSourceIds.includes(source.id));
    const sourceIds=Array.from(new Set(sources.map(source=>source.id)));
    if(!sourceIds.length)return {ok:false,reason:'missing-sources'};
    if(sources.some(source=>!sourceAllowed(state,source)))return {ok:false,reason:'source-not-permitted'};
    const fingerprint=clean(input.fingerprint||[kind,clean(input.taskId,120),sourceIds.slice().sort().join('|'),clean(input.title,120)].join(':'),600);
    const duplicate=ai.pendingApprovals.find(item=>item&&item.status==='pending'&&item.fingerprint===fingerprint);
    if(duplicate)return {ok:true,duplicate:true,item:duplicate};
    if(ai.pendingApprovals.filter(item=>item&&item.status==='pending').length>=MAX_PENDING)return {ok:false,reason:'queue-full'};
    const item={
      id:'ai-approval-'+now.toString(36)+'-'+Math.random().toString(36).slice(2,9),
      kind,status:'pending',fingerprint,createdAt:now,taskId:clean(input.taskId,120),
      title:clean(input.title,120),rationale:clean(input.rationale,500),
      brief:String(input.brief||'').slice(0,3000),
      priority:['High','Medium','Low'].includes(input.priority)?input.priority:'Medium',
      due:/^\d{4}-\d{2}-\d{2}$/.test(String(input.due||''))?String(input.due):'',
      dueEvidence:clean(input.dueEvidence,420),
      steps:(Array.isArray(input.steps)?input.steps:[]).slice(0,4).map(step=>clean(step,180)).filter(Boolean),
      evidence:clean(input.evidence,420),confidence:Math.max(0,Math.min(1,Number(input.confidence)||0)),
      sourceIds,sources,
      before:{brief:String(input.before&&input.before.brief||'').slice(0,3000),due:clean(input.before&&input.before.due,20),priority:clean(input.before&&input.before.priority,20),source:clean(input.before&&input.before.source,200)}
    };
    ai.pendingApprovals.push(item);
    const waiting=ai.pendingApprovals.filter(entry=>entry.status==='pending'),history=ai.pendingApprovals.filter(entry=>entry.status!=='pending').slice(-MAX_HISTORY);
    ai.pendingApprovals=[...history,...waiting];
    return {ok:true,duplicate:false,item};
  }
  function pending(state){const ai=ensure(state);return ai?ai.pendingApprovals.filter(item=>item.status==='pending').slice().sort((a,b)=>Number(a.createdAt)-Number(b.createdAt)):[];}
  function get(state,id){const ai=ensure(state);return ai?ai.pendingApprovals.find(item=>String(item.id)===String(id)&&item.status==='pending')||null:null;}
  function resolve(state,id,decision,now=Date.now()){
    const item=get(state,id);if(!item||!['approved','rejected'].includes(decision))return false;
    item.status=decision;item.resolvedAt=now;delete item.lastError;return true;
  }
  const CONTEXT_DEFAULTS={lifeLinkTasks:true,lifeLinkCalendar:true,taskOutcomes:true,googleGmail:false,googleTasks:false,googleCalendar:false,googleDrive:false,microsoftMail:false,microsoftCalendar:false,microsoftTasks:false,microsoftTeams:false,microsoftFiles:false,microsoftContacts:false,microsoftOneNote:false,browserMetadata:false,pageIntelligence:false};
  function contextPermissions(state){
    const ai=ensure(state);if(!ai)return {};
    if(!ai.contextPermissions||typeof ai.contextPermissions!=='object'||Array.isArray(ai.contextPermissions))ai.contextPermissions={};
    Object.entries(CONTEXT_DEFAULTS).forEach(([key,value])=>{if(typeof ai.contextPermissions[key]!=='boolean')ai.contextPermissions[key]=value});
    if(Array.isArray(ai.pendingConnectorSources))ai.pendingConnectorSources=ai.pendingConnectorSources.filter(source=>{const key=sourcePermissionKey(source);return !!key&&ai.contextPermissions[key]===true;});
    return ai.contextPermissions;
  }
  function contextEnabled(state,key){return Object.prototype.hasOwnProperty.call(CONTEXT_DEFAULTS,key)&&contextPermissions(state)[key]===true;}
  function sourcePermissionKey(source){
    const service=String(source&&source.service||'').toLowerCase(),kind=String(source&&source.kind||'').toLowerCase();
    if(service==='google gmail')return'googleGmail';if(service==='google tasks')return'googleTasks';if(service==='google calendar')return'googleCalendar';if(service==='google drive')return'googleDrive';
    if(service==='outlook'||service==='microsoft 365 outlook')return'microsoftMail';if(service==='outlook calendar'||service==='microsoft 365 calendar')return'microsoftCalendar';
    if(service==='microsoft to do')return'microsoftTasks';if(service==='microsoft teams')return'microsoftTeams';if(service==='microsoft onedrive'||service==='microsoft excel')return'microsoftFiles';
    if(service==='microsoft outlook contacts')return'microsoftContacts';if(service==='microsoft onenote')return'microsoftOneNote';
    if(service==='lifelink page engine'||kind==='page-intelligence'||kind==='browser-page')return'pageIntelligence';if(service==='lifelink calendar')return'lifeLinkCalendar';if(kind.startsWith('browser-'))return'browserMetadata';
    return null;
  }
  function sourceAllowed(state,source){const key=sourcePermissionKey(source);return !!key&&contextEnabled(state,key);}
  function setContextPermission(state,key,enabled){
    if(!Object.prototype.hasOwnProperty.call(CONTEXT_DEFAULTS,key))return false;
    const ai=ensure(state);if(!ai)return false;
    contextPermissions(state)[key]=!!enabled;
    if(!enabled){
      if(Array.isArray(ai.pendingConnectorSources))ai.pendingConnectorSources=ai.pendingConnectorSources.filter(source=>sourcePermissionKey(source)!==key);
      ai.pendingApprovals.forEach(item=>{
        if(item&&item.status==='pending'&&(Array.isArray(item.sources)?item.sources:[]).some(source=>sourcePermissionKey(source)===key)){
          item.status='rejected';item.resolvedAt=Date.now();item.lastError='Source permission was revoked.';
        }
      });
    }
    return true;
  }
  function canAutoApply(state,kind){const ai=ensure(state);if(!ai||ai.approvalMode!=='automatic')return false;return kind!=='task-complete'||ai.autoCompleteEnabled===true;}
  root.LifeLinkAdaptiveIntelligence={ensure,stage,pending,get,resolve,canAutoApply,safeUrl,contextPermissions,contextEnabled,sourcePermissionKey,sourceAllowed,setContextPermission};
})(typeof window!=='undefined'?window:globalThis);
