(() => {
  'use strict';
  const PAGE_SOURCE = 'lifelink-browser-runtime';
  const EXT_SOURCE = 'lifelink-browser-runtime-extension';
  const allowedOrigin = 'https://rhaque300.github.io';

  window.addEventListener('message', async event => {
    if (event.source !== window || event.origin !== allowedOrigin) return;
    const message = event.data;
    if (!message || message.source !== PAGE_SOURCE || message.type !== 'request' ||
        typeof message.id !== 'string' || message.id.length > 100 ||
        typeof message.action !== 'string') return;
    try {
      const result = await chrome.runtime.sendMessage({
        source: PAGE_SOURCE,
        id: message.id,
        action: message.action,
        payload: message.payload && typeof message.payload === 'object' ? message.payload : {}
      });
      window.postMessage({source: EXT_SOURCE, type:'response', id:message.id, result}, allowedOrigin);
    } catch (error) {
      window.postMessage({source: EXT_SOURCE, type:'response', id:message.id,
        error:String(error && error.message || error).slice(0,300)}, allowedOrigin);
    }
  });

  window.postMessage({source: EXT_SOURCE, type:'available', version:'1.0.0'}, allowedOrigin);
})();