(function(root,factory){
'use strict';
const api=factory();
if(typeof module==='object'&&module.exports)module.exports=api;
if(root)root.LifeLinkUIState=api.create({window:root,document:root.document});
})(typeof window!=='undefined'?window:globalThis,function(){
'use strict';
const VERSION=1,PREFIX='lifelink.ui-state.v1:',MAX_BYTES=90000,MAX_FIELDS=700;
const SENSITIVE=/password|passwd|secret|token|api.?key|client.?secret|authorization|cookie|credential|verifier|oauth.?state/i;
const SKIP=new Set(['password','file','hidden','submit','button','reset','image']);
function create(options){
 options=options||{};
 const host=options.window||(typeof window!=='undefined'?window:null);
 const doc=options.document||(host&&host.document);
 let storage=options.storage||null;
 if(!storage&&host){try{storage=host.localStorage}catch(_){storage=null}}
 const getAccount=options.getAccount||(()=>{try{return storage&&storage.getItem('lifelink.currentEmail')||'local'}catch(_){return'local'}});
 let activeRoute=null,timer=null,restoring=false,bound=false;
 const pendingReplacements=new WeakMap(),scheduledReplacements=new WeakSet(),memorySnapshots=new Map();
 function routeName(value){const raw=String(value||(host&&host.location&&host.location.hash)||'#/home');const m=raw.match(/^#\/?([^/?#]+)/)||raw.match(/^([a-z][a-z0-9_-]*)/i);return m?m[1].toLowerCase():'auth'}
 function keyForRoute(route){return PREFIX+encodeURIComponent(String(getAccount()||'local').trim().toLowerCase().slice(0,254))+':'+encodeURIComponent(routeName(route))}
 function pathFor(el,scope){const parts=[];let node=el;while(node&&node!==scope){const p=node.parentElement;if(!p)return'';const same=Array.from(p.children).filter(x=>x.tagName===node.tagName);parts.unshift(node.tagName.toLowerCase()+':'+same.indexOf(node));node=p}return node===scope?'path:'+parts.join('/') :''}
 function keyFor(el,scope){if(el.id)return'id:'+el.id;const names=['data-ui-key','data-a','data-i','data-k','data-r','data-tab','data-id','name','aria-label'];const vals=names.filter(n=>el.hasAttribute&&el.hasAttribute(n)).map(n=>n+'='+String(el.getAttribute(n)).slice(0,160));return vals.length?'attr:'+vals.join('|'):pathFor(el,scope)}
 function sensitive(el){const type=String(el.type||'').toLowerCase(),name=[el.name,el.id,el.getAttribute&&el.getAttribute('autocomplete'),el.getAttribute&&el.getAttribute('data-sensitive')].filter(Boolean).join(' ');return SKIP.has(type)||SENSITIVE.test(name)||!!(el.closest&&el.closest('#login-form,#signup-form,#supabase-password-form,[data-no-ui-persist]'))}
 function collect(scope){
  const snap={version:VERSION,fields:[],disclosures:[],states:[],scroll:[],scopeScrollTop:Math.min(1000000,Math.max(0,Number(scope.scrollTop)||0))};
  for(const el of Array.from(scope.querySelectorAll('*'))){
   if(snap.fields.length+snap.disclosures.length+snap.states.length+snap.scroll.length>=MAX_FIELDS)break;
   const key=keyFor(el,scope);if(!key)continue;
   if(el.tagName==='DETAILS')snap.disclosures.push({key,open:!!el.open});
   if(/^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName)&&!sensitive(el)){
    const type=String(el.type||'').toLowerCase(),item={key,tag:el.tagName.toLowerCase(),type};
    if(type==='checkbox'||type==='radio')item.checked=!!el.checked;
    else if(el.tagName==='SELECT'&&el.multiple)item.values=Array.from(el.selectedOptions||[]).map(x=>x.value).slice(0,100);
    else item.value=String(el.value==null?'':el.value).slice(0,8000);
    snap.fields.push(item);
   }
   const attrs={};['aria-expanded','aria-selected','aria-pressed','aria-current'].forEach(n=>{if(el.hasAttribute&&el.hasAttribute(n))attrs[n]=el.getAttribute(n)});
   const classState=['on','active','selected','is-active','is-selected','collapsed','is-collapsed','expanded','open'].filter(name=>el.classList&&el.classList.contains(name));
   if(classState.length)attrs.__classes=classState;
   if(Object.keys(attrs).length)snap.states.push({key,attrs});
   if(el.scrollTop>0&&el.scrollHeight>el.clientHeight+2)snap.scroll.push({key,top:Math.min(1000000,Math.max(0,el.scrollTop))});
  }
  const focused=doc&&doc.activeElement;if(focused&&scope.contains&&scope.contains(focused)&&!sensitive(focused)){snap.focusKey=keyFor(focused,scope);try{const start=focused.selectionStart,end=focused.selectionEnd;if(Number.isInteger(start)&&Number.isInteger(end))snap.selection={start,end,direction:focused.selectionDirection||'none'}}catch(_){}}
  snap.windowScroll=host?Math.min(1000000,Math.max(0,Number(host.scrollY)||0)):0;
  return snap;
 }
 function write(route,snap){if(!snap)return false;const routeKey=keyForRoute(route);memorySnapshots.set(routeKey,snap);if(!storage)return false;try{let raw=JSON.stringify(snap);if(raw.length>MAX_BYTES){snap.fields=snap.fields.slice(-250);snap.disclosures=snap.disclosures.slice(-250);snap.states=snap.states.slice(-250);snap.scroll=snap.scroll.slice(-100);raw=JSON.stringify(snap)}storage.setItem(keyForRoute(route),raw);return true}catch(_){return false}}
 function read(route){const routeKey=keyForRoute(route);if(memorySnapshots.has(routeKey))return memorySnapshots.get(routeKey);try{const x=JSON.parse(storage&&storage.getItem(routeKey)||'null');return x&&x.version===VERSION&&Array.isArray(x.fields)?x:null}catch(_){return null}}
 function elements(scope){const map=new Map();for(const el of Array.from(scope.querySelectorAll('*'))){const k=keyFor(el,scope);if(k&&!map.has(k))map.set(k,el)}return map}
 function capture(route){if(restoring||!doc||!storage)return false;const scope=doc.querySelector('main');if(!scope)return false;const target=route||activeRoute||routeName();return write(target,collect(scope))}
 function restoreScope(scope,snap,restoreWindow){
  if(!scope||!snap)return false;
  restoring=true;
  try{const map=elements(scope);
   for(const x of snap.disclosures||[]){const el=map.get(x.key);if(el&&el.tagName==='DETAILS')el.open=!!x.open}
   for(const x of snap.fields||[]){const el=map.get(x.key);if(!el||sensitive(el))continue;if(x.type==='checkbox'||x.type==='radio')el.checked=!!x.checked;else if(el.tagName==='SELECT'&&el.multiple&&Array.isArray(x.values))Array.from(el.options).forEach(o=>o.selected=x.values.includes(o.value));else if(typeof x.value==='string')el.value=x.value}
   for(const x of snap.states||[]){const el=map.get(x.key);if(el){Object.keys(x.attrs||{}).filter(n=>n!=='__classes').forEach(n=>el.setAttribute(n,x.attrs[n]));if(Array.isArray(x.attrs&&x.attrs.__classes)){['on','active','selected','is-active','is-selected','collapsed','is-collapsed','expanded','open'].forEach(n=>el.classList&&el.classList.remove(n));x.attrs.__classes.forEach(n=>el.classList&&el.classList.add(n))}}}
   for(const x of snap.scroll||[]){const el=map.get(x.key);if(el)el.scrollTop=x.top}
   if(Number.isFinite(Number(snap.scopeScrollTop)))scope.scrollTop=Number(snap.scopeScrollTop);
   if(snap.focusKey){const focused=map.get(snap.focusKey);if(focused&&typeof focused.focus==='function'){try{focused.focus({preventScroll:true})}catch(_){}if(snap.selection&&typeof focused.setSelectionRange==='function'){try{focused.setSelectionRange(snap.selection.start,snap.selection.end,snap.selection.direction)}catch(_){}}}}
   if(restoreWindow&&host&&host.scrollTo)host.scrollTo(0,Number(snap.windowScroll)||0);
  }finally{restoring=false}return true;
 }
 function restore(route){
  const scope=doc&&doc.querySelector('main'),snap=read(route);
  if(!scope||!snap){if(host&&host.scrollTo)host.scrollTo(0,0);return false}
  return restoreScope(scope,snap,true);
 }
 function installInnerHTMLGuard(){
  const proto=host&&host.Element&&host.Element.prototype;
  if(!proto||proto.__lifeLinkUiStateGuard)return;
  const descriptor=Object.getOwnPropertyDescriptor(proto,'innerHTML');
  if(!descriptor||!descriptor.get||!descriptor.set)return;
  Object.defineProperty(proto,'innerHTML',{
   configurable:descriptor.configurable,enumerable:descriptor.enumerable,
   get:descriptor.get,
   set(value){
    const main=doc&&doc.querySelector('main');
    const inside=!!(main&&this!==main&&doc&&doc.body&&doc.body.contains(this)&&!(this.closest&&this.closest('#modal-card,#toast,#ll-startup-screen'))&&activeRoute);
    const snapshot=inside?(pendingReplacements.get(this)||collect(this)):null;
    descriptor.set.call(this,value);
    if(snapshot){pendingReplacements.delete(this);restoreScope(this,snapshot,false);schedule()}
   }
  });
  const replaceChildren=proto.replaceChildren;
  if(typeof replaceChildren==='function'){
   Object.defineProperty(proto,'replaceChildren',{configurable:true,writable:true,value:function(){
    const main=doc&&doc.querySelector('main');
    const inside=!!(main&&this!==main&&doc&&doc.body&&doc.body.contains(this)&&!(this.closest&&this.closest('#modal-card,#toast,#ll-startup-screen'))&&activeRoute);
    const snapshot=inside?(pendingReplacements.get(this)||collect(this)):null;
    const result=replaceChildren.apply(this,arguments);
    if(snapshot){pendingReplacements.set(this,snapshot);if(!scheduledReplacements.has(this)){scheduledReplacements.add(this);Promise.resolve().then(()=>{scheduledReplacements.delete(this);const pending=pendingReplacements.get(this);if(pending){pendingReplacements.delete(this);restoreScope(this,pending,false);schedule()}})}}
    return result;
   }});
  }
  Object.defineProperty(proto,'__lifeLinkUiStateGuard',{value:true,configurable:false});
 }
 function beforeRender(){if(activeRoute)capture(activeRoute)}
 function afterRender(route){activeRoute=routeName(route);restore(activeRoute)}
 function schedule(){if(restoring||!activeRoute)return;if(timer)clearTimeout(timer);timer=setTimeout(()=>{timer=null;capture(activeRoute)},180)}
 function bind(){if(bound||!doc||!host)return;bound=true;['input','change','toggle'].forEach(t=>doc.addEventListener(t,schedule,true));doc.addEventListener('click',schedule,true);doc.addEventListener('scroll',schedule,true);host.addEventListener('pagehide',()=>{if(activeRoute)capture(activeRoute)});host.addEventListener('beforeunload',()=>{if(activeRoute)capture(activeRoute)});host.addEventListener('scroll',schedule,{passive:true})}
 bind();
 installInnerHTMLGuard();
 return{beforeRender,afterRender,capture,setRoute(route){activeRoute=routeName(route)},flush(){if(timer){clearTimeout(timer);timer=null}return capture(activeRoute)},read,restore,getActiveRoute(){return activeRoute}};
}
return{create,version:VERSION};
});
