(() => {
 'use strict';
 const PAGE_SOURCE='lifelink-browser-runtime', EXT_SOURCE='lifelink-browser-runtime-extension';
 const allowedOrigin='https://rhaque300.github.io';
 window.addEventListener('message',async event=>{
  if(event.source!==window||event.origin!==allowedOrigin)return;
  const m=event.data;if(!m||m.source!==PAGE_SOURCE||m.type!=='request'||typeof m.id!=='string'||m.id.length>100||typeof m.action!=='string')return;
  try{
   const result=await chrome.runtime.sendMessage({source:PAGE_SOURCE,id:m.id,action:m.action,payload:m.payload&&typeof m.payload==='object'?m.payload:{}});
   window.postMessage({source:EXT_SOURCE,type:'response',id:m.id,result},allowedOrigin);
  }catch(error){window.postMessage({source:EXT_SOURCE,type:'response',id:m.id,error:String(error?.message||error).slice(0,300)},allowedOrigin)}
 });
 chrome.runtime.onMessage.addListener((message,_sender,sendResponse)=>{
  if(message?.source!=='lifelink-popup'||message.action!=='sync-vault')return false;
  (async()=>{const exported=await chrome.runtime.sendMessage({source:PAGE_SOURCE,action:'vault.export',payload:{}});if(!exported?.ok)throw new Error(exported?.error||'Extension vault is locked.');
   window.postMessage({source:PAGE_SOURCE,type:'request',id:'popup-sync-'+Date.now(),action:'vault.import',payload:{records:exported.result.records}},allowedOrigin);
   return {ok:true,message:'Vault data sent to LifeLink. Unlock the LifeLink vault and use Sync from browser to finish the transfer.'};
  })().then(sendResponse).catch(error=>sendResponse({ok:false,error:error.message}));return true;
 });
 window.postMessage({source:EXT_SOURCE,type:'available',version:'1.3.0'},allowedOrigin);
})();