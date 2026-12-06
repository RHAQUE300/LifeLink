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
 window.postMessage({source:EXT_SOURCE,type:'available',version:'1.3.0'},allowedOrigin);
})();