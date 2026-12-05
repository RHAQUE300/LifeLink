'use strict';

const PAGE_SOURCE = 'lifelink-browser-runtime';
const MAX_RESULTS = 5000;
const safeHttpUrl = value => {
  const url = new URL(String(value || ''));
  if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password)
    throw new Error('Only HTTP and HTTPS addresses are supported.');
  return url.href;
};
const boundedText = (value, max=500) => String(value || '').slice(0,max);
const requirePermission = async permission => {
  const ok = await chrome.permissions.contains({permissions:[permission]});
  if (!ok) throw new Error('Enable the ' + permission + ' permission in the LifeLink extension first.');
};
const bookmarkTree = nodes => (nodes || []).map(node => ({
  id:node.id, title:boundedText(node.title), url:node.url || null,
  parentId:node.parentId || null, index:node.index,
  children:node.children ? bookmarkTree(node.children) : []
}));

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  let senderUrl;
  try { senderUrl = new URL(sender && sender.url || ''); } catch (_) { return false; }
  if (!message || message.source !== PAGE_SOURCE || !sender.tab ||
      senderUrl.origin !== 'https://rhaque300.github.io' ||
      !senderUrl.pathname.startsWith('/LifeLink/')) return false;
  const payloadSize = (() => { try { return JSON.stringify(message.payload || {}).length; } catch (_) { return Infinity; } })();
  if (payloadSize > 65536) { sendResponse({ok:false,error:'Browser request payload is too large.'}); return false; }
  (async () => {
    const p = message.payload || {};
    switch (message.action) {
      case 'status': {
        const permissions = await chrome.permissions.getAll();
        return {connected:true, browser:'Edge/Chromium', permissions:permissions.permissions || []};
      }
      case 'bookmarks.list':
        await requirePermission('bookmarks');
        return bookmarkTree(await chrome.bookmarks.getTree());
      case 'bookmarks.create':
        await requirePermission('bookmarks');
        return chrome.bookmarks.create({
          parentId:boundedText(p.parentId,100) || '1',
          title:boundedText(p.title),
          ...(p.url ? {url:safeHttpUrl(p.url)} : {})
        });
      case 'bookmarks.update':
        await requirePermission('bookmarks');
        return chrome.bookmarks.update(boundedText(p.id,100), {
          ...(p.title !== undefined ? {title:boundedText(p.title)} : {}),
          ...(p.url !== undefined ? {url:safeHttpUrl(p.url)} : {})
        });
      case 'bookmarks.remove':
        await requirePermission('bookmarks');
        return chrome.bookmarks.remove(boundedText(p.id,100));
      case 'history.search':
        await requirePermission('history');
        return (await chrome.history.search({
          text:boundedText(p.text,500),
          startTime:Number.isFinite(+p.startTime)?+p.startTime:0,
          maxResults:Math.min(MAX_RESULTS,Math.max(1,Number(p.maxResults)||500))
        })).map(item=>({id:item.id,url:item.url,title:boundedText(item.title),
          lastVisitTime:item.lastVisitTime,visitCount:item.visitCount,typedCount:item.typedCount}));
      case 'history.add':
        await requirePermission('history');
        await chrome.history.addUrl({url:safeHttpUrl(p.url)});
        return {added:true};
      case 'history.remove':
        await requirePermission('history');
        await chrome.history.deleteUrl({url:safeHttpUrl(p.url)});
        return {removed:true};
      case 'history.clearRange':
        await requirePermission('history');
        const startTime=Number(p.startTime),endTime=Number(p.endTime);
        if(!Number.isFinite(startTime)||!Number.isFinite(endTime)||startTime<0||endTime<=startTime)
          throw new Error('Provide an explicit, valid history date range before deleting visits.');
        return chrome.history.deleteRange({startTime,endTime});
      case 'tabs.list':
        await requirePermission('tabs');
        return (await chrome.tabs.query({})).map(tab=>{
          let url=null;try{if(tab.url)url=safeHttpUrl(tab.url)}catch{}
          return {id:tab.id,windowId:tab.windowId,index:tab.index,active:tab.active,
            pinned:tab.pinned,status:tab.status,title:boundedText(tab.title),url};
        });
      case 'tabs.open':
      case 'auth.open': {
        const url=safeHttpUrl(p.url);
        const tab=await chrome.tabs.create({url,active:p.active!==false});
        return {tabId:tab.id,windowId:tab.windowId,url:tab.url || url,
          authMode:message.action==='auth.open'?'browser-native-password-manager':'navigation'};
      }
      case 'tabs.update':
        await requirePermission('tabs');
        return chrome.tabs.update(Number(p.tabId), {
          ...(p.url ? {url:safeHttpUrl(p.url)} : {}),
          ...(typeof p.active==='boolean'?{active:p.active}:{}),
          ...(typeof p.pinned==='boolean'?{pinned:p.pinned}:{})
        });
      case 'tabs.close':
        await requirePermission('tabs');
        await chrome.tabs.remove(Number(p.tabId));
        return {closed:true};
      case 'downloads.search':
        await requirePermission('downloads');
        return (await chrome.downloads.search({limit:Math.min(1000,Math.max(1,Number(p.limit)||200))}))
          .map(item=>({id:item.id,filename:boundedText(item.filename,1000),url:item.url,
            finalUrl:item.finalUrl,state:item.state,paused:item.paused,
            bytesReceived:item.bytesReceived,totalBytes:item.totalBytes,
            startTime:item.startTime,endTime:item.endTime}));
      case 'downloads.start':
        await requirePermission('downloads');
        return {downloadId:await chrome.downloads.download({
          url:safeHttpUrl(p.url),
          ...(p.filename?{filename:boundedText(p.filename,240)}:{}),
          saveAs:p.saveAs!==false
        })};
      case 'downloads.cancel':
        await requirePermission('downloads');
        await chrome.downloads.cancel(Number(p.downloadId));
        return {cancelled:true};
      default:
        throw new Error('Unsupported browser runtime operation.');
    }
  })().then(result=>sendResponse({ok:true,result})).catch(error=>
    sendResponse({ok:false,error:String(error && error.message || error).slice(0,300)}));
  return true;
});