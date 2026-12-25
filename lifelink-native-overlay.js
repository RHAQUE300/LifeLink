(function (root) {
  'use strict';

  const doc = root.document;
  let started = false;
  let frameId = null;
  let observer = null;
  let resizeObserver = null;
  const observedOverlays = new WeakSet();

  function hasNativeBridge() {
    return !!(root.chrome && root.chrome.webview &&
      typeof root.chrome.webview.postMessage === 'function');
  }

  function publishFrame() {
    frameId = null;
    if (!doc || !doc.body || !hasNativeBridge()) return;

    const viewportWidth = Math.max(1, Number(root.innerWidth) ||
      Number(doc.documentElement && doc.documentElement.clientWidth) || 1);
    const viewportHeight = Math.max(1, Number(root.innerHeight) ||
      Number(doc.documentElement && doc.documentElement.clientHeight) || 1);
    const overlays = [];
    let hasRunningTransition = false;

    // LifeLink's floating islands and dialogs are independent direct body
    // children. Discovering by computed style prevents feature-specific
    // allowlists from silently missing new overlays added in later releases.
    for (const element of Array.from(doc.body.children || [])) {
      let style;
      try {
        style = root.getComputedStyle(element);
      } catch {
        continue;
      }

      const zIndex = Number.parseFloat(style.zIndex);
      if (style.position !== 'fixed' ||
          !Number.isFinite(zIndex) || zIndex < 40 ||
          style.display === 'none' || style.visibility !== 'visible') {
        continue;
      }
      if (resizeObserver && !observedOverlays.has(element)) {
        try {
          resizeObserver.observe(element);
          observedOverlays.add(element);
        } catch {
          // An element can be detached while a render is being reconciled.
        }
      }

      let rect;
      try {
        rect = element.getBoundingClientRect();
      } catch {
        continue;
      }
      if (!rect) continue;

      const left = Math.max(0, Math.min(viewportWidth, Number(rect.left) || 0));
      const top = Math.max(0, Math.min(viewportHeight, Number(rect.top) || 0));
      const right = Math.max(left, Math.min(viewportWidth,
        Number.isFinite(rect.right) ? rect.right : left + (Number(rect.width) || 0)));
      const bottom = Math.max(top, Math.min(viewportHeight,
        Number.isFinite(rect.bottom) ? rect.bottom : top + (Number(rect.height) || 0)));
      const width = right - left;
      const height = bottom - top;
      if (width < 1 || height < 1) continue;

      const radius = Math.max(0, Number.parseFloat(style.borderTopLeftRadius) || 0);
      overlays.push({
        left: left / viewportWidth,
        top: top / viewportHeight,
        width: width / viewportWidth,
        height: height / viewportHeight,
        radius: Math.min(radius, Math.min(width, height) / 2) /
          Math.min(viewportWidth, viewportHeight)
      });

      try {
        if (typeof element.getAnimations === 'function' &&
            element.getAnimations().some(animation => animation.playState === 'running')) {
          hasRunningTransition = true;
        }
      } catch {
        // Browser animation inspection is optional; geometry remains valid.
      }
    }

    try {
      root.chrome.webview.postMessage({
        type: 'lifelink.nativeOverlayBounds',
        overlays
      });
    } catch {
      // Navigation and shutdown may briefly invalidate the native bridge.
    }

    // Continue measuring while an overlay is morphing so the native clip
    // follows its entrance and exit instead of jumping to its final size.
    if (hasRunningTransition && typeof root.requestAnimationFrame === 'function') {
      frameId = root.requestAnimationFrame(publishFrame);
    }
  }

  function schedulePublish() {
    if (frameId !== null) return;
    if (typeof root.requestAnimationFrame === 'function') {
      frameId = root.requestAnimationFrame(publishFrame);
    } else {
      publishFrame();
    }
  }

  function start() {
    if (!doc || !doc.body || !hasNativeBridge()) return false;
    if (started) {
      schedulePublish();
      return true;
    }

    started = true;
    if (typeof root.MutationObserver === 'function') {
      observer = new root.MutationObserver(schedulePublish);
      observer.observe(doc.body, {
        attributes: true,
        attributeFilter: ['class', 'style', 'hidden'],
        childList: true,
        subtree: true
      });
    }
    if (typeof root.ResizeObserver === 'function') {
      resizeObserver = new root.ResizeObserver(schedulePublish);
    }

    root.addEventListener('resize', schedulePublish, { passive: true });
    root.addEventListener('scroll', schedulePublish, true);
    doc.addEventListener('transitionrun', schedulePublish, true);
    doc.addEventListener('transitionend', schedulePublish, true);
    doc.addEventListener('animationstart', schedulePublish, true);
    doc.addEventListener('animationend', schedulePublish, true);
    schedulePublish();
    return true;
  }

  function publish() {
    if (!started && !start()) return false;
    schedulePublish();
    return true;
  }

  root.LifeLinkNativeOverlay = Object.freeze({ start, publish });
  if (doc && doc.body) start();
})(typeof window !== 'undefined' ? window : globalThis);
