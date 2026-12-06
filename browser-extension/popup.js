'use strict';
const $=id=>document.getElementById(id);
const say=(message,error=false)=>{$('message').textContent=message;$('message').classList.toggle('error',error)};
async function request(action,payload={}){const response=await chrome.runtime.sendMessage({action,payload});if(!response?.ok)throw new Error(response?.error||'LifeLink request failed.');return response.result}
async function refresh(){const s=await request('vault.status');$('locked').classList.toggle('hidden',s.unlocked);$('unlocked').classList.toggle('hidden',!s.unlocked);$('status').textContent=s.unlocked?'Unlocked · '+s.recordCount+' encrypted records':s.exists?'Locked · encrypted vault found':'No vault created yet';$('dot').classList.toggle('on',s.unlocked);$('unlock').textContent=s.exists?'Unlock vault':'No vault yet';$('unlock').disabled=!s.exists;$('create').disabled=s.exists}
async function act(fn){try{say('Working…');const result=await fn();say(typeof result==='string'?result:JSON.stringify(result));await refresh()}catch(e){say(e.message,true)}}
$('unlock').onclick=()=>act(()=>request('vault.unlock',{passphrase:$('passphrase').value}));
$('create').onclick=()=>act(()=>request('vault.create',{passphrase:$('passphrase').value}));
$('lock').onclick=()=>act(()=>request('vault.lock'));
$('sync').onclick=()=>act(async()=>{const [tab]=await chrome.tabs.query({active:true,currentWindow:true});if(!tab?.id)throw new Error('Open a LifeLink tab first.');const result=await chrome.tabs.sendMessage(tab.id,{source:'lifelink-popup',action:'sync-vault'});if(!result?.ok)throw new Error(result?.error||'LifeLink tab could not sync.');return result.message});
$('csv').onchange=async e=>{const file=e.target.files?.[0];if(!file)return;await act(async()=>request('credentials.importCsv',{csv:await file.text()}));e.target.value=''};
$('fill').onclick=()=>act(()=>request('credentials.fill'));
$('list').onclick=()=>act(async()=>{const rows=await request('credentials.list');$('credentials').replaceChildren();rows.forEach(item=>{const row=document.createElement('div');row.style.padding='7px 0';row.style.borderBottom='1px solid var(--line)';row.textContent=(item.title||new URL(item.url).hostname)+' · '+(item.username||'No username');$('credentials').appendChild(row)});return rows.length+' saved login(s).'});
$('capture').onclick=()=>act(()=>request('cookies.capture',{url:$('site').value}));
$('restore').onclick=()=>act(()=>request('cookies.restore',{url:$('site').value}));
(async()=>{try{const [tab]=await chrome.tabs.query({active:true,currentWindow:true});if(tab?.url&&/^https?:/.test(tab.url))$('site').value=new URL(tab.url).origin;await refresh()}catch(e){say(e.message,true)}})();
