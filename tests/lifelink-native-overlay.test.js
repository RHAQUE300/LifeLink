'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const source = fs.readFileSync('lifelink-native-overlay.js', 'utf8');
const messages = [];
const frames = [];
const listeners = {};
let observed = null;
let mutationOptions = null;
const resizedOverlays = [];

function makeOverlay(id, style, rect, animationFrames = 0) {
  return {
    id,
    computedStyle: {
      position: 'fixed',
      zIndex: '50',
      display: 'block',
      visibility: 'visible',
      borderTopLeftRadius: '18px',
      ...style
    },
    rect,
    animationFrames,
    selectors: [],
    matches(selector) {
      return this.selectors.some(candidate => selector.includes(candidate));
    },
    getBoundingClientRect() { return this.rect; },
    getAnimations() {
      if (this.animationFrames > 0) {
        this.animationFrames--;
        return [{ playState: 'running' }];
      }
      return [];
    }
  };
}

const island = makeOverlay('island', {}, {
  left: 580, top: 80, right: 980, bottom: 360, width: 400, height: 280
}, 1);
const aiFull = makeOverlay('ai-full', { zIndex: '55', borderTopLeftRadius: '0px' }, {
  left: 0, top: 0, right: 1000, bottom: 700, width: 1000, height: 700
});
const hiddenModal = makeOverlay('hidden-modal', { zIndex: '60', visibility: 'hidden' }, {
  left: 100, top: 100, right: 600, bottom: 500, width: 500, height: 400
});
const lowPriorityControl = makeOverlay('dock', { zIndex: '20' }, {
  left: 200, top: 620, right: 800, bottom: 680, width: 600, height: 60
});
const nonFixed = makeOverlay('page-card', { position: 'relative', zIndex: '999' }, {
  left: 100, top: 100, right: 400, bottom: 300, width: 300, height: 200
});
const nestedPrompt = makeOverlay('nested-prompt', {
  position: 'absolute', zIndex: '15'
}, {
  left: 260, top: 180, right: 620, bottom: 420, width: 360, height: 240
});
nestedPrompt.selectors = ['.prompt-dialog', '[role="dialog"]'];
nestedPrompt.parentElement = island;
const nestedMenu = makeOverlay('nested-menu', {
  position: 'absolute', zIndex: '12'
}, {
  left: 610, top: 350, right: 790, bottom: 510, width: 180, height: 160
});
nestedMenu.selectors = ['.dropdown-menu'];
nestedMenu.parentElement = island;

const document = {
  body: {
    children: [island, aiFull, hiddenModal, lowPriorityControl, nonFixed],
    querySelectorAll(selector) {
      assert.equal(selector, 'body *');
      return [island, aiFull, hiddenModal, lowPriorityControl, nonFixed, nestedPrompt, nestedMenu];
    }
  },
  documentElement: { clientWidth: 1000, clientHeight: 700 },
  addEventListener(name, callback, capture) {
    listeners['document:' + name] = { callback, capture };
  }
};
const window = {
  document,
  innerWidth: 1000,
  innerHeight: 700,
  chrome: { webview: { postMessage(message) { messages.push(message); } } },
  getComputedStyle(element) { return element.computedStyle; },
  MutationObserver: class {
    constructor(callback) { observed = callback; }
    observe(target, options) { mutationOptions = { target, options }; }
  },
  ResizeObserver: class {
    constructor(callback) { this.callback = callback; }
    observe(element) { resizedOverlays.push(element.id); }
  },
  addEventListener(name, callback, options) {
    listeners['window:' + name] = { callback, options };
  },
  requestAnimationFrame(callback) {
    frames.push(callback);
    return frames.length;
  }
};

vm.runInNewContext(source, { window });
const api = window.LifeLinkNativeOverlay;
assert.ok(api && typeof api.start === 'function' && typeof api.publish === 'function',
  'the compositor must expose explicit start and publish methods');
assert.equal(api.start(), true, 'the WebView2 session must start the coordinator');
assert.ok(observed && mutationOptions, 'dynamic overlays must be observed');
assert.equal(mutationOptions.target, document.body, 'the coordinator must monitor LifeLink body overlays');
assert.equal(mutationOptions.options.subtree, true, 'nested overlay changes must trigger measurement');
assert.ok(listeners['window:resize'], 'window resizing must update overlay coordinates');
assert.ok(listeners['document:transitionrun'], 'overlay transitions must update native clipping');

while (frames.length) frames.shift()();
assert.ok(resizedOverlays.includes('ai-full') && resizedOverlays.includes('island') &&
  resizedOverlays.includes('nested-prompt') && resizedOverlays.includes('nested-menu'),
  'top-level and nested popup dimensions must be observed when asynchronous content changes their size');
assert.ok(messages.length >= 2, 'the compositor must publish initial geometry and transition frames');
const first = messages[0];
assert.equal(first.type, 'lifelink.nativeOverlayBounds');
assert.equal(first.overlays.length, 4,
  'the expanded AI window, quick island and nested prompt/menu must be exposed while hidden, low-priority and ordinary page elements stay behind');
const aiRect = first.overlays.find(item => item.width === 1 && item.height === 1);
assert.ok(aiRect, 'the expanded AI dialog must occupy the complete native viewport');
const islandRect = first.overlays.find(item => Math.abs(item.width - 0.4) < 0.0001);
assert.ok(islandRect, 'the quick island must retain its own normalized geometry');
assert.ok(first.overlays.some(item => Math.abs(item.width - 0.36) < 0.0001),
  'a nested prompt panel must be included even when it is absolutely positioned inside the Island');
assert.ok(first.overlays.some(item => Math.abs(item.width - 0.18) < 0.0001),
  'a nested popup menu must be included even when it is absolutely positioned inside the Island');
assert.equal(islandRect.left, 0.58);
assert.ok(Math.abs(islandRect.top - 80 / 700) < 0.00001);

hiddenModal.computedStyle.visibility = 'visible';
observed([]);
while (frames.length) frames.shift()();
assert.equal(messages.at(-1).overlays.length, 5,
  'a newly displayed dialog must be composed without dropping existing top-level and nested overlays');

console.log('LifeLink native multi-overlay compositor regressions passed.');
