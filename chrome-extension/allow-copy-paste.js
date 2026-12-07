(() => {
  const CONTROLLER_KEY = "__xpgAllowCopyPaste";
  const STYLE_ID = "xpg-allow-copy-paste-style";

  if (window[CONTROLLER_KEY]) {
    window[CONTROLLER_KEY].enable();
    return;
  }

  const BLOCKED_EVENTS = [
    "contextmenu",
    "copy",
    "cut",
    "paste",
    "selectstart",
    "dragstart",
    "beforeinput",
    "input",
    "keydown",
    "keyup"
  ];

  const INLINE_BLOCK_ATTRS = [
    "oncontextmenu",
    "onselectstart",
    "oncopy",
    "oncut",
    "onpaste",
    "oninput",
    "ondragstart",
    "onkeydown",
    "onkeyup"
  ];

  const SELECTION_METHODS = [
    "removeAllRanges",
    "empty",
    "collapse",
    "collapseToStart",
    "collapseToEnd"
  ];

  const CSS_RULES = `
    * {
      user-select: text !important;
      -webkit-user-select: text !important;
      -moz-user-select: text !important;
      -ms-user-select: text !important;
    }

    ::selection {
      background: #3390ff !important;
      color: #ffffff !important;
    }

    ::-moz-selection {
      background: #3390ff !important;
      color: #ffffff !important;
    }
  `;

  let active = false;
  let observer = null;
  let rafId = 0;
  let domReadyHandler = null;
  const originalSelectionMethods = new Map();
  const modifiedOverlays = new Map();
  const patchedInputs = new WeakSet();
  const pendingNodes = new Set();

  function stopEventPropagation(e) {
    if (!active) return;
    e.stopImmediatePropagation();
  }

  function injectStyle() {
    if (document.getElementById(STYLE_ID)) return;
    const target = document.head || document.documentElement;
    if (!target) return;
    const style = document.createElement("style");
    style.id = STYLE_ID;
    style.textContent = CSS_RULES;
    target.appendChild(style);
  }

  function removeStyle() {
    const existing = document.getElementById(STYLE_ID);
    if (existing) existing.remove();
  }

  function patchSelectionPrototype() {
    if (typeof Selection === "undefined" || !Selection.prototype) return;
    for (const method of SELECTION_METHODS) {
      if (typeof Selection.prototype[method] !== "function") continue;
      if (!originalSelectionMethods.has(method)) {
        originalSelectionMethods.set(method, Selection.prototype[method]);
      }
      try {
        Selection.prototype[method] = function () {};
      } catch (_) {}
    }
  }

  function restoreSelectionPrototype() {
    if (typeof Selection === "undefined" || !Selection.prototype) return;
    for (const [method, original] of originalSelectionMethods.entries()) {
      try {
        Selection.prototype[method] = original;
      } catch (_) {}
    }
    originalSelectionMethods.clear();
  }

  function fixElement(el) {
    if (!el || el.nodeType !== 1) return;

    for (const attr of INLINE_BLOCK_ATTRS) {
      if (el.hasAttribute(attr)) {
        el.removeAttribute(attr);
      }
    }

    try {
      const computed = getComputedStyle(el);
      if (computed && computed.position === "absolute" && computed.inset === "0px") {
        if (!modifiedOverlays.has(el)) {
          modifiedOverlays.set(el, el.style.pointerEvents || "");
        }
        el.style.pointerEvents = "none";
      }
    } catch (_) {}

    if (el.tagName === "INPUT" || el.tagName === "TEXTAREA") {
      if (!patchedInputs.has(el)) {
        patchedInputs.add(el);
        el.addEventListener("paste", stopEventPropagation, true);
        el.addEventListener("input", stopEventPropagation, true);
      }
    }
  }

  function processElementsBatched(elements) {
    if (!active || !elements.length) return;
    const BATCH = 150;
    let index = 0;

    function step() {
      if (!active) return;
      const end = Math.min(index + BATCH, elements.length);
      for (; index < end; index++) {
        fixElement(elements[index]);
      }
      if (index < elements.length) {
        requestAnimationFrame(step);
      }
    }

    requestAnimationFrame(step);
  }

  function sweepSubtree(root) {
    if (!active || !root) return;
    const list = [];
    if (root.nodeType === 1) list.push(root);
    if (typeof root.querySelectorAll === "function") {
      const descendants = root.querySelectorAll("*");
      for (let i = 0; i < descendants.length; i++) {
        list.push(descendants[i]);
      }
    }
    if (list.length <= 150) {
      for (let i = 0; i < list.length; i++) fixElement(list[i]);
    } else {
      processElementsBatched(list);
    }
  }

  function flushPendingNodes() {
    rafId = 0;
    if (!active || pendingNodes.size === 0) {
      pendingNodes.clear();
      return;
    }
    const batch = Array.from(pendingNodes);
    pendingNodes.clear();
    for (const node of batch) {
      sweepSubtree(node);
    }
  }

  function startObserver() {
    if (observer || !document.documentElement) return;
    observer = new MutationObserver((mutations) => {
      if (!active) return;
      for (const mutation of mutations) {
        if (mutation.addedNodes && mutation.addedNodes.length) {
          for (const node of mutation.addedNodes) {
            if (node && node.nodeType === 1) {
              pendingNodes.add(node);
            }
          }
        }
      }
      if (pendingNodes.size > 0 && !rafId) {
        rafId = requestAnimationFrame(flushPendingNodes);
      }
    });
    observer.observe(document.documentElement, {
      childList: true,
      subtree: true
    });
  }

  function stopObserver() {
    if (observer) {
      observer.disconnect();
      observer = null;
    }
    if (rafId) {
      cancelAnimationFrame(rafId);
      rafId = 0;
    }
    pendingNodes.clear();
  }

  function enable() {
    if (active) return;
    active = true;

    injectStyle();
    patchSelectionPrototype();

    for (const type of BLOCKED_EVENTS) {
      document.addEventListener(type, stopEventPropagation, true);
    }

    if (document.documentElement) {
      sweepSubtree(document.documentElement);
      startObserver();
    }

    if (document.readyState === "loading") {
      domReadyHandler = () => {
        if (!active) return;
        injectStyle();
        sweepSubtree(document.documentElement);
        startObserver();
      };
      document.addEventListener("DOMContentLoaded", domReadyHandler, { once: true });
    }
  }

  function disable() {
    if (!active) return;
    active = false;

    if (domReadyHandler) {
      document.removeEventListener("DOMContentLoaded", domReadyHandler);
      domReadyHandler = null;
    }

    stopObserver();
    removeStyle();
    restoreSelectionPrototype();

    for (const type of BLOCKED_EVENTS) {
      document.removeEventListener(type, stopEventPropagation, true);
    }

    for (const [el, prevPointerEvents] of modifiedOverlays.entries()) {
      try {
        el.style.pointerEvents = prevPointerEvents;
      } catch (_) {}
    }
    modifiedOverlays.clear();
  }

  window[CONTROLLER_KEY] = {
    enable,
    disable,
    isActive: () => active
  };

  enable();
})();
