const assert = require('node:assert/strict');
const vm = require('node:vm');
const { webcrypto } = require('node:crypto');
const { TextEncoder, TextDecoder } = require('node:util');
(async () => {
  const scope = { crypto:webcrypto, TextEncoder, TextDecoder, URL, btoa, atob, Date, String, Number, Map, Math, Object, Array, JSON };
  scope.window = scope; scope.globalThis = scope;
  vm.runInNewContext(require('node:fs').readFileSync('lifelink-browser-vault.js', 'utf8'), scope);
  const vault = scope.LifeLinkBrowserVault;
  const records = [
    { id:'a', title:'School portal', url:'https://school.example/portal', folder:'School', kind:'bookmark' },
    { id:'b', title:'History entry', url:'https://school.example/portal', folder:'History · Edge', kind:'history', lastVisitedAt:500 },
    { id:'bad', title:'Unsafe', url:'javascript:alert(1)', folder:'Bad', kind:'bookmark' },
    { id:'creds', title:'Embedded credentials', url:'https://user:pass@example.com/', kind:'bookmark' }
  ];
  const created = await vault.create('correct horse battery staple', records);
  assert.equal(created.vault.recordCount, 2, 'only safe HTTP(S) records should be encrypted');
  const unlocked = await vault.unlock(created.vault, 'correct horse battery staple');
  assert.equal(unlocked.records.length, 2);
  assert.equal(unlocked.records[0].url, 'https://school.example/portal');
  await assert.rejects(() => vault.unlock(created.vault, 'incorrect passphrase'), /did not unlock/);
  const merged = vault.mergeRecords(unlocked.records, [
    { id:'new', title:'School portal updated', url:'https://school.example/portal', folder:'School', kind:'bookmark', lastVisitedAt:1000 },
    { id:'c', title:'Calendar', url:'https://school.example/calendar', folder:'School', kind:'bookmark' }
  ]);
  assert.equal(merged.length, 3);
  assert.equal(merged.find(item => item.kind === 'bookmark' && item.folder === 'School').lastVisitedAt, 1000);
  const remoteUpdate = await vault.seal([
    { id:'remote', title:'Remote bookmark', url:'https://remote.example/', folder:'Remote', kind:'bookmark' }
  ], unlocked.key, created.vault);
  const openedWithExistingKey = await vault.open(remoteUpdate, unlocked.key);
  assert.equal(openedWithExistingKey.length, 1, 'an already unlocked device should decrypt a newer cloud snapshot without retaining the passphrase');
  const otherDevice = await vault.create('another secure passphrase for device two', []);
  await assert.rejects(() => vault.open(remoteUpdate, otherDevice.key), /did not unlock/,
    'a device with the wrong vault key must not read or replace the encrypted cloud snapshot');
  const multiDeviceMerge = vault.mergeRecords(merged, openedWithExistingKey);
  assert.equal(multiDeviceMerge.length, 4, 'two devices should be able to merge independent additions before re-encrypting');
  const updated = await vault.seal(multiDeviceMerge, unlocked.key, created.vault);
  const roundTrip = await vault.unlock(updated, 'correct horse battery staple');
  assert.equal(roundTrip.records.length, 4);
  console.log('LifeLink encrypted browser vault tests passed.');
})().catch(error => { console.error(error); process.exitCode = 1; });
