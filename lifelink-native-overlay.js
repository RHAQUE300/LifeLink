(function (root) {
  'use strict';

  const doc = root.document;
  let started = false;
  let frameId = null;
  let observer = null;
  let resizeObserver = null;
  const observedOverlays = new WeakSet();
  const markedPopupSurfaces = new Set();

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

    // Discover popup surfaces throughout the complete document, not only
    // direct body children. Prompts, menus and nested dialogs are often mounted
    // inside feature roots; the old top-level-only scan silently missed them.
    const overlaySelector = [
      '#modal-backdrop', '#modal-card', '#island', '#toast', '#browser-modal',
      '#ai-full', '#pwa-install-notice', '.modal', '.modal-dialog', '.modal-card',
      '.popup', '.popup-card', '.popup-panel', '.prompt', '.prompt-dialog',
      '.popover', '.popover-panel', '.dropdown-menu', '.context-menu',
      '.smart-break-backdrop', '.smart-break-panel',
      '.ll-vault-dialog-backdrop', '.ll-vault-dialog',
      '.focus-workspace-overlay', '.dismiss-reason-picker',
      '.task-bubble-switcher', '.task-bubble-more-menu',
      '[role="dialog"]', '[role="alertdialog"]', '[role="menu"]',
      '[role="listbox"]', '[aria-modal="true"]', '[popover]',
      'dialog[open]', '[data-popup]', '[data-overlay]'
    ].join(',');
    const popupSurfaceSelector = [
      '#modal-card', '#island', '#toast', '#browser-modal', '#ai-full',
      '#pwa-install-notice', '.smart-break-panel', '.ll-vault-dialog',
      '.focus-workspace-overlay', '.dismiss-reason-picker',
      '.task-bubble-switcher', '.task-bubble-more-menu',
      '.modal', '.modal-dialog', '.modal-content', '.modal-card', '.popup',
      '.popup-card', '.popup-panel', '.prompt', '.prompt-dialog',
      '.popover', '.popover-panel', '.dropdown-menu', '.context-menu',
      '.notification-popup', '.dialog', '.dialog-panel', '.menu-panel',
      '.command-menu', '.quick-menu', '.tooltip-popup',
      '[role="dialog"]', '[role="alertdialog"]', '[role="menu"]',
      '[role="listbox"]', '[aria-modal="true"]', '[popover]',
      'dialog[open]', '[data-popup]'
    ].join(',');
    const backdropSelector = '#modal-backdrop,.smart-break-backdrop,.ll-vault-dialog-backdrop';
    const currentPopupSurfaces = new Set();
    const matches = (element, selector) => {
      try { return typeof element.matches === 'function' && element.matches(selector); }
      catch { return false; }
    };
    // Lightweight document shims used by the compositor tests may not expose
    // querySelectorAll; production WebView2 documents always use full traversal.
    const candidates = typeof doc.querySelectorAll === 'function'
      ? Array.from(doc.querySelectorAll('body *'))
      : Array.from(doc.body.children || []);

    for (const element of candidates) {
      let style;
      try {
        style = root.getComputedStyle(element);
      } catch {
        continue;
      }

      if (element.hidden || style.display === 'none' ||
          style.visibility !== 'visible' || Number.parseFloat(style.opacity) <= 0.01) {
        continue;
      }

      const zIndex = Number.parseFloat(style.zIndex);
      let semanticOverlay = false;
      let popupSurface = false;
      let isBackdrop = false;
      try {
        semanticOverlay = matches(element, overlaySelector) ||
          matches(element, ':popover-open');
        popupSurface = matches(element, popupSurfaceSelector);
        isBackdrop = matches(element, backdropSelector);
      } catch {
        // Unsupported selector features fall back to computed positioning.
      }
      const positionedOverlay =
        (style.position === 'fixed' && Number.isFinite(zIndex) && zIndex >= 40) ||
        (style.position === 'absolute' && Number.isFinite(zIndex) && zIndex >= 10);

      // Apply the glass material to nested panel/content elements as well as
      // the outer positioned overlay. A modal's inner card is often static.
      if (popupSurface && !isBackdrop) {
        currentPopupSurfaces.add(element);
        element.classList.add('lifelink-native-popup-surface');
      }
      if (!semanticOverlay && !positionedOverlay) continue;

      // Navigation chrome is fixed too, but it is not a popup surface.
      if (matches(element, '#app-header,#dock,#ll-startup-screen')) continue;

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

    for (const element of markedPopupSurfaces) {
      if (!currentPopupSurfaces.has(element)) {
        element.classList.remove('lifelink-native-popup-surface');
        markedPopupSurfaces.delete(element);
      }
    }
    for (const element of currentPopupSurfaces) markedPopupSurfaces.add(element);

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
