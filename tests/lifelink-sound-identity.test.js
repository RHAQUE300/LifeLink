const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.resolve(__dirname, '..');
const html = fs.readFileSync(path.join(root, 'index.html'), 'utf8');
const worker = fs.readFileSync(path.join(root, 'service-worker.js'), 'utf8');
const project = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/LifeLink.Desktop.csproj'), 'utf8');
const native = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/LifeLinkNativeSound.cs'), 'utf8');
const desktop = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/MainWindow.xaml.cs'), 'utf8');
const library = path.join(root, 'assets/sounds');
const expected = [
  'motif-master','startup','shutdown','app-launch','app-close','app-switch',
  'select','dropdown-open','dropdown-close','toggle-on','toggle-off',
  'success','notification','error','warning','task-complete'
];

for (const name of expected) {
  const file = path.join(library, name + '.wav');
  assert.ok(fs.existsSync(file), 'missing sonic identity asset: ' + name);
  const wav = fs.readFileSync(file);
  assert.equal(wav.toString('ascii', 0, 4), 'RIFF', name + ' must be a WAV/RIFF file');
  assert.equal(wav.toString('ascii', 8, 12), 'WAVE', name + ' must contain a WAVE header');
  assert.equal(wav.readUInt16LE(20), 1, name + ' must use PCM encoding');
  assert.equal(wav.readUInt16LE(22), 1, name + ' must be mono');
  assert.equal(wav.readUInt32LE(24), 44100, name + ' must use 44.1 kHz');
  assert.equal(wav.readUInt16LE(34), 16, name + ' must use 16-bit samples');
  assert.equal(wav.readUInt32LE(40), wav.length - 44, name + ' data length must match the WAV payload');
  assert.ok(wav.length > 4000 && wav.length < 300000, name + ' duration/size must remain UI-appropriate');
}

const identity = JSON.parse(fs.readFileSync(path.join(library, 'identity.json'), 'utf8'));
assert.deepEqual(identity.signature.notes, ['D5','F#5','A5','E6']);
assert.equal(identity.format.sampleRateHz, 44100);
assert.equal(identity.format.channels, 1);
assert.ok(html.includes('function playLifeLinkSound('), 'UI must play the shared WAV library');
assert.ok(html.includes('lifeLinkSoundCategoryKeys'), 'sound categories must be independently configurable');
assert.ok(html.includes("playLifeLinkSound('task-complete','feedback')"), 'task completion must use the sonic identity');
assert.ok(html.includes("type:'lifelink.soundPreferences'"), 'desktop host must receive current lifecycle sound preferences');
const shellVersion = worker.match(/^const VERSION = "([^"]+)";$/m);
assert.ok(shellVersion && /^v[0-9]+-[a-z0-9-]+$/i.test(shellVersion[1]),
  'PWA shell cache must use an explicit version so offline asset changes invalidate previous caches');
assert.notEqual(shellVersion[1], 'v26-resource-graph-microsoft-workspace-offline',
  'PWA shell cache must advance beyond the older Resource Index cache version');
assert.ok(worker.includes('new URL("lifelink-resource-index.js", APP_BASE).href'),
  'the current shell cache must include the Resource Index module');
assert.ok(worker.includes('assets/sounds/startup.wav') && worker.includes('assets/sounds/motif-master.wav'),
  'PWA must precache signature and lifecycle assets for offline playback');
assert.ok(worker.includes('|wav|'), 'PWA static asset caching must include WAV files');
assert.ok(project.includes('../../assets/sounds/*.wav') && project.includes('Assets/Sounds/'),
  'desktop build must package the WAV library beside the executable');
assert.ok(native.includes('MediaPlayer') && native.includes('"Assets", "Sounds"'),
  'desktop lifecycle playback must use the packaged WAV files');
assert.ok(desktop.includes('LifeLinkNativeSound.Play("startup"') && desktop.includes('LifeLinkNativeSound.Play("shutdown"'),
  'desktop startup and shutdown must play the permanent signature');

assert.ok(html.includes("system:'systemSounds',interaction:'clickSounds',apps:'appSounds',feedback:'feedbackSounds',notifications:'notificationSounds'"),
  'system, interaction, app, feedback and notification sounds must be independently muteable');
assert.ok(html.includes("['systemSounds','Startup and shutdown sounds','checkbox']") &&
  html.includes("['appSounds','App launch and switching sounds','checkbox']") &&
  html.includes("['feedbackSounds','Success, warning and error sounds','checkbox']"),
  'settings must expose category-level mute controls');
assert.ok(html.includes("playLifeLinkSound(target.parentElement.open?'dropdown-close':'dropdown-open','interaction')"),
  'dropdown opening and closing must use matching short cues');
assert.ok(html.includes("playLifeLinkSound(checked?'toggle-on':'toggle-off','interaction')"),
  'toggle state changes must use distinct on/off sounds');
assert.ok(html.includes("playLifeLinkSound('app-close','apps')") &&
  html.includes("playLifeLinkSound(activeBrowserApp?'app-switch':'app-launch','apps')"),
  'app opening, switching and closing must have distinct cues');
assert.ok(html.includes("playLifeLinkSound(kind,'feedback')"),
  'success, warning and error outcomes must use feedback variants');
const iconExtractor = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/AppIconExtractor.cs'), 'utf8');
const inventory = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/DeviceInventory.cs'), 'utf8');
assert.ok(iconExtractor.includes('SHGetFileInfo(parsingName') && iconExtractor.includes('SHParseDisplayName'),
  'packaged Windows apps must try both shell parsing-name and PIDL icon lookup');
assert.ok(inventory.includes('FirstAvailableIcon(AppIconExtractor.FromPath(app.ShortcutPath), AppIconExtractor.FromAppId(app.AppId))'),
  'installed PWAs must fall back from shortcut icon to their Windows app identity');

console.log('LifeLink permanent sonic identity tests passed.');
