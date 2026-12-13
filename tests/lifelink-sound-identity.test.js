const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const root = path.resolve(__dirname, '..');
const html = fs.readFileSync(path.join(root, 'index.html'), 'utf8');
const worker = fs.readFileSync(path.join(root, 'service-worker.js'), 'utf8');
const project = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/LifeLink.Desktop.csproj'), 'utf8');
const native = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/LifeLinkNativeSound.cs'), 'utf8');
const desktop = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/MainWindow.xaml.cs'), 'utf8');
const xaml = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/MainWindow.xaml'), 'utf8');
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


const master = fs.readFileSync(path.join(library, 'motif-master.wav'));
const sampleRate = master.readUInt32LE(24);
function signatureMagnitude(frequency, startSeconds, duration = 0.12) {
  const count = Math.floor(duration * sampleRate);
  const offset = Math.floor(startSeconds * sampleRate);
  let real = 0;
  let imaginary = 0;
  for (let i = 0; i < count; i++) {
    const window = 0.5 - 0.5 * Math.cos(2 * Math.PI * i / (count - 1));
    const sample = master.readInt16LE(44 + (offset + i) * 2) / 32768 * window;
    const phase = 2 * Math.PI * frequency * i / sampleRate;
    real += sample * Math.cos(phase);
    imaginary -= sample * Math.sin(phase);
  }
  return Math.hypot(real, imaginary);
}
for (const cue of [
  { note: 'D5', frequency: 587.33, start: 0.04 },
  { note: 'F#5', frequency: 739.99, start: 0.43 },
  { note: 'A5', frequency: 880, start: 0.82 },
  { note: 'E6', frequency: 1318.51, start: 1.21 }
]) {
  const target = signatureMagnitude(cue.frequency, cue.start);
  const competing = Math.max(...[
    587.33, 739.99, 880, 1318.51
  ].filter(frequency => frequency !== cue.frequency)
    .map(frequency => signatureMagnitude(frequency, cue.start)));
  assert.ok(target > competing * 1.8,
    'signature master must audibly present ' + cue.note + ' in the expected note window');
}

const identity = JSON.parse(fs.readFileSync(path.join(library, 'identity.json'), 'utf8'));
assert.deepEqual(identity.signature.notes, ['D5','F#5','A5','E6']);
assert.equal(identity.format.sampleRateHz, 44100);
assert.equal(identity.format.channels, 1);
assert.ok(html.includes('function playLifeLinkSound('), 'UI must play the shared WAV library');
assert.ok(html.includes('lifeLinkSoundCategoryKeys'), 'sound categories must be independently configurable');
assert.ok(html.includes("playLifeLinkSound('task-complete','feedback')"), 'task completion must use the sonic identity');
assert.ok(html.includes("type:'lifelink.soundPreferences'"), 'desktop host must receive current lifecycle sound preferences');
assert.ok(worker.includes('v12-permanent-sonic-identity'), 'PWA cache must be versioned for the new sound library');
assert.ok(worker.includes('assets/sounds/startup.wav') && worker.includes('assets/sounds/motif-master.wav'),
  'PWA must precache signature and lifecycle assets for offline playback');
assert.ok(worker.includes('|wav|'), 'PWA static asset caching must include WAV files');
assert.ok(project.includes('../../assets/sounds/*.wav') && project.includes('Assets/Sounds/'),
  'desktop build must package the WAV library beside the executable');
assert.ok(native.includes('MediaPlayer') && native.includes('"Assets", "Sounds"'),
  'desktop lifecycle playback must use the packaged WAV files');
assert.ok(desktop.includes('LifeLinkNativeSound.Play("startup"') && desktop.includes('LifeLinkNativeSound.Play("shutdown"'),
  'desktop startup and shutdown must play the permanent signature');
assert.ok(desktop.includes('LifeLinkNativeSound.Play("app-close"'),
  'closing the workspace window must use the distinct app-close cue');
assert.ok(desktop.includes('Shell_NotifyIcon') && desktop.includes('RestoreFromTray') && desktop.includes('Quit LifeLink'),
  'background mode must provide a notification-area entry point and an explicit quit action');
assert.ok(desktop.includes('_runInBackground && !_forceTerminateRequested'),
  'window close must respect the persisted background-running preference');
assert.ok(desktop.includes('ExitOverlay.Visibility = Visibility.Visible') && desktop.includes('CompleteApplicationTermination()'),
  'full termination must display the branded closing surface before process shutdown');
