'use strict';
const $=id=>document.getElementById(id);
const say=(message,error=false)=>{$('message').textContent=message;$('message').classList.toggle('error',error)};
async function request(action,payload={}){const response=await chrome.runtime.sendMessage({action,payload});if(!response?.ok)throw new Error(response?.error||'LifeLink request failed.');return response.result}
const optionalPermissions=[['perm-bookmarks','bookmarks'],['perm-history','history'],['perm-tabs','tabs'],['perm-downloads','downloads']];
async function refreshPermissions(){
 try{
  const granted=await chrome.permissions.getAll(),active=new Set(granted.permissions||[]);
  optionalPermissions.forEach(([id,permission])=>{const el=$(id);el.checked=active.has(permission);el.disabled=false});
 }catch(error){optionalPermissions.forEach(([id])=>{$(id).disabled=true});say('Could not read browser permissions: '+error.message,true)}
}
optionalPermissions.forEach(([id,permission])=>{
 $(id).addEventListener('change',async()=>{
  const control=$(id),enable=control.checked;control.disabled=true;
  try{
   const changed=enable?await chrome.permissions.request({permissions:[permission]}):await chrome.permissions.remove({permissions:[permission]});
   if(!changed)control.checked=!enable;
   say(changed?(enable?'Enabled ':'Disabled ')+permission+' access.':'Permission was not changed.');
  }catch(error){control.checked=!enable;say(error.message,true)}
  finally{control.disabled=false;await refreshPermissions()}
 });
});
async function refresh(){const s=await request('vault.status');$('locked').classList.toggle('hidden',s.unlocked);$('unlocked').classList.toggle('hidden',!s.unlocked);$('status').textContent=s.unlocked?'Unlocked · '+s.recordCount+' encrypted records':s.exists?'Locked · encrypted vault found':'No vault created yet';$('dot').classList.toggle('on',s.unlocked);$('unlock').textContent=s.exists?'Unlock vault':'No vault yet';$('unlock').disabled=!s.exists;$('create').disabled=s.exists}
async function act(fn){try{say('Working…');const result=await fn();say(typeof result==='string'?result:JSON.stringify(result));await refresh()}catch(e){say(e.message,true)}}
$('unlock').onclick=()=>act(()=>request('vault.unlock',{passphrase:$('passphrase').value}));
$('create').onclick=()=>act(()=>request('vault.create',{passphrase:$('passphrase').value}));
$('lock').onclick=()=>act(()=>request('vault.lock'));
$('sync').onclick=()=>say('Use Export encrypted vault here, then import the file in LifeLink. For the reverse direction, export from LifeLink and import it here.');
$('exportVault').onclick=()=>act(async()=>{const result=await request('vault.exportEncrypted');const blob=new Blob([JSON.stringify(result.vault,null,2)],{type:'application/json'});const url=URL.createObjectURL(blob);const a=document.createElement('a');a.href=url;a.download='lifelink-browser-vault.json';a.click();setTimeout(()=>URL.revokeObjectURL(url),1500);return 'Encrypted vault exported. Import the JSON file into LifeLink.'});
$('importVault').onclick=()=>$('vaultFile').click();
$('vaultFile').onchange=async e=>{const file=e.target.files?.[0];if(!file)return;await act(async()=>{const snapshot=JSON.parse(await file.text());if(!snapshot||snapshot.kdf!=='PBKDF2-SHA256')throw new Error('This is not a supported LifeLink encrypted vault file.');return request('vault.importEncrypted',{vault:snapshot,passphrase:$('passphrase').value})});e.target.value=''};
$('csv').onchange=async e=>{const file=e.target.files?.[0];if(!file)return;await act(async()=>request('credentials.importCsv',{csv:await file.text()}));e.target.value=''};
$('captureReturn').onclick=()=>act(async()=>{const [tab]=await chrome.tabs.query({active:true,currentWindow:true});if(!tab?.url)throw new Error('No active website tab.');const origin=new URL(tab.url).origin;const granted=await chrome.permissions.request({permissions:['activeTab'],origins:[origin+'/*']});if(!granted)throw new Error('Grant temporary access to this tab to capture its return URL.');return request('session.captureCurrentTab')});
$('fill').onclick=()=>act(async()=>{const [tab]=await chrome.tabs.query({active:true,currentWindow:true});if(!tab?.url)throw new Error('No active website tab.');const origin=new URL(tab.url).origin;const granted=await chrome.permissions.request({permissions:['scripting','activeTab'],origins:[origin+'/*']});if(!granted)throw new Error('Grant the requested site and autofill permissions to continue.');return request('credentials.fill')});
$('list').onclick=()=>act(async()=>{const rows=await request('credentials.list');$('credentials').replaceChildren();rows.forEach(item=>{const row=document.createElement('div');row.style.padding='7px 0';row.style.borderBottom='1px solid var(--line)';row.textContent=(item.title||new URL(item.url).hostname)+' · '+(item.username||'No username');$('credentials').appendChild(row)});return rows.length+' saved login(s).'});
$('capture').onclick=()=>act(async()=>{const url=new URL($('site').value);const granted=await chrome.permissions.request({permissions:['cookies'],origins:[url.origin+'/*']});if(!granted)throw new Error('Cookie and site access were not granted.');return request('cookies.capture',{url:url.href})});
$('restore').onclick=()=>act(async()=>{const url=new URL($('site').value);const granted=await chrome.permissions.request({permissions:['cookies'],origins:[url.origin+'/*']});if(!granted)throw new Error('Cookie and site access were not granted.');return request('cookies.restore',{url:url.href})});
(async()=>{try{const [tab]=await chrome.tabs.query({active:true,currentWindow:true});if(tab?.url&&/^https?:/.test(tab.url))$('site').value=new URL(tab.url).origin;await Promise.all([refresh(),refreshPermissions()])}catch(e){say(e.message,true)}})();
