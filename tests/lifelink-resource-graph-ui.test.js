const assert=require('node:assert/strict');const fs=require('node:fs');const html=fs.readFileSync('index.html','utf8');
for(const action of ['resourcerelationadd','resourcerelationremove','resourcerelationaccept','resourcerelationdismiss'])assert.ok(html.includes(action+':')||html.includes('data-a="'+action+'"'),'missing Resource Graph action '+action);
assert.ok(html.includes('Related-resource suggestions'),'Resource Index must show explainable relationship suggestions');
assert.ok(html.includes('graph.reconcile(S)'),'Resource Graph must reconcile when the Resource Index is opened');
console.log('LifeLink Resource Graph UI tests passed.');