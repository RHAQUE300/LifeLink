/* LifeLink Resource Index: stable resource identity and non-destructive source reconciliation. */
(function(root){
'use strict';
const text=(v,n=500)=>String(v==null?'':v).replace(/\s+/g,' ').trim().slice(0,n);
const decodeFragment=value=>{
 let decoded=String(value||'');
 for(let i=0;i<2;i++){try{const next=decodeURIComponent(decoded);if(next===decoded)break;decoded=next;}catch(_){break;}}
 return decoded.replace(/\+/g,' ');
};
const fragmentHasCredential=value=>{
 const fragment=decodeFragment(value);
 return fragment.split(/[&;]/).some(part=>{
  const key=part.split('=')[0].split('?').pop().split('/').pop().replace(/^!+/,'').trim().toLowerCase();
  return /^(?:access[_-]?token|id[_-]?token|refresh[_-]?token|oauth[_-]?token|token|secret|client[_-]?secret|password|passwd|session|sessionid|signature|sig|key|api[_-]?key|code|auth|authorization|auth_token)$/i.test(key);
 });
};
const routeFragment=value=>{
 const fragment=decodeFragment(value);
 return !fragment.startsWith(':~:')&&(fragment.startsWith('!')||fragment.includes('/')||fragment.includes('='));
};
const safeUrl=value=>{try{const u=new URL(String(value||'').trim());if(!['http:','https:'].includes(u.protocol)||u.username||u.password)return '';const fragment=u.hash.slice(1);if(!fragment||fragmentHasCredential(fragment)||!routeFragment(fragment))u.hash='';return u.href;}catch(_){return '';}};
const hash=value=>{let h=2166136261;for(const c of String(value)){h^=c.charCodeAt(0);h=Math.imul(h,16777619);}return(h>>>0).toString(36);};
const unique=values=>Array.from(new Set((Array.isArray(values)?values:[]).filter(Boolean).map(String)));
function ensure(state){
 if(!state||typeof state!=='object')return false;
 if(!Array.isArray(state.resources))state.resources=[];
 if(!state.resourceIndex||typeof state.resourceIndex!=='object'||Array.isArray(state.resourceIndex))state.resourceIndex={version:1,sources:{}};
 if(!state.resourceIndex.sources||typeof state.resourceIndex.sources!=='object'||Array.isArray(state.resourceIndex.sources))state.resourceIndex.sources={};
 state.resourceIndex.version=1;return true;
}
function find(state,url){return state.resources.find(r=>r&&(r.canonicalUrl===url||safeUrl(r.url)===url))||null;}
function availability(resource){
 const observations=Array.isArray(resource?.sourceObservations)?resource.sourceObservations:[];
 if(observations.some(item=>item&&item.status==='present'))return 'available';
 if(observations.some(item=>item&&item.status==='source-unavailable'))return 'source-unavailable';
 return 'not-detected';
}
function upsert(state,input){
 if(!ensure(state)||!input)return null;
 const url=safeUrl(input.url||input.href);if(!url)return null;
 const sourceId=text(input.sourceId||input.sourceRef||'manual',180),itemId=text(input.sourceItemId||input.id||url,240),key=sourceId+':'+itemId;
 let r=find(state,url),changed=false,now=Date.now();
 if(r?.supersededByRoute){delete r.supersededByRoute;changed=true;}
 if(!r){r={id:'resource:'+hash(url),canonicalUrl:url,url,title:text(input.title,180)||new URL(url).hostname,type:text(input.type||'web',40),sourceRefs:[],sourceTypes:[],sourceObservations:[],taskIds:[],eventIds:[],bubbleIds:[],availability:'available',createdAt:now,updatedAt:now,acquisition:text(input.acquisition||'local-metadata',60)};state.resources.push(r);changed=true;}
 for(const k of ['sourceRefs','sourceTypes','sourceObservations','taskIds','eventIds','bubbleIds'])if(!Array.isArray(r[k]))r[k]=[];
 if(!r.sourceRefs.includes(key)){r.sourceRefs.push(key);changed=true;}
 const type=text(input.type||'web',40);if(type&&!r.sourceTypes.includes(type)){r.sourceTypes.push(type);changed=true;}
 let observation=r.sourceObservations.find(o=>o&&o.key===key);
 if(!observation){observation={key,sourceId,sourceItemId:itemId,type,status:'present',firstSeenAt:now,lastSeenAt:now};r.sourceObservations.push(observation);changed=true;}
 else{if(observation.status!=='present'){observation.status='present';changed=true;}observation.lastSeenAt=now;observation.type=type;}
 if(input.title&&!r.userEditedTitle&&(!r.title||r.title===new URL(url).hostname)){const title=text(input.title,180);if(title&&title!==r.title){r.title=title;changed=true;}}
 for(const [field,value] of [['taskIds',input.taskId],['eventIds',input.eventId]])if(value&&!r[field].includes(String(value))){r[field].push(String(value));changed=true;}
 if(r.availability!=='available'){r.availability='available';changed=true;}
 if(changed)r.updatedAt=now;
 const source=state.resourceIndex.sources[sourceId]||(state.resourceIndex.sources[sourceId]={id:sourceId,type,status:'connected',lastSyncAt:0,lastSuccessAt:0,itemCount:0});
 source.type=type;source.status='connected';
 return{resource:r,changed};
}
/* Full snapshots only: absence marks one source observation absent; it never deletes a resource or Bubble link. */
function syncSource(state,sourceId,type,items){
 if(!ensure(state)||!sourceId||!Array.isArray(items))return{ok:false,added:0,updated:0,missing:0};
 const id=text(sourceId,180);if(!id)return{ok:false,added:0,updated:0,missing:0};
 const before=new Set(state.resources.map(r=>r&&r.id).filter(Boolean)),seen=new Set();let accepted=0;
 items.forEach((item,i)=>{if(!item||!safeUrl(item.url||item.href))return;const itemId=text(item.sourceItemId||item.id||item.url||item.href||String(i),240);const result=upsert(state,{...item,url:item.url||item.href,sourceId:id,sourceItemId:itemId,type:text(item.type||type||'web',40)});if(result){seen.add(id+':'+itemId);accepted++;}});
 let missing=0,now=Date.now();
 state.resources.forEach(r=>{
  if(!r||!Array.isArray(r.sourceObservations))return;
  let affected=false;
  r.sourceObservations.forEach(o=>{
   if(o&&o.sourceId===id){
    affected=true;
    if(['present','source-unavailable'].includes(o.status)&&!seen.has(o.key)){o.status='absent';o.lastAbsentAt=now;r.updatedAt=now;missing++;}
   }
  });
  // Only recompute resources that have an observation from this snapshot source.
  if(affected)r.availability=availability(r);
 });
 const source=state.resourceIndex.sources[id]||(state.resourceIndex.sources[id]={id});source.type=text(type||source.type||'web',40);source.status='connected';source.lastSyncAt=now;source.lastSuccessAt=now;source.itemCount=accepted;
 const added=state.resources.filter(r=>r&&!before.has(r.id)).length;
 return{ok:true,added,updated:Math.max(0,accepted-added),missing};
}
function markSourceUnavailable(state,sourceId,reason){
 if(!ensure(state)||!sourceId)return false;const id=text(sourceId,180),now=Date.now();if(!id)return false;
 const source=state.resourceIndex.sources[id]||(state.resourceIndex.sources[id]={id});source.status=text(reason||'disconnected',40);source.lastCheckedAt=now;
 state.resources.forEach(r=>{
  if(!r||!Array.isArray(r.sourceObservations))return;
  let affected=false;
  r.sourceObservations.forEach(o=>{if(o&&o.sourceId===id){affected=true;if(o.status==='present'){o.status='source-unavailable';o.lastCheckedAt=now;r.updatedAt=now;}}});
  // A source outage must never change the availability of unrelated resources.
  // Recalculate only resources that actually have an observation from this source.
  if(affected)r.availability=availability(r);
 });
 return true;
}
function removeSourceObservation(state,sourceId,itemId){
 if(!ensure(state)||!sourceId||!itemId)return false;const key=text(sourceId,180)+':'+text(itemId,240);let changed=false,now=Date.now();
 state.resources.forEach(r=>{if(!r||!Array.isArray(r.sourceObservations))return;const o=r.sourceObservations.find(x=>x&&x.key===key);if(!o)return;o.status='absent';o.lastAbsentAt=now;r.availability=availability(r);r.updatedAt=now;changed=true;});
 return changed;
}
function list(state,options){if(!state||!Array.isArray(state.resources))return[];const o=options||{};return state.resources.filter(r=>{if(!r)return false;if(r.supersededByRoute&&!o.includeSuperseded)return false;if(o.availability&&r.availability!==o.availability)return false;if(o.sourceId&&!(r.sourceObservations||[]).some(x=>x&&x.sourceId===o.sourceId))return false;if(o.query&&!(String(r.title||'')+' '+String(r.url||'')).toLowerCase().includes(text(o.query,160).toLowerCase()))return false;return true;});}
root.LifeLinkResourceIndex={ensure,safeUrl,upsert,syncSource,markSourceUnavailable,removeSourceObservation,list};
})(typeof window!=='undefined'?window:globalThis);