assert.ok(xaml.includes('x:Name="LoadingOverlay"') && xaml.includes('x:Name="ExitOverlay"') &&
  xaml.includes('Assets/lifelink-icon-192.png') && xaml.includes('Text="LifeLink"'),
  'desktop startup and termination surfaces must show the LifeLink logo and name');
assert.ok(html.includes('function lifeLinkSendDesktopSoundPreferences()') &&
  html.includes('loadUserSession();\n  lifeLinkSendDesktopSoundPreferences();'),
  'native lifecycle preferences must refresh after a user session is loaded');
assert.ok(html.includes('Updates download in the background and are applied when you fully quit LifeLink.'),
  'update guidance must distinguish closing the window from fully quitting the background process');
assert.ok(html.includes("runInBackground:true") &&
  html.includes("['runInBackground','Keep LifeLink running in the background when closed','checkbox']") &&
  html.includes("['appSounds','App launch, close and switching sounds','checkbox']") &&
  html.includes("runInBackground:S?.p?.runInBackground!==false"),
  'background-running preference must be persisted and sent to the native desktop host');

assert.ok(html.includes("system:'systemSounds',interaction:'clickSounds',apps:'appSounds',feedback:'feedbackSounds',notifications:'notificationSounds'"),
  'system, interaction, app, feedback and notification sounds must be independently muteable');
assert.ok(html.includes("['systemSounds','Startup and shutdown sounds','checkbox']") &&
  html.includes("['appSounds','App launch, close and switching sounds','checkbox']") &&
  html.includes("['feedbackSounds','Success, warning and error sounds','checkbox']"),
  'settings must expose category-level mute controls');
assert.ok(html.includes("playLifeLinkSound(target.parentElement.open?'dropdown-close':'dropdown-open','interaction')"),
  'dropdown opening and closing must use matching short cues');
assert.ok(html.includes('function lifeLinkOpenCloseClickKind(target)'),
  'explicit Open/Show/Expand and Close/Hide/Collapse controls must be classified');
assert.ok(html.includes("playLifeLinkSound(openCloseCue,'interaction')"),
  'open and close clicks must reuse the expand/collapse sound family');
assert.ok(html.includes("function closeBrowser(){\\n void playLifeLinkSound('dropdown-close','interaction');"),
  'closing the inline browser surface must use the collapse-style close cue');
assert.ok(html.includes("playLifeLinkSound(checked?'toggle-on':'toggle-off','interaction')"),
  'toggle state changes must use distinct on/off sounds');
assert.ok(html.includes("playLifeLinkSound(activeBrowserApp?'app-switch':'app-launch','apps')") &&
  html.includes("function closeBrowser(){\\n void playLifeLinkSound('dropdown-close','interaction');"),
  'app launch/switch and explicit close clicks must use their intended cue families');
assert.ok(html.includes("playLifeLinkSound(kind,'feedback')"),
  'success, warning and error outcomes must use feedback variants');
const iconExtractor = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/AppIconExtractor.cs'), 'utf8');
const inventory = fs.readFileSync(path.join(root, 'desktop/LifeLink.Desktop/DeviceInventory.cs'), 'utf8');
assert.ok(iconExtractor.includes('SHGetFileInfo(parsingName') && iconExtractor.includes('SHParseDisplayName'),
  'packaged Windows apps must try both shell parsing-name and PIDL icon lookup');
assert.ok(inventory.includes('FirstAvailableIcon(AppIconExtractor.FromPath(app.ShortcutPath), AppIconExtractor.FromAppId(app.AppId))'),
  'installed PWAs must fall back from shortcut icon to their Windows app identity');


assert.ok(html.includes("LifeLink’s master sound level across startup and shutdown, app, interface, feedback and notification sounds"),
  'the master-volume helper must accurately describe all sound categories');
assert.ok(html.includes('This app is inside Waydroid. Its Android package icon is not yet exported to Windows'),
  'Android icon fallback must explain why the image is unavailable');
assert.ok(html.includes('LifeLink checked the PWA shortcut and its Windows AppsFolder identity'),
  'PWA icon fallback must explain the lookup paths already attempted');
assert.ok(html.includes('LifeLink checked the supplied site icon and common favicon paths'),
  'website icon fallback must explain which favicon paths were tried');

console.log('LifeLink permanent sonic identity tests passed.');
