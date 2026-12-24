const assert = require('node:assert/strict');
const fs = require('node:fs');

const swift = fs.readFileSync('macos/LifeLinkMac/LifeLinkMac.swift', 'utf8');
const workflow = fs.readFileSync('.github/workflows/build-macos.yml', 'utf8');
const readme = fs.readFileSync('macos/README.md', 'utf8');

for (const [needle, label] of [
  ['websiteDataStore = .default()', 'persistent WebKit website data'],
  ['@objc private func goBack()', 'native back navigation'],
  ['@objc private func goForward()', 'native forward navigation'],
  ['@objc private func reloadPage()', 'native reload control'],
  ['@objc private func goHome()', 'native home control'],
  ['@objc private func focusAddressBar()', 'keyboard address focus'],
  ['@objc private func openAddress(', 'address/search submission'],
  ['estimatedProgress', 'load progress feedback'],
  ['runOpenPanelWith', 'native file chooser'],
  ['decideDestinationUsing', 'native download destination'],
  ['applicationShouldTerminateAfterLastWindowClosed', 'normal macOS window lifecycle'],
  ['url.user == nil', 'credential-free URL validation'],
  ['WKScriptMessageHandler', 'native JavaScript message bridge'],
  ['lifelinkNative', 'LifeLink VPN message handler registration'],
  ['message.frameInfo.isMainFrame', 'main-frame-only VPN bridge access'],
  ['securityOrigin.host == "rhaque300.github.io"', 'LifeLink-origin-only VPN bridge access'],
  ['net.tunnelblick.tunnelblick', 'Tunnelblick application discovery'],
  ['writeTunnelblickProfile', 'validated OpenVPN profile hand-off'],
  ['block-outside-dns', 'removal of Windows-only OpenVPN directives'],
  ['LifeLink cannot verify Tunnelblick', 'honest tunnel-state limitation']
]) {
  assert.ok(swift.includes(needle), 'macOS shell is missing ' + label);
}

assert.ok(workflow.includes('lipo "$APP/Contents/MacOS/LifeLink" -verify_arch arm64'),
  'lipo must receive the executable before -verify_arch for Apple silicon validation');
assert.ok(workflow.includes('lipo "$APP/Contents/MacOS/LifeLink" -verify_arch x86_64'),
  'lipo must receive the executable before -verify_arch for Intel validation');
assert.ok(!workflow.includes('lipo -verify_arch arm64 "$APP/Contents/MacOS/LifeLink"'),
  'do not regress to the invalid lipo argument order');
assert.ok(workflow.includes('lipo -archs "$APP/Contents/MacOS/LifeLink"'),
  'the workflow must report the universal binary architecture set');
assert.ok(workflow.includes('hdiutil create'), 'the workflow must package the app as a DMG');
assert.ok(workflow.includes('LifeLink-macOS-Universal-Portable.zip'),
  'the workflow must keep a portable app ZIP as a fallback');
assert.ok(workflow.includes('ditto -c -k --sequesterRsrc --keepParent'),
  'the portable ZIP must preserve macOS app-bundle metadata');
assert.ok(readme.includes('LifeLink-macOS-Universal.dmg'),
  'the README must identify the primary DMG installer');
assert.ok(readme.includes('LifeLink-macOS-Universal-Portable.zip'),
  'the README must identify the portable recovery archive');
assert.ok(readme.includes('notarised'), 'distribution signing limitations must be documented');
assert.ok(readme.includes('Tunnelblick'), 'the macOS VPN fallback must be documented');
assert.ok(readme.includes('Import to Tunnelblick'), 'the macOS VPN hand-off action must be documented');

console.log('LifeLink macOS shell and universal packaging regression tests passed.');
