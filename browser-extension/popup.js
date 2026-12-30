'use strict';

const $ = id => document.getElementById(id);
const SOURCE = 'lifelink-browser-runtime';
const request = async (action, payload = {}) => {
  const response = await chrome.runtime.sendMessage({ source: SOURCE, action, payload });
  if (!response?.ok) throw new Error(response?.error || 'LifeLink background import failed.');
  return response.result;
};
const say = (message, error = false) => {
  $('message').textContent = message;
  $('message').classList.toggle('error', error);
};
const fmtTime = value => {
  const time = Number(value) || 0;
  if (!time) return 'Not yet';
  return new Date(time).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' });
};
const number = value => Number(value || 0).toLocaleString();

let topSitesPermissionGranted = false;

function showStats(stats, permissionState) {
  if (Array.isArray(permissionState?.permissions)) topSitesPermissionGranted = permissionState.permissions.includes('topSites');
  $('connectPanel').classList.add('hidden');
  $('statsPanel').classList.remove('hidden');
  const connected = stats.state === 'connected' || stats.state === 'connected-degraded';
  $('liveDot').classList.toggle('on', connected);
  const intervalLabel = Number(stats.syncIntervalMs) === 10000 ? '10-second channel' : '30-second recovery';
  $('liveStatus').textContent = connected ? 'Import-only background sync active · ' + intervalLabel :
    stats.state === 'error' ? 'Background sync needs attention' : 'Waiting for browser permissions or account setup';
  $('account').textContent = stats.accountEmail || '—';
  $('profile').textContent = (stats.browser || 'Browser') + ' · ' + (stats.profile || 'Profile');
  $('records').textContent = number(stats.totalRecords);
  $('scanned').textContent = number(stats.scanned);
  $('lastSync').textContent = fmtTime(stats.lastSuccessAt);
  $('nextSync').textContent = fmtTime(stats.nextSyncAt);
  const counts = stats.lastBatchCounts || {};
  $('bookmarkHistory').textContent = number(counts.bookmarks) + ' · ' + number(counts.history);
  $('quicklinksCount').textContent = topSitesPermissionGranted ? number(counts.quicklinks) + ' imported' : 'Not enabled';
  $('quicklinksOptIn').classList.toggle('hidden', topSitesPermissionGranted);
  $('cookieDownloads').textContent = number(counts.cookies) + ' · ' + number(counts.downloads) + ' · ' + number(counts.tabs);
  $('cloudWrite').textContent = stats.cloudWrite ? 'Updated LifeLink cloud vault' : 'No new records to transfer';
  if (stats.lastError) say(stats.lastError, true);
  else if (stats.statusPublishError) say('Data import completed, but LifeLink could not publish the latest statistics: ' + stats.statusPublishError, true);
  else if (Array.isArray(stats.unsupported) && stats.unsupported.length) {
    $('limitations').textContent = 'Import-only mode. ' + stats.unsupported.join(' ');
  }
}

async function refresh() {
  try {
    const status = await request('sync.status');
    if (status.connected && status.vaultUnlocked && status.stats?.state) {
      $('connectPanel').classList.add('hidden');
      $('unlockPanel').classList.add('hidden');
      showStats(status.stats, status.permissions);
      $('account').textContent = status.accountEmail || status.stats.accountEmail || '—';
    } else if (status.connected) {
      $('connectPanel').classList.add('hidden');
      $('statsPanel').classList.add('hidden');
      $('unlockPanel').classList.remove('hidden');
      $('unlockPassphrase').focus();
    } else {
      $('connectPanel').classList.remove('hidden');
      $('unlockPanel').classList.add('hidden');
      $('statsPanel').classList.add('hidden');
      $('dot').classList.toggle('on', false);
      $('status').textContent = 'Connect to your LifeLink account';
      if (status.accountEmail) $('email').value = status.accountEmail;
    }
  } catch (error) { say(error.message, true); }
}

$('connectForm').addEventListener('submit', async event => {
  event.preventDefault();
  const button = $('connect');
  button.disabled = true;
  say('Requesting read-only browser access…');
  try {
    // This single first-run prompt grants the read-only APIs and host access
    // needed for a complete profile scan. No permission prompts occur per cycle.
    const granted = await chrome.permissions.request({
      permissions: ['bookmarks', 'history', 'downloads', 'cookies', 'tabs'],
      origins: ['http://*/*', 'https://*/*']
    });
    if (!granted) throw new Error('Read access was not granted. Automatic import remains disabled.');
    say('Signing in and locating your account library…');
    const result = await request('account.connect', {
      email: $('email').value.trim(),
      password: $('password').value,
      passphrase: $('passphrase').value
    });
    $('password').value = '';
    $('passphrase').value = '';
    say('Connected. Background import is running silently.');
    await refresh();
  } catch (error) {
    say(error.message, true);
  } finally { button.disabled = false; }
});

async function disconnectExtensionAccount() {
  try {
    await request('account.disconnect');
    $('statsPanel').classList.add('hidden');
    $('unlockPanel').classList.add('hidden');
    $('connectPanel').classList.remove('hidden');
    say('Signed out. Background import has stopped.');
    await refresh();
  } catch (error) { say(error.message, true); }
}
$('disconnect').addEventListener('click', disconnectExtensionAccount);
$('disconnectLocked').addEventListener('click', disconnectExtensionAccount);
$('unlockVault').addEventListener('click', async () => {
  const button = $('unlockVault'); button.disabled = true; say('Unlocking the account library…');
  try {
    const result = await request('account.unlock', { passphrase: $('unlockPassphrase').value });
    $('unlockPassphrase').value = '';
    say('Library unlocked. Background import has resumed.');
    await refresh();
  } catch (error) { say(error.message, true); }
  finally { button.disabled = false; }
});

$('enableQuicklinks').addEventListener('click', async () => {
  const button = $('enableQuicklinks'); button.disabled = true;
  say('Requesting optional New Tab quicklink access…');
  try {
    const granted = await chrome.permissions.request({ permissions: ['topSites'] });
    if (!granted) { say('New Tab quicklinks were not enabled. All other browser imports will continue.'); return; }
    topSitesPermissionGranted = true;
    await request('sync.run');
    await refresh();
    say('New Tab quicklinks are enabled. LifeLink imported the URLs exposed by this browser.');
  } catch (error) { say(error.message, true); }
  finally { button.disabled = false; }
});

chrome.storage.onChanged.addListener((changes, area) => {
  if (area === 'local' && changes.lifelinkSyncStats) showStats(changes.lifelinkSyncStats.newValue || {});
});
refresh();
