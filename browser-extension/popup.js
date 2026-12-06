'use strict';
const $=id=>document.getElementById(id);
const say=(message,error=false)=>{$('message').textContent=message;$('message').classList.toggle('error',error)};
async function request(action,payload={}){const response=await chrome.runtime.sendMessage({action,payload});if(!response?.ok)throw new Error(response?.error||'LifeLink request failed.');return response.result}
const optionalPermissions=[['perm-bookmarks','bookmarks'],['perm-history','history'],['perm-tabs','tabs'],['perm-downloads','downloads'],['perm-cookies','cookies'],['perm-scripting','scripting']];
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
async function refresh(){const s=await request('vault.status');$('locked').classList.toggle('hidden',s.unlocked);$('unlocked').classList.toggle('hidden',!s.unlocked);$('status').textContent=s.unlocked?'Unlocked · '+s.recordCount+' encrypted records':s.exists?'Locked · encrypted vault found':'No vault created yet';$('dot').classList.toggle('on',s.unlocked);$('unlock').textContent=s.exists?'Unlock vault':'No vault yet';$('unlock').disabled=!s.exists;$('create').disabled=s.exists;$('resetVault').classList.toggle('hidden',!s.exists)}
async function act(fn){try{say('Working…');const result=await fn();say(typeof result==='string'?result:JSON.stringify(result));await refresh()}catch(e){say(e.message,true)}}
const passphraseField=$('passphrase'),revealPassphrase=$('togglePassphrase');
revealPassphrase.onclick=()=>{
 const visible=passphraseField.type==='text';
 passphraseField.type=visible?'password':'text';
 revealPassphrase.textContent=visible?'Show':'Hide';
 revealPassphrase.setAttribute('aria-label',visible?'Show passphrase':'Hide passphrase');
 revealPassphrase.setAttribute('aria-pressed',String(!visible));
 passphraseField.focus();
};
const submitVault=action=>act(async()=>{
 const phrase=passphraseField.value;
 if(!phrase)throw new Error('Enter your vault passphrase.');
 if(action==='vault.create'&&phrase.length<12)throw new Error('Use a passphrase with at least 12 characters.');
 const result=await request(action,{passphrase:phrase});
 passphraseField.value='';
 if(passphraseField.type==='text'){passphraseField.type='password';revealPassphrase.textContent='Show';revealPassphrase.setAttribute('aria-label','Show passphrase');revealPassphrase.setAttribute('aria-pressed','false')}
 return result;
});
$('unlock').onclick=()=>submitVault('vault.unlock');
$('create').onclick=()=>submitVault('vault.create');
passphraseField.addEventListener('keydown',event=>{
 if(event.key==='Enter'){event.preventDefault();const button=$('unlock').disabled?$('create'):$('unlock');if(!button.disabled)button.click()}
});
$('lock').onclick=()=>act(()=>request('vault.lock'));
$('resetVault').onclick=async()=>{
 const approved=confirm('Permanently delete the encrypted vault stored in this browser profile? This cannot be undone. It does not delete the LifeLink account vault or any other browser profile. Export the encrypted vault first if you may need its contents.');
 if(!approved)return;
 await act(()=>request('vault.reset'));
};
$('openLifeLink').onclick=()=>act(async()=>{
 const target='https://rhaque300.github.io/LifeLink/#/apps';
 try{
  const tabs=await chrome.tabs.query({url:'https://rhaque300.github.io/LifeLink/*'});
  const existing=tabs.find(tab=>Number.isInteger(tab.id));
  if(existing){await chrome.tabs.update(existing.id,{active:true});return 'Focused the existing LifeLink tab. Open Apps → Browser to manage this profile.'}
 }catch(_){}
 const tab=await chrome.tabs.create({url:target,active:true});
 return tab?.id?'Opened LifeLink. Open Apps → Browser to manage this profile.':'LifeLink tab opened.';
});
$('exportVault').onclick=()=>act(async()=>{const result=await request('vault.exportEncrypted');const blob=new Blob([JSON.stringify(result.vault,null,2)],{type:'application/json'});const url=URL.createObjectURL(blob);const a=document.createElement('a');a.href=url;a.download='lifelink-browser-vault.json';a.click();setTimeout(()=>URL.revokeObjectURL(url),1500);return 'Encrypted vault exported. Import the JSON file into LifeLink.'});
$('importVault').onclick=()=>$('vaultFile').click();
$('vaultFile').onchange=async e=>{const file=e.target.files?.[0];if(!file)return;await act(async()=>{const snapshot=JSON.parse(await file.text());if(!snapshot||snapshot.kdf!=='PBKDF2-SHA256')throw new Error('This is not a supported LifeLink encrypted vault file.');return request('vault.importEncrypted',{vault:snapshot,passphrase:$('passphrase').value})});e.target.value=''};
$('csv').onchange=async e=>{const file=e.target.files?.[0];if(!file)return;await act(async()=>request('credentials.importCsv',{csv:await file.text()}));e.target.value=''};
$('captureReturn').onclick=()=>act(async()=>{const [tab]=await chrome.tabs.query({active:true,currentWindow:true});if(!tab?.url)throw new Error('No active website tab.');const granted=await chrome.permissions.request({permissions:['activeTab']});if(!granted)throw new Error('Grant temporary access to this tab to capture its return URL.');return request('session.captureCurrentTab')});
$('fill').onclick=()=>act(async()=>{const [tab]=await chrome.tabs.query({active:true,currentWindow:true});if(!tab?.url)throw new Error('No active website tab.');const granted=await chrome.permissions.request({permissions:['scripting','activeTab']});if(!granted)throw new Error('Grant the requested site and autofill permissions to continue.');return request('credentials.fill')});
$('list').onclick=()=>act(async()=>{const rows=await request('credentials.list');$('credentials').replaceChildren();rows.forEach(item=>{const row=document.createElement('div');row.style.padding='7px 0';row.style.borderBottom='1px solid var(--line)';row.textContent=(item.title||new URL(item.url).hostname)+' · '+(item.username||'No username');$('credentials').appendChild(row)});return rows.length+' saved login(s).'});
$('allowSite').onclick=()=>act(async()=>{
 const url=new URL($('site').value);if(!['http:','https:'].includes(url.protocol))throw new Error('Enter an HTTP or HTTPS website URL.');
 const granted=await chrome.permissions.request({origins:[url.origin+'/*']});
 if(!granted)throw new Error('Website access was not granted for '+url.origin+'.');
 return 'Site access granted for '+url.origin+'.';
});
$('captureSiteData').onclick=()=>act(async()=>{
 const url=new URL($('site').value);if(!['http:','https:'].includes(url.protocol))throw new Error('Enter an HTTP or HTTPS website URL.');
 const granted=await chrome.permissions.request({permissions:['cookies','scripting'],origins:[url.origin+'/*']});
 if(!granted)throw new Error('Grant cookies, scripting and site access to capture this website.');
 return request('site.capture',{url:url.href});
});
$('capture').onclick=()=>act(async()=>{const url=new URL($('site').value);const granted=await chrome.permissions.request({permissions:['cookies'],origins:[url.origin+'/*']});if(!granted)throw new Error('Cookie and site access were not granted.');return request('cookies.capture',{url:url.href})});
$('restore').onclick=()=>act(async()=>{const url=new URL($('site').value);const granted=await chrome.permissions.request({permissions:['cookies'],origins:[url.origin+'/*']});if(!granted)throw new Error('Cookie and site access were not granted.');return request('cookies.restore',{url:url.href})});
(async()=>{try{const [tab]=await chrome.tabs.query({active:true,currentWindow:true});if(tab?.url&&/^https?:/.test(tab.url))$('site').value=new URL(tab.url).origin;await Promise.all([refresh(),refreshPermissions()])}catch(e){say(e.message,true)}})();
