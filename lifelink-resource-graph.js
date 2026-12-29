/* LifeLink Resource Graph: explainable, non-destructive resource relationships. */
(function(root){
'use strict';
const stop=new Set(['about','after','also','and','app','from','have','home','into','more','page','site','that','the','this','with','your','www','http','https','com','org','net','html','index']);
const unique=values=>Array.from(new Set(values.filter(Boolean).map(String)));
const hash=value=>{let h=2166136261;for(const c of String(value)){h^=c.charCodeAt(0);h=Math.imul(h,16777619)}return(h>>>0).toString(36)};
const key=(a,b)=>[String(a),String(b)].sort().join('|');
function ensure(state){if(!state||!Array.isArray(state.resources))return false;if(!state.resourceIndex||typeof state.resourceIndex!=='object')state.resourceIndex={version:1,sources:{}};if(!Array.isArray(state.resourceIndex.relations))state.resourceIndex.relations=[];return true}
function words(resource){let path='';try{path=new URL(resource.url).pathname}catch(_){}return unique((String(resource.title||'')+' '+path).toLowerCase().split(/[^a-z0-9]+/).filter(x=>x.length>=4&&!stop.has(x))).slice(0,12)}
function overlap(a,b){const right=new Set(b||[]),common=(a||[]).filter(x=>right.has(x));const union=new Set([...(a||[]),...(b||[])]);return{common,score:union.size?common.length/union.size:0}}
function relationResources(state,relation){return(relation.resourceIds||[]).map(id=>state.resources.find(r=>r&&String(r.id)===String(id))).filter(Boolean)}
function reconcile(state){
 if(!ensure(state))return{changed:false,suggested:0,accepted:0};
 const resources=state.resources.filter(r=>r&&r.id&&r.url).slice(0,400);
 const signature=hash(resources.map(r=>[r.id,r.title,r.url,(r.taskIds||[]).slice().sort().join(','),(r.eventIds||[]).slice().sort().join(','),(r.bubbleIds||[]).slice().sort().join(',')].join('~')).sort().join('||'));
 if(state.resourceIndex.relationsSignature===signature)return{changed:false,suggested:state.resourceIndex.relations.filter(r=>r.status==='suggested').length,accepted:state.resourceIndex.relations.filter(r=>r.status==='accepted').length};
 const previous=new Map(state.resourceIndex.relations.map(r=>[r.key||key(...(r.resourceIds||[])),r]));
 const candidates=new Map();
 const pair=(a,b)=>{if(!a||!b||String(a.id)===String(b.id))return null;const k=key(a.id,b.id);if(!candidates.has(k))candidates.set(k,{key:k,resourceIds:[String(a.id),String(b.id)].sort(),reasons:[],score:0});return candidates.get(k)};
 const addGroups=(groups,score,reason)=>{for(const group of groups.values()){if(group.length<2||group.length>40)continue;for(let i=0;i<group.length;i++)for(let j=i+1;j<group.length;j++){const p=pair(group[i],group[j]);if(p){p.score=Math.max(p.score,score);p.reasons.push(reason)}}}};
 const task=new Map(),event=new Map(),bubble=new Map(),tokens=new Map();
 const add=(map,id,r)=>{if(!id)return;if(!map.has(String(id)))map.set(String(id),[]);map.get(String(id)).push(r)};
 resources.forEach(r=>{(r.taskIds||[]).forEach(id=>add(task,id,r));(r.eventIds||[]).forEach(id=>add(event,id,r));(r.bubbleIds||[]).forEach(id=>add(bubble,id,r));words(r).forEach(token=>add(tokens,token,r))});
 addGroups(task,.95,'Linked to the same task');addGroups(event,.94,'Linked to the same calendar event');addGroups(bubble,.82,'Already attached to the same Focus Bubble');
 for(const group of tokens.values()){if(group.length<2||group.length>24)continue;for(let i=0;i<group.length;i++)for(let j=i+1;j<group.length;j++)pair(group[i],group[j])}
 const next=[];
 for(const p of candidates.values()){
  const [a,b]=p.resourceIds.map(id=>resources.find(r=>String(r.id)===id));if(!a||!b)continue;
  const taskEvidence=overlap(a.taskIds,b.taskIds).common,eventEvidence=overlap(a.eventIds,b.eventIds).common,bubbleEvidence=overlap(a.bubbleIds,b.bubbleIds).common;
  const similarity=overlap(words(a),words(b)).score;
  let hostA='',hostB='';try{hostA=new URL(a.url).hostname.toLowerCase().replace(/^www\./,'')}catch(_){}try{hostB=new URL(b.url).hostname.toLowerCase().replace(/^www\\./,'')}catch(_){}
  if(taskEvidence.length)p.reasons.push('Linked to the same task');
  if(eventEvidence.length)p.reasons.push('Linked to the same calendar event');
  if(bubbleEvidence.length)p.reasons.push('Already attached to the same Focus Bubble');
  let score=Math.max(p.score,taskEvidence.length ? 0.95 : 0,eventEvidence.length ? 0.94 : 0,bubbleEvidence.length ? 0.82 : 0);
  if(!score&&similarity>=.42&&hostA&&hostA===hostB){score=.68;p.reasons.push('Similar titles and paths on the same website')}
  else if(!score&&similarity>=.58){score=.66;p.reasons.push('Similar resource titles and paths')}
  if(score<.65)continue;
  const old=previous.get(p.key),high=taskEvidence.length||eventEvidence.length||bubbleEvidence.length;
  p.id=old?.id||'relation:'+hash(p.key);p.score=score;p.confidence=score>=.82?'high':'review';
  p.reasons=unique(p.reasons);p.status=old?.status==='dismissed'?'dismissed':old?.status==='accepted'?'accepted':old?.status==='suggested'?'suggested':high?'accepted':'suggested';
  p.source=old?.source==='manual'?'manual':'inferred';p.createdAt=old?.createdAt||Date.now();p.updatedAt=Date.now();p.stale=false;next.push(p);
 }
 previous.forEach((r,k)=>{if(next.some(x=>x.key===k))return;if(r.source==='manual'||r.status==='dismissed'||r.status==='accepted')next.push({...r,stale:true})});
 const changed=JSON.stringify(state.resourceIndex.relations)!==JSON.stringify(next)||state.resourceIndex.relationsSignature!==signature;
 state.resourceIndex.relations=next;state.resourceIndex.relationsSignature=signature;
 return{changed,suggested:next.filter(r=>r.status==='suggested'&&!r.stale).length,accepted:next.filter(r=>r.status==='accepted').length};
}
function relatedTo(state,resourceId){if(!state?.resourceIndex?.relations)return[];return state.resourceIndex.relations.filter(r=>r.status==='accepted'&&(r.resourceIds||[]).map(String).includes(String(resourceId))).map(relation=>({relation,resource:relationResources(state,relation).find(r=>String(r.id)!==String(resourceId))})).filter(x=>x.resource)}
function suggestions(state){if(!state?.resourceIndex?.relations)return[];return state.resourceIndex.relations.filter(r=>r.status==='suggested'&&!r.stale).map(relation=>({relation,resources:relationResources(state,relation)}))}
function accept(state,id){const r=state?.resourceIndex?.relations?.find(x=>String(x.id)===String(id));if(!r)return false;r.status='accepted';r.reviewedAt=Date.now();r.updatedAt=Date.now();return true}
function dismiss(state,id){const r=state?.resourceIndex?.relations?.find(x=>String(x.id)===String(id));if(!r)return false;r.status='dismissed';r.reviewedAt=Date.now();r.updatedAt=Date.now();return true}
function link(state,aId,bId){if(!ensure(state)||String(aId)===String(bId))return false;const a=state.resources.find(r=>String(r.id)===String(aId)),b=state.resources.find(r=>String(r.id)===String(bId));if(!a||!b)return false;const k=key(aId,bId),old=state.resourceIndex.relations.find(r=>r.key===k);if(old){old.status='accepted';old.source='manual';old.score=1;old.confidence='manual';old.stale=false;old.updatedAt=Date.now();return true}state.resourceIndex.relations.push({id:'relation:'+hash(k),key:k,resourceIds:[String(aId),String(bId)].sort(),score:1,confidence:'manual',reasons:['Linked manually'],status:'accepted',source:'manual',createdAt:Date.now(),updatedAt:Date.now(),stale:false});return true}
function unlink(state,id){if(!state?.resourceIndex?.relations)return false;const i=state.resourceIndex.relations.findIndex(r=>String(r.id)===String(id));if(i<0)return false;const r=state.resourceIndex.relations[i];if(r.source==='manual')state.resourceIndex.relations.splice(i,1);else{r.status='dismissed';r.reviewedAt=Date.now();r.updatedAt=Date.now()}return true}
root.LifeLinkResourceGraph={reconcile,relatedTo,suggestions,accept,dismiss,link,unlink};
})(typeof window!=='undefined'?window:globalThis);
