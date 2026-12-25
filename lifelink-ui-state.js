(function(root,factory){
'use strict';
const api=factory();
if(typeof module==='object'&&module.exports)module.exports=api;
if(root)root.LifeLinkUIState=api.create({window:root,document:root.document});
})(typeof window!=='undefined'?window:globalThis,function(){
'use strict';
const VERSION=2,PREFIX='lifelink.ui-state.v2:',MAX_BYTES=90000,MAX_FIELDS=700;
const SENSITIVE=/password|passwd|passphrase|recovery.?code|backup.?code|mfa.?code|security.?code|verification.?code|one.?time.?code|one.?time.?password|totp|secret|token|api.?key|client.?secret|authorization|cookie|credential|verifier|oauth.?state|private.?key|access.?key|refresh.?token|session.?key|redirect.?url|authorization.?code|oauth.?callback|callback.?url|(?:^|[^a-z])otp(?:[^a-z]|$)|(?:^|[^a-z])pin(?:[^a-z]|$)|bearer/i;
const SKIP=new Set(['password','file','hidden','submit','button','reset','image']);
const STATE_CLASSES=['on','active','selected','is-active','is-selected','collapsed','is-collapsed','expanded','open'];
const STATE_ATTRIBUTES=['aria-expanded','aria-selected','aria-pressed','aria-current'];
function create(options){
 options=options||{};
 const host=options.window||(typeof window!=='undefined'?window:null);
 const doc=options.document||(host&&host.document);
 let storage=options.storage||null;
 if(!storage&&host){try{storage=host.localStorage}catch(_){storage=null}}
 const getAccount=options.getAccount||(()=>{try{return storage&&storage.getItem('lifelink.currentEmail')||'local'}catch(_){return'local'}});
 let activeRoute=null,activeAccount=accountValue(),timer=null,restoring=false,bound=false;
 const pendingReplacements=new WeakMap(),scheduledReplacements=new WeakSet(),memorySnapshots=new Map(),dirtyFields=new WeakSet();
 function accountValue(){try{return String(getAccount()||'local').trim().toLowerCase().slice(0,320)||'local'}catch(_){return'local'}}
 function hashAccount(value){return[2166136261,2246822519,3266489917,668265263].map(seed=>{let h=seed;for(let i=0;i<value.length;i++){h^=value.charCodeAt(i);h=Math.imul(h,16777619)}return(h>>>0).toString(36)}).join('-')}
 function routeName(value){
  const raw=String(value||(host&&host.location&&host.location.hash)||'#/home');
  const hash=raw.startsWith('#')?raw.slice(1):raw;
  const path=hash.split('?')[0].split('#')[0];
  const clean=path.replace(/^\/+|\/+$/g,'').toLowerCase();
  return clean&&/^[a-z0-9_-]+(?:\/[a-z0-9_-]+)*$/.test(clean)?clean:'home';
 }
 function keyForRoute(route,account){return PREFIX+hashAccount(account==null?activeAccount:String(account))+':'+routeName(route)}
 function identity(el){
  if(el.id)return'id:'+String(el.id);
  const names=['data-ui-key','data-a','data-i','data-k','data-r','data-tab','data-id','name','aria-label'];
  const vals=names.filter(n=>el.hasAttribute&&el.hasAttribute(n)).map(n=>n+'='+String(el.getAttribute(n)).slice(0,160));
  return vals.length?'attr:'+el.tagName.toLowerCase()+':'+vals.join('|'):'';
 }
 function pathFor(el,scope){
  const parts=[];let node=el;
  while(node&&node!==scope){
   const p=node.parentElement;if(!p)return'';
   const same=Array.from(p.children||[]).filter(x=>x.tagName===node.tagName);
   parts.unshift(node.tagName.toLowerCase()+':'+same.indexOf(node));node=p;
  }
  return node===scope?'path:'+parts.join('/'):'';
 }
 function keyFor(el,scope){
  const base=identity(el);if(!base)return pathFor(el,scope);
  if(base.startsWith('id:'))return base;
  const path=pathFor(el,scope);
  return path?base+'|'+path:base;
 }
 function sensitive(el){
  const type=String(el.type||'').toLowerCase();
  const autocomplete=String(el.getAttribute&&el.getAttribute('autocomplete')||'').toLowerCase();
  const placeholder=String(el.getAttribute&&el.getAttribute('placeholder')||'');
  const metadata=[el.name,el.id,autocomplete,placeholder,el.getAttribute&&el.getAttribute('data-sensitive'),el.getAttribute&&el.getAttribute('data-secret')].filter(Boolean).join(' ');
  const sensitiveAutocomplete=/(^|\s)(current-password|new-password|one-time-code|cc-number|cc-csc|cc-exp|cc-exp-month|cc-exp-year)(\s|$)/.test(autocomplete);
  const authMaterial=/(?:[?&#](?:code|state|access_token|refresh_token|id_token)=|(?:^|\s)Bearer\s+[A-Za-z0-9._~-]+)/i.test(String(el.value||''));
  return SKIP.has(type)||SENSITIVE.test(metadata)||sensitiveAutocomplete||authMaterial||
   !!(el.hasAttribute&&(el.hasAttribute('data-sensitive')||el.hasAttribute('data-secret')))||
   !!(el.closest&&el.closest('#login-form,#signup-form,#supabase-password-form,[data-no-ui-persist],[data-sensitive],[data-secret]'));
 }
 function collect(scope){
  const snap={version:VERSION,fields:[],disclosures:[],states:[],scroll:[],scopeScrollTop:Math.min(1000000,Math.max(0,Number(scope.scrollTop)||0))};
  for(const el of Array.from(scope.querySelectorAll('*'))){
   if(snap.fields.length+snap.disclosures.length+snap.states.length+snap.scroll.length>=MAX_FIELDS)break;
   const key=keyFor(el,scope);if(!key)continue;
   if(el.tagName==='DETAILS')snap.disclosures.push({key,open:!!el.open});
   if(/^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName)&&!sensitive(el)&&(dirtyFields.has(el)||(el.hasAttribute&&el.hasAttribute('data-ui-persist')))){
    const type=String(el.type||'').toLowerCase(),item={key,tag:el.tagName.toLowerCase(),type};
    if(type==='checkbox'||type==='radio')item.checked=!!el.checked;
    else if(el.tagName==='SELECT'&&el.multiple)item.values=Array.from(el.selectedOptions||[]).map(x=>x.value).slice(0,100);
    else item.value=String(el.value==null?'':el.value).slice(0,8000);
    snap.fields.push(item);
   }
   const attrs={};STATE_ATTRIBUTES.forEach(n=>{if(el.hasAttribute&&el.hasAttribute(n))attrs[n]=el.getAttribute(n)});
   const classState=STATE_CLASSES.filter(name=>el.classList&&el.classList.contains(name));
   if(classState.length)attrs.__classes=classState;
   if(Object.keys(attrs).length)snap.states.push({key,attrs});
   if(el.scrollTop>0&&el.scrollHeight>el.clientHeight+2)snap.scroll.push({key,top:Math.min(1000000,Math.max(0,el.scrollTop))});
  }
  const focused=doc&&doc.activeElement;
  if(focused&&scope.contains&&scope.contains(focused)&&!sensitive(focused)){
   snap.focusKey=keyFor(focused,scope);
   try{const start=focused.selectionStart,end=focused.selectionEnd;if(Number.isInteger(start)&&Number.isInteger(end))snap.selection={start,end,direction:focused.selectionDirection||'none'}}catch(_){}
  }
  snap.windowScroll=host?Math.min(1000000,Math.max(0,Number(host.scrollY)||0)):0;
  return snap;
 }
 function write(route,snap,account){
  if(!snap)return false;
  const routeKey=keyForRoute(route,account);memorySnapshots.set(routeKey,snap);
  if(!storage)return false;
  try{
   let raw=JSON.stringify(snap);
   if(raw.length>MAX_BYTES){
    const compact={...snap,fields:snap.fields.slice(-250),disclosures:snap.disclosures.slice(-250),states:snap.states.slice(-250),scroll:snap.scroll.slice(-100)};
    raw=JSON.stringify(compact);
   }
   if(raw.length>MAX_BYTES)return false;
   storage.setItem(routeKey,raw);return true;
  }catch(_){return false}
 }
 function validSnapshot(x){
  if(!x||typeof x!=='object'||Array.isArray(x)||x.version!==VERSION)return false;
  const arrays=[x.fields,x.disclosures,x.states,x.scroll];
  if(arrays.some(value=>!Array.isArray(value))||arrays.reduce((sum,value)=>sum+value.length,0)>MAX_FIELDS)return false;
  const validKey=item=>item&&typeof item==='object'&&!Array.isArray(item)&&typeof item.key==='string'&&item.key.length>0&&item.key.length<=1200;
  if(!x.fields.every(item=>validKey(item)&&['input','textarea','select'].includes(item.tag)&&typeof item.type==='string'&&(
   item.type==='checkbox'||item.type==='radio'?typeof item.checked==='boolean':
   item.tag==='select'&&item.values!==undefined?Array.isArray(item.values)&&item.values.length<=100&&item.values.every(value=>typeof value==='string'&&value.length<=8000):
   typeof item.value==='string'&&item.value.length<=8000)))return false;
  if(!x.disclosures.every(item=>validKey(item)&&typeof item.open==='boolean'))return false;
  if(!x.states.every(item=>validKey(item)&&item.attrs&&typeof item.attrs==='object'&&!Array.isArray(item.attrs)&&
   Object.keys(item.attrs).every(name=>name==='__classes'?
    Array.isArray(item.attrs[name])&&item.attrs[name].length<=STATE_CLASSES.length&&item.attrs[name].every(value=>STATE_CLASSES.includes(value)):
    STATE_ATTRIBUTES.includes(name)&&typeof item.attrs[name]==='string'&&item.attrs[name].length<=200)))return false;
  if(!x.scroll.every(item=>validKey(item)&&typeof item.top==='number'&&Number.isFinite(item.top)&&item.top>=0&&item.top<=1000000))return false;
  for(const value of [x.scopeScrollTop,x.windowScroll])if(value!==undefined&&!(typeof value==='number'&&Number.isFinite(value)&&value>=0&&value<=1000000))return false;
  if(x.focusKey!==undefined&&(typeof x.focusKey!=='string'||x.focusKey.length>1200))return false;
  if(x.selection!==undefined&&(!x.selection||typeof x.selection!=='object'||!Number.isInteger(x.selection.start)||!Number.isInteger(x.selection.end)||
   x.selection.start<0||x.selection.end<0||x.selection.start>1000000||x.selection.end>1000000||!['none','forward','backward'].includes(x.selection.direction)))return false;
  return true;
 }
 function read(route,account){
  const routeKey=keyForRoute(route,account);
  if(memorySnapshots.has(routeKey))return memorySnapshots.get(routeKey);
  try{const x=JSON.parse(storage&&storage.getItem(routeKey)||'null');return validSnapshot(x)?x:null}catch(_){return null}
 }
 function elements(scope){
  const map=new Map();
  for(const el of Array.from(scope.querySelectorAll('*'))){const k=keyFor(el,scope);if(k&&!map.has(k))map.set(k,el)}
  return map;
 }
 function capture(route){
  if(restoring||!doc)return false;
  const scope=doc.querySelector('main');if(!scope)return false;
  return write(route||activeRoute||routeName(),collect(scope),activeAccount);
 }
 function restoreScope(scope,snap,restoreWindow){
  if(!scope||!snap)return false;
  restoring=true;
  try{
   const map=elements(scope);
   for(const x of snap.disclosures||[]){const el=map.get(x.key);if(el&&el.tagName==='DETAILS')el.open=!!x.open}
   for(const x of snap.fields||[]){
    const el=map.get(x.key);if(!el||sensitive(el)||el.tagName.toLowerCase()!==x.tag||String(el.type||'').toLowerCase()!==x.type)continue;
    if(x.type==='checkbox'||x.type==='radio')el.checked=!!x.checked;
    else if(el.tagName==='SELECT'&&el.multiple&&Array.isArray(x.values)){
     const valid=new Set(Array.from(el.options||[]).map(o=>o.value));
     Array.from(el.options||[]).forEach(o=>o.selected=valid.has(o.value)&&x.values.includes(o.value));
    }else if(typeof x.value==='string'){
     if(el.tagName!=='SELECT'||Array.from(el.options||[]).some(o=>o.value===x.value)){el.value=x.value}
    }
    dirtyFields.add(el);
   }
   for(const x of snap.states||[]){
    const el=map.get(x.key);
    if(el){
     Object.keys(x.attrs||{}).filter(n=>STATE_ATTRIBUTES.includes(n)).forEach(n=>el.setAttribute(n,x.attrs[n]));
     if(Array.isArray(x.attrs&&x.attrs.__classes)){
      STATE_CLASSES.forEach(n=>el.classList&&el.classList.remove(n));
      x.attrs.__classes.filter(n=>STATE_CLASSES.includes(n)).forEach(n=>el.classList&&el.classList.add(n));
     }
    }
   }
   for(const x of snap.scroll||[]){const el=map.get(x.key);if(el)el.scrollTop=x.top}
   if(Number.isFinite(Number(snap.scopeScrollTop)))scope.scrollTop=Number(snap.scopeScrollTop);
   if(snap.focusKey){
    const focused=map.get(snap.focusKey);
    if(focused&&typeof focused.focus==='function'){
     try{focused.focus({preventScroll:true})}catch(_){}
     if(snap.selection&&typeof focused.setSelectionRange==='function'){try{focused.setSelectionRange(snap.selection.start,snap.selection.end,snap.selection.direction)}catch(_){}}
    }
   }
   if(restoreWindow&&host&&host.scrollTo)host.scrollTo(0,Number(snap.windowScroll)||0);
  }finally{restoring=false}
  return true;
 }
 function restore(route){
  const scope=doc&&doc.querySelector('main'),snap=read(route,activeAccount);
  if(!scope||!snap)return false
  return restoreScope(scope,snap,true);
 }
 function insideMain(element){
  const main=doc&&doc.querySelector('main');
  const inMain=!!(main&&element!==main&&main.contains(element));
  const inOverlay=['#modal-backdrop','#modal-card','#island-body','#island','#browser-modal','#lpe-native-view','#smart-break-panel','#af-main']
   .some(selector=>{const node=doc&&doc.querySelector(selector);return !!(node&&(element===node||node.contains(element)))})||
   !!(doc&&typeof doc.querySelectorAll==='function'&&Array.from(doc.querySelectorAll('[role="dialog"],dialog')).some(node=>node===element||node.contains(element)));
  return !!((inMain||inOverlay)&&doc&&doc.body&&doc.body.contains(element)&&
   !(element.closest&&element.closest('#toast,#ll-startup-screen'))&&activeRoute);
 }
 function insideMutationParent(element){
  const main=doc&&doc.querySelector('main');
  const inMain=!!(main&&(element===main||main.contains(element)));
  const inOverlay=['#modal-backdrop','#modal-card','#island-body','#island','#browser-modal','#lpe-native-view','#smart-break-panel','#af-main']
   .some(selector=>{const node=doc&&doc.querySelector(selector);return !!(node&&(element===node||node.contains(element)))})||
   !!(doc&&typeof doc.querySelectorAll==='function'&&Array.from(doc.querySelectorAll('[role="dialog"],dialog')).some(node=>node===element||node.contains(element)));
  return !!((inMain||inOverlay)&&doc&&doc.body&&doc.body.contains(element)&&
   !(element.closest&&element.closest('#toast,#ll-startup-screen'))&&activeRoute);
 }
 function installDomGuards(){
  const proto=host&&host.Element&&host.Element.prototype;
  if(!proto||proto.__lifeLinkUiStateGuard)return;
  const descriptor=Object.getOwnPropertyDescriptor(proto,'innerHTML');
  if(!descriptor||!descriptor.get||!descriptor.set)return;
  Object.defineProperty(proto,'innerHTML',{
   configurable:descriptor.configurable,enumerable:descriptor.enumerable,get:descriptor.get,
   set(value){
    const inside=insideMain(this);
    const snapshot=inside?(pendingReplacements.get(this)||collect(this)):null;
    descriptor.set.call(this,value);
    if(snapshot){pendingReplacements.delete(this);restoreScope(this,snapshot,false);schedule()}
   }
  });
  const replaceChildren=proto.replaceChildren;
  if(typeof replaceChildren==='function'){
   Object.defineProperty(proto,'replaceChildren',{configurable:true,writable:true,value:function(){
    const inside=insideMain(this),snapshot=inside?(pendingReplacements.get(this)||collect(this)):null;
    const result=replaceChildren.apply(this,arguments);
    if(snapshot){
     pendingReplacements.set(this,snapshot);
     if(!scheduledReplacements.has(this)){
      scheduledReplacements.add(this);
      Promise.resolve().then(()=>{
       scheduledReplacements.delete(this);
       const pending=pendingReplacements.get(this);
       if(pending){pendingReplacements.delete(this);restoreScope(this,pending,false);schedule()}
      });
     }
    }
    return result;
   }});
  }
  const replaceChild=proto.replaceChild;
  if(typeof replaceChild==='function'){
   Object.defineProperty(proto,'replaceChild',{configurable:true,writable:true,value:function(newChild,oldChild){
    const inside=insideMain(this),snapshot=inside?(pendingReplacements.get(this)||collect(this)):null;
    const result=replaceChild.call(this,newChild,oldChild);
    if(snapshot){
     pendingReplacements.set(this,snapshot);
     if(!scheduledReplacements.has(this)){
      scheduledReplacements.add(this);
      Promise.resolve().then(()=>{
       scheduledReplacements.delete(this);
       const pending=pendingReplacements.get(this);
       if(pending){pendingReplacements.delete(this);restoreScope(this,pending,false);schedule()}
      });
     }
    }
    return result;
   }});
  }
  const outerDescriptor=Object.getOwnPropertyDescriptor(proto,'outerHTML');
  if(outerDescriptor&&outerDescriptor.get&&outerDescriptor.set&&outerDescriptor.configurable){
   Object.defineProperty(proto,'outerHTML',{configurable:outerDescriptor.configurable,enumerable:outerDescriptor.enumerable,get:outerDescriptor.get,set(value){
    const parent=this.parentElement;
    const inside=!!(parent&&insideMutationParent(parent));
    const snapshot=inside?collect(parent):null;
    outerDescriptor.set.call(this,value);
    if(snapshot&&parent.isConnected!==false){Promise.resolve().then(()=>{if(parent.isConnected!==false){restoreScope(parent,snapshot,false);schedule()}})}
   }});
  }
  ['replaceWith','insertAdjacentHTML','insertAdjacentElement','remove'].forEach(method=>{
   const original=proto[method];if(typeof original!=='function')return;
   Object.defineProperty(proto,method,{configurable:true,writable:true,value:function(){
    const parent=(method==='insertAdjacentHTML'||method==='insertAdjacentElement')&&/^(?:afterbegin|beforeend)$/i.test(String(arguments[0]))?this:this.parentElement;
    const inside=!!(parent&&insideMutationParent(parent));
    const snapshot=inside?collect(parent):null;
    const result=original.apply(this,arguments);
    if(snapshot){Promise.resolve().then(()=>{if(parent.isConnected!==false){restoreScope(parent,snapshot,false);schedule()}})}
    return result;
   }});
  });
  Object.defineProperty(proto,'__lifeLinkUiStateGuard',{value:true,configurable:false});
 }
 function beforeRender(){if(activeRoute)capture(activeRoute)}
 function afterRender(route){
  activeAccount=accountValue();
  activeRoute=routeName(route);
  restore(activeRoute);
 }
 function markDirty(event){
  const target=event&&event.target;
  if(target&&/^(INPUT|TEXTAREA|SELECT)$/.test(target.tagName||'')&&!sensitive(target))dirtyFields.add(target);
  schedule();
 }
 function schedule(){
  if(restoring||!activeRoute)return;
  if(timer)clearTimeout(timer);
  timer=setTimeout(()=>{timer=null;capture(activeRoute)},180);
 }
 function bind(){
  if(bound||!doc||!host)return;
  bound=true;
  ['input','change','toggle'].forEach(t=>doc.addEventListener(t,markDirty,true));
  doc.addEventListener('click',schedule,true);
  doc.addEventListener('scroll',schedule,true);
  doc.addEventListener('visibilitychange',()=>{if(doc.visibilityState==='hidden'&&activeRoute)capture(activeRoute)});
  host.addEventListener('pagehide',()=>{if(activeRoute)capture(activeRoute)});
  host.addEventListener('beforeunload',()=>{if(activeRoute)capture(activeRoute)});
  host.addEventListener('scroll',schedule,{passive:true});
 }
 bind();
 try{installDomGuards()}catch(error){try{host&&host.console&&host.console.warn('LifeLink UI-state DOM guards could not be installed:',error)}catch(_){}}
 return{
  beforeRender,afterRender,capture,setRoute(route){activeRoute=routeName(route);activeAccount=accountValue()},
  flush(){if(timer){clearTimeout(timer);timer=null}return capture(activeRoute)},
  read,restore,getActiveRoute(){return activeRoute},getActiveAccount(){return activeAccount},
  destroy(){if(timer)clearTimeout(timer);timer=null}
 };
}
return{create,version:VERSION};
});