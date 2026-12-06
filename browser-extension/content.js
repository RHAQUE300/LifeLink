(async () => {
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
 const ua=String(navigator.userAgent||'');
 const brands=(navigator.userAgentData?.brands||[]).map(item=>String(item.brand||'')).join(' ');
 const browser=/Edg\//i.test(ua)||/Microsoft Edge/i.test(brands)?'Microsoft Edge':
  /OPR\//i.test(ua)||/Opera/i.test(brands)?'Opera':
  /Vivaldi/i.test(ua)?'Vivaldi':/Brave/i.test(ua)?'Brave':
  /Firefox\//i.test(ua)?'Mozilla Firefox':
  /Chrome\//i.test(ua)||/Google Chrome/i.test(brands)?'Google Chrome':'Chromium browser';
 const announcement={source:EXT_SOURCE,type:'available',version:'1.4.0',browser,profile:'Extension profile',permissions:[]};
 try{
  const status=await chrome.runtime.sendMessage({source:PAGE_SOURCE,action:'status',payload:{}});
  if(status?.ok&&status.result){
   announcement.browser=String(status.result.browser||browser);
   announcement.profile=String(status.result.profile||'Extension profile');
   announcement.permissions=Array.isArray(status.result.permissions)?status.result.permissions:[];
   announcement.vault=status.result.vault&&typeof status.result.vault==='object'?status.result.vault:null;
  }
 }catch(_){}
 window.postMessage(announcement,allowedOrigin);
})();