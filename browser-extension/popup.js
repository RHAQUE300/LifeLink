const status=document.getElementById('status');
const enable=document.getElementById('enable');
const requested=['bookmarks','history','tabs','downloads'];
async function refresh(){
 const granted=await chrome.permissions.getAll();
 const list=granted.permissions||[];
 status.textContent='Enabled: '+(list.filter(x=>requested.includes(x)).join(', ')||'none');
 enable.textContent=requested.every(x=>list.includes(x))?'Refresh access':'Enable browser data access';
}
enable.addEventListener('click',async()=>{
 const granted=await chrome.permissions.request({permissions:requested});
 status.textContent=granted?'Browser access enabled.':'Permission request was not accepted.';
 await refresh();
});
refresh();