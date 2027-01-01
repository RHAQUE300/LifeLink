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
  ['url.user == nil', 'credential-free URL validation']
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
assert.ok(workflow.includes('  workflow_run:\n    workflows: ["Release LifeLink Desktop (Windows)"]\n    types: [completed]\n    branches: [main]') &&
  workflow.includes("github.event.workflow_run.conclusion == 'success'"),
  'every successful Windows release workflow must trigger a universal macOS build');
assert.ok(workflow.includes("      - 'macos/**'") &&
  workflow.includes("      - '.github/workflows/build-macos.yml'"),
  'macOS host and packaging changes must trigger a universal rebuild');
assert.ok(workflow.includes('EVENT_RELEASE_TAG') &&
  workflow.includes('"$GITHUB_EVENT_NAME" == "workflow_run"') &&
  workflow.includes('gh release list --repo RHAQUE300/LifeLink --limit 1'),
  'automatic builds must attach to the exact published release or latest release after macOS-only changes');
assert.ok(readme.includes('LifeLink-macOS-Universal.dmg'),
  'the README must identify the primary DMG installer');
assert.ok(readme.includes('LifeLink-macOS-Universal-Portable.zip'),
  'the README must identify the portable recovery archive');
assert.ok(readme.includes('notarised'), 'distribution signing limitations must be documented');
assert.doesNotMatch(readme, /VPN|WireGuard|Network Extension/i, 'the macOS guide must not advertise or document built-in VPN functionality');
assert.doesNotMatch(swift, /VPN|WireGuard|writeVpnProfile|openExternalVpn|externalVpnHandoff/i, 'the macOS shell must contain no VPN functionality or handoff');

console.log('LifeLink macOS shell and universal packaging regression tests passed.');
