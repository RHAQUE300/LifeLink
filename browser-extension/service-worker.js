'use strict';
if (typeof importScripts === 'function') importScripts('vault.js');
const PAGE_SOURCE = 'lifelink-browser-runtime';
const MAX_RESULTS = 5000;
let unlockedKey = null;
let unlockedRecords = [];
let vaultSnapshot = null;
const safeHttpUrl = value => {
  const url = new URL(String(value || ''));
  if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password)
    throw new Error('Only HTTP and HTTPS addresses are supported.');
  return url.href;
};
const boundedText = (value, max=500) => String(value || '').slice(0,max);
function detectBrowserName() {
  const ua = String(globalThis.navigator?.userAgent || '');
  const brands = globalThis.navigator?.userAgentData?.brands || [];
  const brandNames = brands.map(item => String(item.brand || '')).join(' ');
  if (/Edg\//i.test(ua) || /Microsoft Edge/i.test(brandNames)) return 'Microsoft Edge';
  if (/OPR\//i.test(ua) || /Opera/i.test(brandNames)) return 'Opera';
  if (/Vivaldi/i.test(ua)) return 'Vivaldi';
  if (/Brave/i.test(ua)) return 'Brave';
  if (/Firefox\//i.test(ua)) return 'Mozilla Firefox';
  if (/Chrome\//i.test(ua) || /Google Chrome/i.test(brandNames)) return 'Google Chrome';
  return 'Chromium browser';
}
const extensionProfileName = 'Extension profile';
const requirePermission = async permission => {
  if (!await chrome.permissions.contains({permissions:[permission]}))
    throw new Error('Enable the ' + permission + ' permission in the LifeLink extension first.');
};
const requireHost = async url => {
  const parsed = new URL(url);
  if (!await chrome.permissions.contains({origins:[parsed.origin+'/*']}))
    throw new Error('Grant site access for ' + parsed.hostname + ' in the LifeLink extension permissions first.');
};
const bookmarkTree = nodes => (nodes || []).map(node => ({
  id:node.id, title:boundedText(node.title), url:node.url || null,
  parentId:node.parentId || null, index:node.index,
  children:node.children ? bookmarkTree(node.children) : []
}));
async function readSnapshot() {
  const saved = await chrome.storage.local.get('lifelinkVault');
  vaultSnapshot = saved.lifelinkVault || null;
  return vaultSnapshot;
}
async function persistVault() {
  if (!unlockedKey) throw new Error('Unlock the LifeLink vault first.');
  const previous = vaultSnapshot;
  const encrypted = await LifeLinkBrowserVault.seal(unlockedRecords, unlockedKey, previous);
  await chrome.storage.local.set({lifelinkVault:encrypted});
  vaultSnapshot = encrypted;
  return {recordCount:encrypted.recordCount,updatedAt:encrypted.updatedAt};
}
async function requireUnlocked() {
  if (!unlockedKey) throw new Error('Unlock the LifeLink vault with your passphrase first.');
}
function csvRows(text) {
  const rows=[];let row=[],field='',quoted=false;
  for(let i=0;i<text.length;i++){const c=text[i];
    if(quoted){if(c==='"'&&text[i+1]==='"'){field+='"';i++}else if(c==='"')quoted=false;else field+=c}
    else if(c==='"')quoted=true;
    else if(c===','){row.push(field);field=''}
    else if(c==='\n'){row.push(field);rows.push(row);row=[];field=''}
    else if(c!=='\r')field+=c;
  }
  row.push(field);if(row.some(Boolean))rows.push(row);
  if(quoted)throw new Error('The CSV has an unfinished quoted field.');
  return rows;
}
async function importCredentialCsv(csv) {
  await requireUnlocked();
  const rows=csvRows(String(csv||''));
  if(rows.length<2)throw new Error('The CSV has no credential rows.');
  const headers=rows.shift().map(x=>x.trim().toLowerCase());
  const pick=(row,names)=>{const i=headers.findIndex(h=>names.includes(h));return i<0?'':row[i]||''};
  const items=rows.slice(0,10000).map(row=>{
    const url=pick(row,['url','origin','website','login_uri']);
    return {kind:'credential',url, title:pick(row,['name','title','website'])||url,
      username:pick(row,['username','user name','login','email']),password:pick(row,['password']),
      notes:pick(row,['notes','note'])};
  }).filter(item=>item.url&&(item.username||item.password));
  if(!items.length)throw new Error('No usable credentials found. Include URL, username and password columns.');
  unlockedRecords=LifeLinkBrowserVault.mergeRecords(unlockedRecords,items);
  await persistVault();
  return {imported:items.length};
}
async function captureCookies(url) {
  await requireUnlocked(); await requirePermission('cookies'); await requireHost(url);
  const parsed=new URL(url);
  const cookies=await chrome.cookies.getAll({domain:parsed.hostname});
  const items=cookies.map(c=>({kind:'cookie',url:parsed.origin+'/',title:c.name,name:c.name,value:c.value,browser:detectBrowserName(),profile:extensionProfileName,
    domain:c.domain,path:c.path,secure:c.secure,httpOnly:c.httpOnly,hostOnly:!c.domain.startsWith('.'),
    session:c.session,sameSite:c.sameSite,expirationDate:c.expirationDate,storeId:c.storeId,
    partitionKey:c.partitionKey||undefined}));
  unlockedRecords=LifeLinkBrowserVault.mergeRecords(unlockedRecords,items);
  await persistVault();
  return {captured:items.length,host:parsed.hostname};
}
async function restoreCookies(url) {
  await requireUnlocked(); await requirePermission('cookies'); await requireHost(url);
  const parsed=new URL(url), items=unlockedRecords.filter(x=>x.kind==='cookie'&&
    (parsed.hostname===x.domain||parsed.hostname.endsWith('.'+x.domain)));
  let restored=0,failed=0;
  for(const item of items){
    try{
      const details={url:parsed.origin+(item.path||'/'),name:item.name,value:item.value,
        path:item.path||'/',secure:!!item.secure,httpOnly:!!item.httpOnly,
        sameSite:item.sameSite||'unspecified'};
      if(!item.hostOnly)details.domain='.'+item.domain;
      if(!item.session&&item.expirationDate)details.expirationDate=item.expirationDate;
      if(item.storeId)details.storeId=item.storeId;
      if(item.partitionKey)details.partitionKey=item.partitionKey;
      await chrome.cookies.set(details);restored++;
    }catch(_){failed++}
  }
  return {restored,failed,host:parsed.hostname};
}
async function findSiteTab(url) {
  const parsed=new URL(url);
  const tabs=await chrome.tabs.query({url:parsed.origin+'/*'});
  const tab=tabs.find(item=>{
    if(!Number.isInteger(item.id)||!item.url)return false;
    try{return new URL(item.url).origin===parsed.origin}catch(_){return false}
  });
  if(!tab)throw new Error('Open '+parsed.hostname+' in this browser profile first, then retry the site sync.');
  return tab;
}
async function readSiteStorage(tabId, origin) {
  const result=await chrome.scripting.executeScript({
    target:{tabId},
    func:async()=>{
      const localStorageItems=[];
      let bytes=0,skipped=0;
      try{
        for(let i=0;i<localStorage.length&&localStorageItems.length<500;i++){
          const key=localStorage.key(i);
          if(!key)continue;
          const value=localStorage.getItem(key)||'';
          const cost=(key.length+value.length)*2;
          if(key.length>2048||value.length>50000||bytes+cost>750000){skipped++;continue}
          localStorageItems.push({key,value});bytes+=cost;
        }
      }catch(_){ }
      let databases=[];
      try{
        if(typeof indexedDB.databases==='function'){
          databases=(await indexedDB.databases()).slice(0,80).map(db=>({name:String(db.name||'').slice(0,160),version:Number(db.version)||0}));
        }
      }catch(_){ }
      return {origin:location.origin,localStorage:localStorageItems,indexedDB:databases,localStorageBytes:bytes,skipped};
    }
  });
  const value=result?.[0]?.result;
  if(!value||value.origin!==origin)throw new Error('The active website storage origin changed. Refresh the page and try again.');
  return value;
}
async function captureSiteData(url) {
  await requireUnlocked();
  await requirePermission('cookies');await requirePermission('scripting');await requireHost(url);
  const parsed=new URL(url),tab=await findSiteTab(url),capturedAt=Date.now();
  const cookies=await chrome.cookies.getAll({url:parsed.origin+'/'}),storage=await readSiteStorage(tab.id,parsed.origin);
  const items=cookies.map(cookie=>({
    kind:'cookie',url:parsed.origin+'/',title:cookie.name,name:cookie.name,value:cookie.value,
    sourceBrowser:detectBrowserName(),sourceProfile:extensionProfileName,updatedAt:capturedAt,
    domain:cookie.domain,path:cookie.path,secure:cookie.secure,httpOnly:cookie.httpOnly,
    hostOnly:!cookie.domain.startsWith('.'),session:cookie.session,sameSite:cookie.sameSite,
    expirationDate:cookie.expirationDate,storeId:cookie.storeId,
    partitionKey:cookie.partitionKey||undefined
  }));
  const storageRecord={
    kind:'tab',id:'site-storage-'+parsed.origin+'-'+capturedAt,
    title:'Site data · '+parsed.hostname,url:parsed.origin+'/',folder:'Site data',
    sourceBrowser:detectBrowserName(),sourceProfile:extensionProfileName,updatedAt:capturedAt,
    metadata:{siteStorageVersion:1,origin:parsed.origin,capturedAt,localStorage:storage.localStorage,
      indexedDB:storage.indexedDB,localStorageBytes:storage.localStorageBytes,skippedStorageEntries:storage.skipped}
  };
  items.push(storageRecord);
  unlockedRecords=LifeLinkBrowserVault.mergeRecords(unlockedRecords,items);
  await persistVault();
  return {origin:parsed.origin,records:items,cookies:items.filter(item=>item.kind==='cookie').length,
    localStorageKeys:storage.localStorage.length,indexedDBDatabases:storage.indexedDB.length,
    skippedStorageEntries:storage.skipped,warning:'IndexedDB database names are inventoried, but arbitrary IndexedDB records, service workers and device-bound session data are not copied.'};
}
async function restoreSiteData(payload) {
  await requireUnlocked();
  await requirePermission('cookies');await requirePermission('scripting');
  const url=safeHttpUrl(payload.url),parsed=new URL(url);await requireHost(url);
  const tab=await findSiteTab(url),cookies=Array.isArray(payload.cookies)?payload.cookies.slice(0,2000):[];
  const localStorageItems=Array.isArray(payload.localStorage)?payload.localStorage.slice(0,500):[];
  let restoredCookies=0,skippedCookies=0;
  for(const item of cookies){
    const domain=String(item?.domain||'').replace(/^\./,'').toLowerCase(),name=String(item?.name||''),value=String(item?.value||'');
    if(!domain||!(parsed.hostname===domain||parsed.hostname.endsWith('.'+domain))||
      !/^[a-z0-9.-]+$/i.test(domain)||!name||name.length>256||value.length>4096){skippedCookies++;continue}
    try{
      const details={url:parsed.origin+(String(item.path||'/').startsWith('/')?item.path:'/'),
        name,value,path:String(item.path||'/').slice(0,2048),secure:!!item.secure,httpOnly:!!item.httpOnly,
        sameSite:['no_restriction','lax','strict','unspecified'].includes(String(item.sameSite))?String(item.sameSite):'unspecified'};
      if(!item.hostOnly)details.domain='.'+domain;
      if(!item.session&&Number(item.expirationDate)>Date.now()/1000)details.expirationDate=Number(item.expirationDate);
      if(item.partitionKey&&typeof item.partitionKey==='object')details.partitionKey=item.partitionKey;
      const created=await chrome.cookies.set(details);if(created)restoredCookies++;else skippedCookies++;
    }catch(_){skippedCookies++}
  }
  let storedKeys=0;
  const safeStorage=localStorageItems.filter(item=>item&&typeof item.key==='string'&&typeof item.value==='string'&&
    item.key.length<=2048&&item.value.length<=50000).slice(0,500);
  if(safeStorage.length){
    const result=await chrome.scripting.executeScript({
      target:{tabId:tab.id},
      func:(items,expectedOrigin)=>{
        if(location.origin!==expectedOrigin)throw new Error('The target tab is no longer on the requested website.');
        let stored=0;
        for(const item of items){try{localStorage.setItem(item.key,item.value);stored++}catch(_){ }}
        return stored;
      },
      args:[safeStorage,parsed.origin]
    });
    storedKeys=Number(result?.[0]?.result)||0;
  }
  await chrome.tabs.reload(tab.id);
  return {origin:parsed.origin,restoredCookies,skippedCookies,storedLocalStorageKeys:storedKeys,
    indexedDBRestored:false,warning:'Only compatible cookies and localStorage keys were applied. IndexedDB contents, service workers, partitioned sessions and device-bound tokens may not be portable.'};
}
async function autofillCurrentTab() {
  await requireUnlocked(); await requirePermission('scripting'); await requirePermission('activeTab');
  const [tab]=await chrome.tabs.query({active:true,currentWindow:true});
  if(!tab?.id||!tab.url)throw new Error('No active website tab was found.');
  const url=safeHttpUrl(tab.url),host=new URL(url).hostname;
  const matches=unlockedRecords.filter(x=>x.kind==='credential'&&(()=>{const saved=new URL(x.url).hostname;return saved===host||host.endsWith('.'+saved)||saved.endsWith('.'+host)})());
  if(!matches.length)throw new Error('No saved LifeLink credentials match '+host+'.');
  const credential=matches.sort((a,b)=>Number(b.updatedAt||0)-Number(a.updatedAt||0))[0];
  await chrome.scripting.executeScript({target:{tabId:tab.id},func:(data)=>{
    const visible=el=>!!(el.offsetWidth||el.offsetHeight||el.getClientRects().length);
    const fields=[...document.querySelectorAll('input')].filter(el=>visible(el)&&!el.disabled&&
      !el.readOnly&&!['hidden','submit','button','checkbox','radio'].includes((el.type||'').toLowerCase()));
    const pass=fields.find(el=>el.type==='password');
    const user=fields.find(el=>/email|user|login/i.test([el.name,el.id,el.autocomplete,el.placeholder].join(' ')))||
      fields.find(el=>el!==pass&&['text','email','tel'].includes((el.type||'text').toLowerCase()));
    const set=(el,value)=>{if(!el)return;const setter=Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el),'value')?.set;
      if(setter)setter.call(el,value);else el.value=value;el.dispatchEvent(new Event('input',{bubbles:true}));el.dispatchEvent(new Event('change',{bubbles:true}));};
    if(!pass&&!user)throw new Error('No visible login fields were found.');
    if(user)set(user,data.username);if(pass)set(pass,data.password);
    return {filled:!!pass||!!user,username:!!user,password:!!pass};
  },args:[{username:credential.username,password:credential.password}]});
  return {filled:true,host};
}
async function handle(action,p={}) {
  switch(action){
    case 'status': {
      const permissions=await chrome.permissions.getAll();
      const snapshot=await readSnapshot();
      return {connected:true,browser:detectBrowserName(),profile:extensionProfileName,permissions:permissions.permissions||[],
        vault:{exists:!!snapshot,unlocked:!!unlockedKey,recordCount:unlockedRecords.length}};
    }
    case 'vault.status': {
      const snapshot=await readSnapshot();
      return {exists:!!snapshot,unlocked:!!unlockedKey,recordCount:unlockedRecords.length};
    }
    case 'vault.reset': {
      // This action is intentionally available only from the extension popup,
      // never through the LifeLink page bridge.
      await chrome.storage.local.remove('lifelinkVault');
      vaultSnapshot=null;unlockedKey=null;unlockedRecords=[];
      return {reset:true,recordCount:0};
    }
    case 'vault.create': {
      if(await readSnapshot())throw new Error('An existing LifeLink vault was found. Unlock it instead of replacing it.');
      const created=await LifeLinkBrowserVault.create(p.passphrase,[]);
      unlockedKey=created.key;unlockedRecords=[];
      await chrome.storage.local.set({lifelinkVault:created.vault});vaultSnapshot=created.vault;
      return {created:true,recordCount:0};
    }
    case 'vault.unlock': {
      const snapshot=await readSnapshot();if(!snapshot)throw new Error('No extension vault exists yet. Create it first.');
      const opened=await LifeLinkBrowserVault.unlock(snapshot,p.passphrase);
      unlockedKey=opened.key;unlockedRecords=opened.records;
      return {unlocked:true,recordCount:unlockedRecords.length};
    }
    case 'vault.lock': unlockedKey=null;unlockedRecords=[];return {locked:true};
    case 'vault.export': await requireUnlocked();return {records:unlockedRecords};
    case 'vault.exportEncrypted':
      await requireUnlocked();await persistVault();return {vault:vaultSnapshot};
    case 'vault.importEncrypted': {
      const imported=await LifeLinkBrowserVault.unlock(p.vault,p.passphrase);
      const existing=await readSnapshot();
      if(existing&&!unlockedKey)
        throw new Error('Unlock the existing extension vault before merging an imported vault.');
      if(existing){
        unlockedRecords=LifeLinkBrowserVault.mergeRecords(unlockedRecords,imported.records);
      }else{
        unlockedKey=imported.key;unlockedRecords=imported.records;vaultSnapshot=p.vault;
      }
      return await persistVault();
    }
    case 'vault.import': {
      await requireUnlocked();
      const records=Array.isArray(p.records)?p.records:[];
      unlockedRecords=LifeLinkBrowserVault.mergeRecords(unlockedRecords,records);
      return await persistVault();
    }
    case 'session.captureCurrentTab': {
      await requireUnlocked();
      const [tab]=await chrome.tabs.query({active:true,currentWindow:true});
      if(!tab?.url||!tab.id)throw new Error('No active website tab was found.');
      const url=safeHttpUrl(tab.url);
      const item={kind:'tab',id:'session-return-'+tab.id+'-'+Date.now(),title:'Sign-in return · '+new URL(url).hostname,
        url,folder:'Session handoff',metadata:{returnUrl:url,capturedAt:Date.now(),sourceBrowser:detectBrowserName(),sourceProfile:extensionProfileName}};
      unlockedRecords=LifeLinkBrowserVault.mergeRecords(unlockedRecords,[item]);
      await persistVault();
      return {captured:true,url,title:item.title};
    }
    case 'credentials.importCsv': return importCredentialCsv(p.csv);
    case 'credentials.list':
      await requireUnlocked();
      return unlockedRecords.filter(x=>x.kind==='credential').map(({password,...safe})=>({...safe,hasPassword:!!password}));
    case 'credentials.delete': {
      await requireUnlocked();const before=unlockedRecords.length;
      unlockedRecords=unlockedRecords.filter(x=>!(x.kind==='credential'&&x.id===p.id&&x.url===p.url));
      await persistVault();return {deleted:before-unlockedRecords.length};
    }
    case 'credentials.fill': return autofillCurrentTab();
    case 'site.capture': return captureSiteData(safeHttpUrl(p.url));
    case 'site.restore': return restoreSiteData(p);
    case 'cookies.capture': return captureCookies(safeHttpUrl(p.url));
    case 'cookies.restore': return restoreCookies(safeHttpUrl(p.url));
    case 'cookies.list':
      await requireUnlocked();return unlockedRecords.filter(x=>x.kind==='cookie').map(({value,...safe})=>({...safe,hasValue:!!value}));
    case 'bookmarks.list':
      await requirePermission('bookmarks');return bookmarkTree(await chrome.bookmarks.getTree());
    case 'bookmarks.create':
      await requirePermission('bookmarks');return chrome.bookmarks.create({parentId:boundedText(p.parentId,100)||'1',title:boundedText(p.title),...(p.url?{url:safeHttpUrl(p.url)}:{})});
    case 'bookmarks.update':
      await requirePermission('bookmarks');return chrome.bookmarks.update(boundedText(p.id,100),{...(p.title!==undefined?{title:boundedText(p.title)}:{}),...(p.url!==undefined?{url:safeHttpUrl(p.url)}:{})});
    case 'bookmarks.remove': await requirePermission('bookmarks');return chrome.bookmarks.remove(boundedText(p.id,100));
    case 'history.search':
      await requirePermission('history');return (await chrome.history.search({text:boundedText(p.text,500),startTime:Number.isFinite(+p.startTime)?+p.startTime:0,maxResults:Math.min(MAX_RESULTS,Math.max(1,Number(p.maxResults)||500))})).map(item=>({id:item.id,url:item.url,title:boundedText(item.title),lastVisitTime:item.lastVisitTime,visitCount:item.visitCount,typedCount:item.typedCount}));
    case 'history.add': await requirePermission('history');await chrome.history.addUrl({url:safeHttpUrl(p.url)});return {added:true};
    case 'history.remove': await requirePermission('history');await chrome.history.deleteUrl({url:safeHttpUrl(p.url)});return {removed:true};
    case 'history.clearRange': {
      await requirePermission('history');const startTime=Number(p.startTime),endTime=Number(p.endTime);
      if(!Number.isFinite(startTime)||!Number.isFinite(endTime)||startTime<0||endTime<=startTime)throw new Error('Provide an explicit, valid history date range before deleting visits.');
      return chrome.history.deleteRange({startTime,endTime});
    }
    case 'tabs.list':
      await requirePermission('tabs');return (await chrome.tabs.query({})).map(tab=>({id:tab.id,windowId:tab.windowId,index:tab.index,active:tab.active,pinned:tab.pinned,status:tab.status,title:boundedText(tab.title),url:(()=>{try{return tab.url?safeHttpUrl(tab.url):null}catch{return null}})()}));
    case 'tabs.open':
    case 'auth.open': {
      const url=safeHttpUrl(p.url);const tab=await chrome.tabs.create({url,active:p.active!==false});
      return {tabId:tab.id,windowId:tab.windowId,url:tab.url||url,authMode:action==='auth.open'?'browser-native-password-manager':'navigation'};
    }
    case 'tabs.update': await requirePermission('tabs');return chrome.tabs.update(Number(p.tabId),{...(p.url?{url:safeHttpUrl(p.url)}:{}),...(typeof p.active==='boolean'?{active:p.active}:{}),...(typeof p.pinned==='boolean'?{pinned:p.pinned}:{})});
    case 'tabs.close': await requirePermission('tabs');await chrome.tabs.remove(Number(p.tabId));return {closed:true};
    case 'downloads.search':
      await requirePermission('downloads');return (await chrome.downloads.search({limit:Math.min(1000,Math.max(1,Number(p.limit)||200))})).map(item=>({id:item.id,filename:boundedText(item.filename,1000),url:item.url,finalUrl:item.finalUrl,state:item.state,paused:item.paused,bytesReceived:item.bytesReceived,totalBytes:item.totalBytes,startTime:item.startTime,endTime:item.endTime}));
    case 'downloads.start':
      await requirePermission('downloads');return {downloadId:await chrome.downloads.download({url:safeHttpUrl(p.url),...(p.filename?{filename:boundedText(p.filename,240)}:{}),saveAs:p.saveAs!==false})};
    case 'downloads.cancel': await requirePermission('downloads');await chrome.downloads.cancel(Number(p.downloadId));return {cancelled:true};
    default: throw new Error('Unsupported browser runtime operation.');
  }
}
chrome.runtime.onMessage.addListener((message,sender,sendResponse)=>{
  const fromLifeLink=!!sender.tab;
  if(fromLifeLink){
    let senderUrl;try{senderUrl=new URL(sender.url||'')}catch(_){return false}
    if(!message||message.source!==PAGE_SOURCE||senderUrl.origin!=='https://rhaque300.github.io'||!senderUrl.pathname.startsWith('/LifeLink/'))return false;
  }else if(sender.id!==chrome.runtime.id)return false;
  if(fromLifeLink&&message.action==='vault.reset'){
    sendResponse({ok:false,error:'For safety, reset the companion vault from its extension popup, not from the LifeLink page.'});
    return false;
  }
  const payloadSize=(()=>{try{return JSON.stringify(message?.payload||{}).length}catch(_){return Infinity}})();
  if(payloadSize>40*1024*1024){sendResponse({ok:false,error:'Browser request payload is too large.'});return false}
  (async()=>handle(message.action,message.payload||{}))()
    .then(result=>sendResponse(fromLifeLink?{ok:true,result}:{ok:true,result}))
    .catch(error=>sendResponse({ok:false,error:String(error?.message||error).slice(0,500)}));
  return true;
});
