/* LifeLink REST integrations — account-local definitions and session-only credentials. */
(function (root) {
  'use strict';
  const PREFIX = 'lifelink.integrations.v1.';
  const SESSION_PREFIX = 'lifelink.integrations.session.v1.';
  let account = 'local';
  let selectedContext = [];
  try { account = root.localStorage.getItem('lifelink.currentEmail') || 'local'; } catch (_) {}
  const id = () => 'c_' + Array.from(root.crypto.getRandomValues(new Uint8Array(12))).map(x => x.toString(16).padStart(2, '0')).join('');
  const text = (value, max) => String(value == null ? '' : value).trim().slice(0, max || 300);
  const accountKey = () => PREFIX + encodeURIComponent(account);
  const tokenKey = connectorId => SESSION_PREFIX + encodeURIComponent(account) + '.token.' + connectorId;
  const apiKeyKey = connectorId => SESSION_PREFIX + encodeURIComponent(account) + '.key.' + connectorId;
  const pendingKey = () => SESSION_PREFIX + encodeURIComponent(account) + '.oauth.pending';
  const globalPendingKey = SESSION_PREFIX + 'oauth.pending.global';
  function load() {
    try { const value = JSON.parse(root.localStorage.getItem(accountKey()) || '[]'); return Array.isArray(value) ? value.filter(x => x && typeof x === 'object' && /^[a-zA-Z0-9_-]{3,80}$/.test(x.id || '')) : []; }
    catch (_) { return []; }
  }
  function save(items) { root.localStorage.setItem(accountKey(), JSON.stringify(items)); }
  function allowedOrigin(value) {
    try { const url = new URL(value); return (url.protocol === 'https:' || (url.protocol === 'http:' && ['localhost','127.0.0.1','[::1]'].includes(url.hostname))) && !url.username && !url.password; }
    catch (_) { return false; }
  }
  function validateConnector(input) {
    if (!input || !text(input.name, 80) || !allowedOrigin(input.baseUrl)) return { ok:false, error:'Use a service name and an HTTPS API base URL (HTTP is allowed only for localhost).' };
    const authType = ['none','apiKey','oauthPkce'].includes(input.authType) ? input.authType : 'none';
    if (authType === 'apiKey') {
      const header = text(input.apiKeyHeader || 'Authorization', 80);
      if (!/^[!#$%&'*+.^_|~0-9A-Za-z-]+$/.test(header) || /^(host|cookie|origin|referer|content-length|connection)$/i.test(header)) return { ok:false, error:'That API-key header name is not allowed.' };
    }
    if (authType === 'oauthPkce' && (!allowedOrigin(input.authorizationUrl) || !allowedOrigin(input.tokenUrl) || !text(input.clientId, 240))) return { ok:false, error:'OAuth requires HTTPS authorization and token URLs plus a public client ID.' };
    return { ok:true };
  }
  function safeEndpoint(connector, path, query) {
    const base = new URL(connector.baseUrl.endsWith('/') ? connector.baseUrl : connector.baseUrl + '/');
    const route = text(path || '', 1200);
    if (!route || route.startsWith('//') || /^[a-z][a-z0-9+.-]*:/i.test(route)) throw new Error('Use a relative API path, not a full URL.');
    const url = new URL(route.replace(/^\/+/, ''), base);
    if (url.origin !== base.origin) throw new Error('The action path must stay on the connector’s configured API origin.');
    if (query && typeof query === 'object' && !Array.isArray(query)) Object.entries(query).slice(0, 80).forEach(([key,value]) => { if (value != null) url.searchParams.set(key, String(value).slice(0, 1000)); });
    return url;
  }
  function redact(value, depth) {
    if (depth > 8) return '[depth limit]';
    if (Array.isArray(value)) return value.slice(0, 80).map(item => redact(item, depth + 1));
    if (value && typeof value === 'object') {
      const output = {};
      Object.entries(value).slice(0, 100).forEach(([key,item]) => { output[key] = /password|secret|token|authorization|cookie|api.?key|private.?key|credential|session/i.test(key) ? '[redacted]' : redact(item, depth + 1); });
      return output;
    }
    if (typeof value === 'string') return value.slice(0, 3000).replace(/Bearer\s+[A-Za-z0-9._~+/-]+=*/gi, 'Bearer [redacted]');
    return value;
  }
  function readToken(connector) { try { return JSON.parse(root.sessionStorage.getItem(tokenKey(connector.id)) || 'null'); } catch (_) { return null; } }
  function hasNativeBridge() {
    return !!(root.chrome && root.chrome.webview && typeof root.lifeLinkDesktopSend === 'function');
  }
  function nativeRequest(url, init, baseUrl) {
    return new Promise((resolve, reject) => {
      const requestId = id();
      let finished = false;
      const finish = (error, response) => {
        if (finished) return;
        finished = true;
        root.clearTimeout(timer);
        root.chrome.webview.removeEventListener('message', listener);
        if (error) reject(error); else resolve(response);
      };
      const listener = event => {
        let message = event.data;
        if (typeof message === 'string') { try { message = JSON.parse(message); } catch (_) { return; } }
        if (!message || message.type !== 'lifelink.apiResult' || message.requestId !== requestId) return;
        if (message.error) { finish(new Error(message.error)); return; }
        const body = String(message.body || '');
        finish(null, {
          ok:!!message.ok, status:Number(message.status)||0, statusText:'',
          headers:{ get:name => String(name).toLowerCase()==='content-type' ? String(message.contentType||'') : null },
          text:async()=>body, json:async()=>JSON.parse(body)
        });
      };
      root.chrome.webview.addEventListener('message', listener);
      const timer = root.setTimeout(() => finish(new Error('The LifeLink desktop API request timed out.')), 35000);
      try {
        const accepted = root.lifeLinkDesktopSend({
          type:'lifelink.apiRequest', requestId, baseUrl, url,
          method:String(init.method||'GET').toUpperCase(),
          headers:init.headers||{}, body:init.body==null?'':String(init.body)
        });
        if (!accepted) finish(new Error('The LifeLink desktop bridge is not ready.'));
      } catch(error) { finish(error); }
    });
  }
  function request(url, init, baseUrl) {
    return hasNativeBridge() ? nativeRequest(url, init, baseUrl) : root.fetch(url, init);
  }
  async function refreshToken(connector, token) {
    const body = new URLSearchParams({ grant_type:'refresh_token', refresh_token:token.refresh_token, client_id:connector.clientId });
    const response = await request(connector.tokenUrl, { method:'POST', mode:'cors', credentials:'omit', redirect:'error', headers:{'Content-Type':'application/x-www-form-urlencoded','Accept':'application/json'}, body:body.toString(), signal:AbortSignal.timeout(25000) }, connector.tokenUrl);
    const result = await response.json();
    if (!response.ok || !result.access_token) throw new Error('OAuth token refresh failed: ' + text(result.error_description || result.error || response.statusText, 220));
    const next = { access_token:result.access_token, refresh_token:result.refresh_token || token.refresh_token, token_type:result.token_type || 'Bearer', expires_at:Date.now() + Math.max(60, Number(result.expires_in) || 3600) * 1000 };
    root.sessionStorage.setItem(tokenKey(connector.id), JSON.stringify(next)); return next;
  }
  async function authHeaders(connector) {
    if (connector.authType === 'apiKey') {
      const key = root.sessionStorage.getItem(apiKeyKey(connector.id));
      if (!key) throw new Error('Set the API key for this browser session first.');
      return { [connector.apiKeyHeader || 'Authorization']:text(connector.apiKeyPrefix, 80) + key };
    }
    if (connector.authType === 'oauthPkce') {
      let token = readToken(connector);
      if ((!token || Number(token.expires_at) <= Date.now() + 30000) && token && token.refresh_token) token = await refreshToken(connector, token);
      if (!token || !token.access_token || Number(token.expires_at) <= Date.now()) throw new Error('Sign in to this service again. Its access token is missing or expired.');
      return { Authorization:(token.token_type || 'Bearer') + ' ' + token.access_token };
    }
    return {};
  }
  async function run(connector, action) {
    const verdict = validateConnector(connector); if (!verdict.ok) throw new Error(verdict.error);
    const method = String(action.method || 'GET').toUpperCase();
    if (!['GET','POST','PUT','PATCH','DELETE'].includes(method)) throw new Error('Unsupported HTTP method.');
    const query = action.query ? JSON.parse(action.query) : null;
    if (query && (typeof query !== 'object' || Array.isArray(query))) throw new Error('Query parameters must be a JSON object.');
    const url = safeEndpoint(connector, action.path, query);
    const headers = Object.assign({ Accept:'application/json, text/plain;q=0.9' }, await authHeaders(connector));
    const init = { method, mode:'cors', credentials:'omit', redirect:'error', headers, signal:AbortSignal.timeout(30000) };
    if (['POST','PUT','PATCH'].includes(method)) {
      const body = action.body ? JSON.parse(action.body) : {};
      headers['Content-Type'] = 'application/json'; init.body = JSON.stringify(body);
    }
    const response = await request(url.href, init, connector.baseUrl);
    const raw = await response.text();
    let data; try { data = raw ? JSON.parse(raw) : null; } catch (_) { data = raw; }
    if (!response.ok) {
      const message = data && typeof data === 'object' ? data.error_description || data.message || data.error : data;
      throw new Error('HTTP ' + response.status + ' · ' + text(message || response.statusText, 300));
    }
    return { status:response.status, data, preview:(typeof data === 'string' ? data : JSON.stringify(data, null, 2)).slice(0, 30000) };
  }
  function randomBase64Url(bytes) {
    const data = root.crypto.getRandomValues(new Uint8Array(bytes));
    let binary = ''; data.forEach(value => binary += String.fromCharCode(value));
    return root.btoa(binary).replace(/\+/g,'-').replace(/\//g,'_').replace(/=+$/,'');
  }
  async function startOAuth(connector) {
    const check = validateConnector(connector); if (!check.ok) throw new Error(check.error);
    if (!root.crypto || !root.crypto.subtle) throw new Error('Secure cryptography is unavailable. Use HTTPS.');
    const desktop = !!(root.chrome && root.chrome.webview && typeof root.lifeLinkDesktopSend === 'function');
    let popup = null;
    if (!desktop) {
      // Reserve the tab while the click still has transient user activation.
      popup = root.open('about:blank', '_blank');
      if (!popup) throw new Error('The browser blocked the sign-in window. Allow pop-ups and try again.');
      try { popup.opener = null; } catch (_) {}
    }
    try {
      const verifier = randomBase64Url(64), state = randomBase64Url(32);
      const digest = await root.crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier));
      const challenge = root.btoa(String.fromCharCode(...new Uint8Array(digest))).replace(/\+/g,'-').replace(/\//g,'_').replace(/=+$/,'');
      const redirectUri = connector.redirectUri || (root.location.origin + root.location.pathname);
      const pending = { connectorId:connector.id, state, verifier, redirectUri, createdAt:Date.now(), account };
      root.sessionStorage.setItem(pendingKey(), JSON.stringify(pending));
      root.sessionStorage.setItem(globalPendingKey, JSON.stringify(pending));
      const url = new URL(connector.authorizationUrl);
      url.searchParams.set('response_type','code'); url.searchParams.set('client_id',connector.clientId);
      url.searchParams.set('redirect_uri',redirectUri); if (connector.scopes) url.searchParams.set('scope',connector.scopes);
      url.searchParams.set('state',state); url.searchParams.set('code_challenge',challenge); url.searchParams.set('code_challenge_method','S256');
      if (desktop) {
        if (!root.lifeLinkDesktopSend({ type:'lifelink.openSystemBrowser', url:url.href }))
          throw new Error('LifeLink Desktop could not open the sign-in page.');
      } else {
        popup.location.replace(url.href);
      }
      return 'Sign-in opened. Return here and paste the redirect URL if it opened outside this LifeLink session.';
    } catch (error) {
      try { if (popup && !popup.closed) popup.close(); } catch (_) {}
      throw error;
    }
  }
  async function finishOAuth(rawUrl) {
    const pending = JSON.parse(root.sessionStorage.getItem(pendingKey()) || root.sessionStorage.getItem(globalPendingKey) || 'null');
    if (pending && pending.account) account = pending.account;
    if (!pending || Date.now() - Number(pending.createdAt) > 600000) throw new Error('The pending sign-in expired. Start sign-in again.');
    const callback = new URL(rawUrl || root.location.href, root.location.href);
    const state = callback.searchParams.get('state'), code = callback.searchParams.get('code');
    const providerError = callback.searchParams.get('error');
    if (providerError) throw new Error('Sign-in was declined: ' + text(callback.searchParams.get('error_description') || providerError, 220));
    if (!code || !state || state !== pending.state) throw new Error('The redirect URL has no valid authorisation code/state pair.');
    const connector = load().find(item => item.id === pending.connectorId);
    if (!connector || connector.authType !== 'oauthPkce') throw new Error('The connector for this sign-in no longer exists.');
    const callbackUrl = callback.origin + callback.pathname, expected = new URL(pending.redirectUri);
    if (callbackUrl !== expected.origin + expected.pathname) throw new Error('The redirect URL does not match the registered redirect URI.');
    const body = new URLSearchParams({ grant_type:'authorization_code', code, redirect_uri:pending.redirectUri, client_id:connector.clientId, code_verifier:pending.verifier });
    const response = await request(connector.tokenUrl, { method:'POST', mode:'cors', credentials:'omit', redirect:'error', headers:{'Content-Type':'application/x-www-form-urlencoded','Accept':'application/json'}, body:body.toString(), signal:AbortSignal.timeout(25000) }, connector.tokenUrl);
    const result = await response.json();
    if (!response.ok || !result.access_token) throw new Error('Token exchange failed: ' + text(result.error_description || result.error || response.statusText, 240) + '. The provider must allow CORS from LifeLink for this browser-based exchange.');
    root.sessionStorage.setItem(tokenKey(connector.id), JSON.stringify({ access_token:result.access_token, refresh_token:result.refresh_token || '', token_type:result.token_type || 'Bearer', expires_at:Date.now() + Math.max(60, Number(result.expires_in) || 3600) * 1000 }));
    root.sessionStorage.removeItem(pendingKey());
    root.sessionStorage.removeItem(globalPendingKey);
    if (root.history && root.history.replaceState) root.history.replaceState({}, '', root.location.origin + root.location.pathname + root.location.hash);
    return connector.name + ' connected for this browser session.';
  }
  function mount(args) {
    account = text(args.account || 'local', 240) || 'local';
    const grid = args.grid, tools = args.tools, notify = args.toast || function () {};
    const confirm = args.confirm || function (title,message,yes) { if (root.confirm(message)) yes(); };
    tools.innerHTML = '<p class="sub" style="margin-top:0">Add REST services as local LifeLink backends. Connector definitions stay in this browser profile; API keys and OAuth tokens stay in session storage. No hosted proxy is used.</p>';
    const toolbar = document.createElement('div'); toolbar.className = 'll-integration-toolbar';
    const add = document.createElement('button'); add.type='button'; add.className='btn pri'; add.textContent='＋ Add service';
    const clear = document.createElement('button'); clear.type='button'; clear.className='btn'; clear.textContent='Clear AI context';
    clear.addEventListener('click',()=>{ selectedContext=[]; notify('Connected-service AI context cleared.'); });
    toolbar.append(add,clear); tools.appendChild(toolbar);
    const pending = document.createElement('div'); pending.className = 'll-integration-pending'; tools.appendChild(pending);
    const render = () => {
      grid.replaceChildren();
      const items = load();
      if (!items.length) { const empty=document.createElement('div'); empty.className='glass card'; empty.textContent='No services configured. Add an API that provides a documented REST interface.'; grid.appendChild(empty); return; }
      items.forEach(connector => {
        const card=document.createElement('article'); card.className='glass card ll-connector-card';
        const head=document.createElement('div'); head.className='ll-connector-head';
        const title=document.createElement('b'); title.textContent=connector.name; head.appendChild(title);
        const status=document.createElement('span'); status.className='tag';
        status.textContent=connector.authType==='oauthPkce'?(readToken(connector)?'OAuth · session connected':'OAuth · sign-in required'):connector.authType==='apiKey'?(root.sessionStorage.getItem(apiKeyKey(connector.id))?'API key · session set':'API key required'):'No authentication';
        head.append(status); card.appendChild(head);
        const base=document.createElement('p'); base.className='sub'; base.textContent=connector.baseUrl; card.appendChild(base);
        if (connector.authType==='apiKey') {
          const row=document.createElement('div'); row.className='ll-integration-row';
          const key=document.createElement('input'); key.type='password'; key.autocomplete='off'; key.placeholder='API key for this session';
          const set=document.createElement('button'); set.type='button'; set.className='btn'; set.textContent='Set key';
          set.addEventListener('click',()=>{const value=key.value.trim();if(!value){notify('Enter an API key first.');return;}root.sessionStorage.setItem(apiKeyKey(connector.id),value);key.value='';notify('API key stored for this browser session.');render();});
          row.append(key,set); card.appendChild(row);
        } else if (connector.authType==='oauthPkce') {
          const row=document.createElement('div'); row.className='ll-integration-row';
          const auth=document.createElement('button');auth.type='button';auth.className='btn pri';auth.textContent='Sign in / reconnect';
          auth.addEventListener('click',async()=>{try{notify(await startOAuth(connector));}catch(error){notify(error.message);}});
          const paste=document.createElement('input');paste.type='url';paste.placeholder='Paste the full redirect URL after sign-in';
          const finish=document.createElement('button');finish.type='button';finish.className='btn';finish.textContent='Finish sign-in';
          finish.addEventListener('click',async()=>{try{notify(await finishOAuth(paste.value));render();}catch(error){notify(error.message);}});
          const clearAuth=document.createElement('button');clearAuth.type='button';clearAuth.className='btn';clearAuth.textContent='Clear session';
          clearAuth.addEventListener('click',()=>{root.sessionStorage.removeItem(tokenKey(connector.id));notify('OAuth token cleared from this session.');render();});
          row.append(auth,paste,finish,clearAuth); card.appendChild(row);
        }
        const actions=document.createElement('div'); actions.className='ll-connector-actions';
        (Array.isArray(connector.actions)?connector.actions:[]).forEach((action,index)=>{
          const row=document.createElement('div'); row.className='ll-connector-action';
          const copy=document.createElement('div'); copy.className='ll-connector-action-copy';
          const label=document.createElement('b');label.textContent=action.name;
          const detail=document.createElement('span');detail.textContent=action.method+' · '+action.path;copy.append(label,detail);
          const runButton=document.createElement('button');runButton.type='button';runButton.className='btn pri';runButton.textContent='Run';
          runButton.addEventListener('click',()=>execute(connector,action,notify,confirm,card));
          const remove=document.createElement('button');remove.type='button';remove.className='btn';remove.textContent='Remove';
          remove.addEventListener('click',()=>confirm('Remove API action','Remove '+action.name+'?',()=>{const all=load(),item=all.find(x=>x.id===connector.id);if(item){item.actions.splice(index,1);save(all);render();}}));
          row.append(copy,runButton,remove);actions.appendChild(row);
        });
        card.appendChild(actions);
        const addAction=document.createElement('button');addAction.type='button';addAction.className='btn';addAction.textContent='＋ Add API action';
        addAction.addEventListener('click',()=>showActionForm(card,connector,render,notify));card.appendChild(addAction);
        const removeConnector=document.createElement('button');removeConnector.type='button';removeConnector.className='btn ll-remove-connector';removeConnector.textContent='Remove service';
        removeConnector.addEventListener('click',()=>confirm('Remove connected service','Remove '+connector.name+' and its local configuration?',()=>{save(load().filter(x=>x.id!==connector.id));root.sessionStorage.removeItem(tokenKey(connector.id));root.sessionStorage.removeItem(apiKeyKey(connector.id));selectedContext=selectedContext.filter(item=>item.connectorId!==connector.id);render();}));
        card.appendChild(removeConnector);grid.appendChild(card);
      });
    };
    function showActionForm(card,connector,done,notify) {
      const form=document.createElement('form');form.className='ll-integration-form';
      form.innerHTML='<b>New API action</b><label>Action name<input name="name" required maxlength="80" placeholder="List records"></label><div class="ll-integration-row"><label>Method<select name="method"><option>GET</option><option>POST</option><option>PUT</option><option>PATCH</option><option>DELETE</option></select></label><label>Relative API path<input name="path" required maxlength="1200" placeholder="v1/items"></label></div><label>Query parameters · JSON object<textarea name="query" rows="2" placeholder=\'{"limit":20}\'></textarea></label><label>JSON body for POST/PUT/PATCH<textarea name="body" rows="3" placeholder=\'{"title":"Example"}\'></textarea></label><button class="btn pri" type="submit">Save action</button>';
      form.addEventListener('submit',event=>{event.preventDefault();const data=new FormData(form),action={id:id(),name:text(data.get('name'),80),method:String(data.get('method')||'GET').toUpperCase(),path:text(data.get('path'),1200),query:text(data.get('query'),4000),body:text(data.get('body'),12000)};
        try { const q=action.query?JSON.parse(action.query):null; if(q && (typeof q!=='object'||Array.isArray(q)))throw new Error('Query parameters must be a JSON object.'); safeEndpoint(connector,action.path,q); if(action.body)JSON.parse(action.body); }
        catch(error){notify(error.message);return;}
        const all=load(),current=all.find(x=>x.id===connector.id);if(!current)return;current.actions.push(action);save(all);done();
      });
      card.appendChild(form);
    }
    add.addEventListener('click',()=>{
      pending.replaceChildren();
      const form=document.createElement('form');form.className='ll-integration-form';
      form.innerHTML='<b>Add a REST service</b><label>Service name<input name="name" required maxlength="80" placeholder="My service"></label><label>API base URL<input name="baseUrl" type="url" required placeholder="https://api.example.com/"></label><label>Authentication<select name="authType"><option value="none">Public / no authentication</option><option value="apiKey">API key · session only</option><option value="oauthPkce">OAuth 2.0 Authorization Code + PKCE</option></select></label><div data-auth-fields="apiKey" hidden><label>API-key header name<input name="apiKeyHeader" value="Authorization"></label><label>Header prefix<input name="apiKeyPrefix" value="Bearer "></label></div><div data-auth-fields="oauthPkce" hidden><label>Authorization URL<input name="authorizationUrl" type="url"></label><label>Token URL<input name="tokenUrl" type="url"></label><label>Public client ID<input name="clientId"></label><label>Scopes (space separated)<input name="scopes"></label><label>Redirect URI<input name="redirectUri"></label><p class="sub">Register this exact redirect URI with the service provider. PKCE is used; there is no client-secret field. OAuth token exchange requires provider CORS support.</p></div><div class="ll-integration-row"><button class="btn pri" type="submit">Add connector</button><button class="btn" type="button" data-cancel>Cancel</button></div>';
      pending.appendChild(form);
      const auth=form.elements.authType,update=()=>form.querySelectorAll('[data-auth-fields]').forEach(node=>node.hidden=node.dataset.authFields!==auth.value);
      auth.addEventListener('change',update);update();form.elements.redirectUri.value=root.location.origin+root.location.pathname;
      form.querySelector('[data-cancel]').addEventListener('click',()=>pending.replaceChildren());
      form.addEventListener('submit',event=>{event.preventDefault();const data=new FormData(form),connector={id:id(),name:text(data.get('name'),80),baseUrl:text(data.get('baseUrl'),1000),authType:String(data.get('authType')||'none'),apiKeyHeader:text(data.get('apiKeyHeader')||'Authorization',80),apiKeyPrefix:text(data.get('apiKeyPrefix')||'',80),authorizationUrl:text(data.get('authorizationUrl'),1000),tokenUrl:text(data.get('tokenUrl'),1000),clientId:text(data.get('clientId'),240),scopes:text(data.get('scopes'),800),redirectUri:text(data.get('redirectUri'),1000),actions:[]};
        const result=validateConnector(connector);if(!result.ok){notify(result.error);return;}const all=load();all.push(connector);save(all);pending.replaceChildren();render();notify(connector.name+' added. Add API actions to use it as a LifeLink backend.');
      });
    });
    render();
  }
  async function execute(connector,action,notify,confirm,card) {
    const perform=async()=>{
      try {
        notify('Calling '+connector.name+' · '+action.name+'…');
        const result=await run(connector,action);
        const panel=document.createElement('section');panel.className='ll-integration-result';
        const title=document.createElement('b');title.textContent=connector.name+' · '+action.name+' · HTTP '+result.status;panel.appendChild(title);
        const preview=document.createElement('pre');preview.textContent=result.preview;panel.appendChild(preview);
        const controls=document.createElement('div');controls.className='ll-integration-row';
        const use=document.createElement('button');use.type='button';use.className='btn pri';use.textContent='Use result in AI';
        use.addEventListener('click',()=>{selectedContext.push({connectorId:connector.id,text:connector.name+' / '+action.name+'\n'+JSON.stringify(redact(result.data,0),null,2).slice(0,7000)});selectedContext=selectedContext.slice(-5);notify('Result selected for AI context in this page session.');});
        const close=document.createElement('button');close.type='button';close.className='btn';close.textContent='Close result';close.addEventListener('click',()=>panel.remove());
        controls.append(use,close);panel.appendChild(controls);card.appendChild(panel);
        notify(connector.name+' · '+action.name+' completed.');
      } catch(error) { notify('Connector failed: '+text(error && error.message || error,260)); }
    };
    if (!['GET','HEAD'].includes(String(action.method).toUpperCase())) confirm('Confirm API write',action.method+' '+connector.baseUrl+' / '+action.path+' will send data to the connected service. Continue?',perform);
    else perform();
  }
  function getAIContext() { return selectedContext.map(item=>'[Connected service data · '+item.text.slice(0,7000)+']').join('\n\n').slice(0,18000); }
  root.LifeLinkIntegrations = { mount, getAIContext, validateConnector, safeEndpoint, redact };
  (async function processOAuthReturn() {
    try {
      const params = new URLSearchParams(root.location.search || '');
      if (!params.has('code') && !params.has('error')) return;
      const pending = JSON.parse(root.sessionStorage.getItem(pendingKey()) || root.sessionStorage.getItem(globalPendingKey) || 'null');
      if (!pending) return;
      if (pending.account) account = pending.account;
      const result = await finishOAuth(root.location.href);
      if (typeof root.toast === 'function') root.toast(result);
    } catch(error) { if (typeof root.toast === 'function') root.toast('OAuth callback: '+text(error.message || error,240)); }
  })();
})(typeof window !== 'undefined' ? window : globalThis);

/* Keep standalone LifeLink app surfaces in sync with the active workspace appearance. */
(function syncLifeLinkAppAppearance(root) {
  'use strict';
  if (!root || !root.document || !root.localStorage) return;
  const key = 'lifelink.app-settings.v1';
  const channelName = 'lifelink.app-settings';
  let channel = null;
  try { if (typeof root.BroadcastChannel === 'function') channel = new root.BroadcastChannel(channelName); } catch (_) {}
  function publish() {
    try {
      const html = root.document.documentElement;
      const style = root.getComputedStyle(html);
      const variables = {};
      for (const name of ['--ac','--bl','--ink','--mut','--g','--gb','--ll-motion-normal','--ll-motion-slow','--ll-motion-ease']) {
        const value = style.getPropertyValue(name).trim();
        if (value) variables[name] = value;
      }
      const settings = {
        theme: html.getAttribute('data-theme') === 'dark' ? 'dark' : 'light',
        accent: variables['--ac'] || '',
        variables,
        updatedAt: Date.now()
      };
      root.localStorage.setItem(key, JSON.stringify(settings));
      if (channel) channel.postMessage(settings);
    } catch (_) { /* Appearance sync must never block the workspace. */ }
  }
  publish();
  if (typeof root.MutationObserver === 'function') {
    const observer = new root.MutationObserver(publish);
    observer.observe(root.document.documentElement, {attributes:true, attributeFilter:['data-theme','style','class']});
    if (root.document.body) observer.observe(root.document.body, {attributes:true, attributeFilter:['style','class']});
  }
  root.addEventListener('storage', event => { if (event.key === key) publish(); });
})(typeof window !== 'undefined' ? window : null);
