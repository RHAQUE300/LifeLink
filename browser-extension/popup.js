'use strict';
const status=document.getElementById('status');
const controls=[
 {id:'bookmarks',permission:'bookmarks',label:'Bookmarks'},
 {id:'history',permission:'history',label:'Browsing history'},
 {id:'tabs',permission:'tabs',label:'Tabs'},
 {id:'downloads',permission:'downloads',label:'Downloads'}
];
async function refresh(){
 try{
  const granted=await chrome.permissions.getAll(),active=new Set(granted.permissions||[]);
  controls.forEach(item=>{const el=document.getElementById(item.id);el.checked=active.has(item.permission);el.disabled=false});
  const enabled=controls.filter(item=>active.has(item.permission)).map(item=>item.label);
  status.textContent=enabled.length?'Enabled: '+enabled.join(', '):'No optional browser permissions enabled.';
 }catch(error){status.textContent='Could not read permissions: '+String(error&&error.message||error);controls.forEach(item=>document.getElementById(item.id).disabled=true)}
}
controls.forEach(item=>{
 const el=document.getElementById(item.id);
 el.addEventListener('change',async()=>{
  el.disabled=true;status.textContent=(el.checked?'Requesting ':'Revoking ')+item.label.toLowerCase()+'…';
  try{
   if(el.checked){const ok=await chrome.permissions.request({permissions:[item.permission]});if(!ok)status.textContent=item.label+' permission was not granted.'}
   else{const ok=await chrome.permissions.remove({permissions:[item.permission]});if(!ok)status.textContent='Could not revoke '+item.label.toLowerCase()+'.'}
  }catch(error){status.textContent='Permission change failed: '+String(error&&error.message||error)}
  finally{await refresh()}
 });
});
refresh();