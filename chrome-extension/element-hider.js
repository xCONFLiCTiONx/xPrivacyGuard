(() => {
  if (window.__xpgElementHiderLoaded) return;
  window.__xpgElementHiderLoaded = true;

  const STYLE_ID = "xpg-element-hider-styles";
  const SHADOW_STYLE_ID = "xpg-element-hider-shadow-styles";
  const TOAST_ID = "xpg-element-hider-toast";
  const PICKER_OVERLAY_ID = "xpg-element-hider-picker-overlay";
  const PICKER_BANNER_ID = "xpg-element-hider-picker-banner";

  let styleTag = null;
  let observer = null;
  let lastRightClickedRule = null;
  let cachedCssRules = "";
  let shadowRafPending = false;
  let pickerActive = false;
  let pickerOverlay = null;
  let pickerBanner = null;
  let pickerSelectorEl = null;
  let pickerTarget = null;

  function getCurrentHostname() {
    return (window.location.hostname || "").toLowerCase();
  }

  function applyStylesToShadowRoots(root, cssRules) {
    if (!root) return;
    const walker = document.createTreeWalker(root, NodeFilter.SHOW_ELEMENT, null, false);
    while (walker.nextNode()) {
      const node = walker.currentNode;
      if (node.shadowRoot) {
        let shadowStyle = node.shadowRoot.getElementById(SHADOW_STYLE_ID);
        if (!cssRules) {
          if (shadowStyle) shadowStyle.remove();
        } else {
          if (!shadowStyle) {
            shadowStyle = document.createElement("style");
            shadowStyle.id = SHADOW_STYLE_ID;
            node.shadowRoot.appendChild(shadowStyle);
          }
          if (shadowStyle.textContent !== cssRules) {
            shadowStyle.textContent = cssRules;
          }
        }
        applyStylesToShadowRoots(node.shadowRoot, cssRules);
      }
    }
  }

  function scheduleShadowStyleSync() {
    if (shadowRafPending) return;
    shadowRafPending = true;
    requestAnimationFrame(() => {
      shadowRafPending = false;
      try {
        applyStylesToShadowRoots(document.documentElement, cachedCssRules);
      } catch (_) {}
    });
  }

  function applyCssRules(cssRules) {
    cachedCssRules = cssRules;
    if (!cssRules) {
      if (styleTag) styleTag.textContent = "";
      scheduleShadowStyleSync();
      return;
    }

    const host = document.head || document.documentElement;
    if (host) {
      if (!styleTag || !host.contains(styleTag)) {
        styleTag = document.getElementById(STYLE_ID) || document.createElement("style");
        styleTag.id = STYLE_ID;
        host.appendChild(styleTag);
      }
      if (styleTag.textContent !== cssRules) {
        styleTag.textContent = cssRules;
      }
    }
    scheduleShadowStyleSync();
  }

  async function loadAndApplyHiddenStyles() {
    try {
      const hostname = getCurrentHostname();
      if (!hostname) return;
      const result = await chrome.storage.local.get(["hiddenElements"]);
      const siteRules = (result && result.hiddenElements && typeof result.hiddenElements === "object")
        ? result.hiddenElements
        : {};
      const rules = Array.isArray(siteRules[hostname]) ? siteRules[hostname] : [];
      applyCssRules(rules.join("\n\n"));
    } catch (_) {}
  }

  function initObserver() {
    if (observer || !document.documentElement) return;
    observer = new MutationObserver(() => {
      if (cachedCssRules) {
        if (!styleTag || !(document.head || document.documentElement).contains(styleTag)) {
          applyCssRules(cachedCssRules);
        } else {
          scheduleShadowStyleSync();
        }
      }
    });
    observer.observe(document.documentElement, { childList: true, subtree: true });
  }

  function getElementPath(el) {
    if (el.id) {
      return `#${CSS.escape(el.id)}`;
    }
    if (el.hasAttribute("data-qa")) {
      return `[data-qa="${CSS.escape(el.getAttribute("data-qa"))}"]`;
    }
    if (el.hasAttribute("data-testid")) {
      return `[data-testid="${CSS.escape(el.getAttribute("data-testid"))}"]`;
    }
    if (el.hasAttribute("aria-label")) {
      return `[aria-label="${CSS.escape(el.getAttribute("aria-label"))}"]`;
    }
    const tag = el.tagName.toLowerCase();
    const classes = Array.from(el.classList || []).filter((c) => (
      !c.startsWith("_") &&
      !c.includes("jw-") &&
      c.length > 2
    ));
    if (classes.length > 0) {
      return `${tag}.${classes.map((c) => CSS.escape(c)).join(".")}`;
    }
    const parent = el.parentElement;
    if (parent) {
      const index = Array.from(parent.children).indexOf(el) + 1;
      return `${parent.tagName.toLowerCase()} > ${tag}:nth-child(${index})`;
    }
    return tag;
  }

  function buildHideRule(el) {
    const path = getElementPath(el);
    return `${path} {\n    display: none !important;\n}`;
  }

  function isOwnUiElement(el) {
    if (!el || el.nodeType !== Node.ELEMENT_NODE) return false;
    return Boolean(
      el.closest(`#${TOAST_ID}`) ||
      el.closest(`#${PICKER_OVERLAY_ID}`) ||
      el.closest(`#${PICKER_BANNER_ID}`)
    );
  }

  async function saveRuleForCurrentSite(ruleToAdd) {
    const hostname = getCurrentHostname();
    if (!hostname || !ruleToAdd) return false;
    const result = await chrome.storage.local.get(["hiddenElements"]);
    const siteRules = (result && result.hiddenElements && typeof result.hiddenElements === "object")
      ? { ...result.hiddenElements }
      : {};
    const existing = Array.isArray(siteRules[hostname]) ? [...siteRules[hostname]] : [];
    if (!existing.includes(ruleToAdd)) {
      existing.push(ruleToAdd);
    }
    siteRules[hostname] = existing;
    await chrome.storage.local.set({ hiddenElements: siteRules });
    applyCssRules(existing.join("\n\n"));
    return true;
  }

  async function removeRuleForCurrentSite(ruleToRemove) {
    const hostname = getCurrentHostname();
    if (!hostname || !ruleToRemove) return false;
    const result = await chrome.storage.local.get(["hiddenElements"]);
    const siteRules = (result && result.hiddenElements && typeof result.hiddenElements === "object")
      ? { ...result.hiddenElements }
      : {};
    const existing = Array.isArray(siteRules[hostname]) ? [...siteRules[hostname]] : [];
    const idx = existing.indexOf(ruleToRemove);
    if (idx === -1) return false;
    existing.splice(idx, 1);
    if (existing.length === 0) {
      delete siteRules[hostname];
    } else {
      siteRules[hostname] = existing;
    }
    await chrome.storage.local.set({ hiddenElements: siteRules });
    applyCssRules(existing.join("\n\n"));
    return true;
  }

  function showNotificationPopup(ruleToUndo) {
    const existing = document.getElementById(TOAST_ID);
    if (existing) existing.remove();

    const banner = document.createElement("div");
    banner.id = TOAST_ID;
    banner.style.cssText = [
      "position: fixed",
      "bottom: 20px",
      "right: 20px",
      "z-index: 2147483647",
      "background: #151518",
      "color: #f4f4f5",
      "padding: 10px 14px",
      "border-radius: 8px",
      "border: 1px solid #2c2c33",
      "box-shadow: 0 8px 24px rgba(0, 0, 0, 0.65)",
      "display: flex",
      "align-items: center",
      "gap: 10px",
      "font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif",
      "font-size: 12.5px",
      "transition: opacity 0.35s ease",
      "opacity: 1"
    ].join("; ");

    const statusSpan = document.createElement("span");
    statusSpan.textContent = "Element hidden!";
    statusSpan.style.cssText = "font-weight: 600; color: #f4f4f5;";

    const undoBtn = document.createElement("button");
    undoBtn.type = "button";
    undoBtn.textContent = "Undo";
    undoBtn.style.cssText = [
      "background: #f38020",
      "color: #121214",
      "border: none",
      "padding: 5px 10px",
      "border-radius: 6px",
      "cursor: pointer",
      "font-weight: 700",
      "font-size: 12px"
    ].join("; ");

    const manageBtn = document.createElement("button");
    manageBtn.type = "button";
    manageBtn.textContent = "Manage";
    manageBtn.style.cssText = [
      "background: #222227",
      "color: #f4f4f5",
      "border: 1px solid #2c2c33",
      "padding: 5px 10px",
      "border-radius: 6px",
      "cursor: pointer",
      "font-weight: 600",
      "font-size: 12px"
    ].join("; ");

    const closeBtn = document.createElement("button");
    closeBtn.type = "button";
    closeBtn.textContent = "×";
    closeBtn.setAttribute("aria-label", "Dismiss notification");
    closeBtn.style.cssText = [
      "background: transparent",
      "color: #a1a1aa",
      "border: none",
      "cursor: pointer",
      "font-size: 16px",
      "padding: 0 4px",
      "line-height: 1"
    ].join("; ");

    banner.append(statusSpan, undoBtn, manageBtn, closeBtn);
    (document.body || document.documentElement).appendChild(banner);

    let fadeTimer = null;
    let isHovered = false;

    function dismissNow() {
      banner.style.opacity = "0";
      document.removeEventListener("click", dismissOnClick);
      setTimeout(() => banner.remove(), 350);
    }

    function startTimer() {
      if (fadeTimer) clearTimeout(fadeTimer);
      fadeTimer = setTimeout(() => {
        if (!isHovered) dismissNow();
      }, 7000);
    }

    function dismissOnClick(e) {
      if (!banner.contains(e.target)) {
        dismissNow();
      }
    }

    banner.addEventListener("mouseenter", () => {
      isHovered = true;
      if (fadeTimer) clearTimeout(fadeTimer);
    });
    banner.addEventListener("mouseleave", () => {
      isHovered = false;
      startTimer();
    });
    setTimeout(() => document.addEventListener("click", dismissOnClick), 0);

    undoBtn.addEventListener("click", async (e) => {
      e.stopPropagation();
      const restored = await removeRuleForCurrentSite(ruleToUndo);
      if (restored) {
        statusSpan.textContent = "Element restored!";
        undoBtn.style.display = "none";
        setTimeout(dismissNow, 1200);
      }
    });

    manageBtn.addEventListener("click", (e) => {
      e.stopPropagation();
      chrome.runtime.sendMessage({ action: "openElementHiderOptions" }).catch(() => {});
      banner.remove();
      document.removeEventListener("click", dismissOnClick);
    });

    closeBtn.addEventListener("click", (e) => {
      e.stopPropagation();
      dismissNow();
    });

    startTimer();
  }

  function stopElementPicker() {
    if (!pickerActive) return;
    pickerActive = false;
    pickerTarget = null;
    document.removeEventListener("mousemove", onPickerMouseMove, true);
    document.removeEventListener("click", onPickerClick, true);
    document.removeEventListener("keydown", onPickerKeyDown, true);
    document.removeEventListener("contextmenu", onPickerContextMenu, true);
    if (pickerOverlay) {
      pickerOverlay.remove();
      pickerOverlay = null;
    }
    if (pickerBanner) {
      pickerBanner.remove();
      pickerBanner = null;
      pickerSelectorEl = null;
    }
  }

  function onPickerMouseMove(event) {
    if (!pickerActive) return;
    const el = event.target;
    if (!el || el.nodeType !== Node.ELEMENT_NODE || isOwnUiElement(el)) return;
    if (el.tagName === "HTML" || el.tagName === "BODY") {
      pickerTarget = null;
      if (pickerOverlay) pickerOverlay.style.display = "none";
      if (pickerSelectorEl) pickerSelectorEl.textContent = "Hover over an element to hide";
      return;
    }

    pickerTarget = el;
    const rect = el.getBoundingClientRect();
    if (pickerOverlay) {
      pickerOverlay.style.display = "block";
      pickerOverlay.style.top = `${rect.top}px`;
      pickerOverlay.style.left = `${rect.left}px`;
      pickerOverlay.style.width = `${rect.width}px`;
      pickerOverlay.style.height = `${rect.height}px`;
    }
    if (pickerSelectorEl) {
      const selector = getElementPath(el);
      pickerSelectorEl.textContent = selector.length > 64 ? `${selector.slice(0, 61)}…` : selector;
    }
  }

  function onPickerClick(event) {
    if (!pickerActive) return;
    if (isOwnUiElement(event.target)) return;
    event.preventDefault();
    event.stopPropagation();
    event.stopImmediatePropagation();

    const target = pickerTarget || event.target;
    stopElementPicker();
    if (!target || !target.tagName || target.tagName === "HTML" || target.tagName === "BODY") return;

    const ruleToAdd = buildHideRule(target);
    saveRuleForCurrentSite(ruleToAdd).then((saved) => {
      if (saved) showNotificationPopup(ruleToAdd);
    }).catch(() => {});
  }

  function onPickerKeyDown(event) {
    if (event.key === "Escape") {
      event.preventDefault();
      event.stopPropagation();
      stopElementPicker();
    }
  }

  function onPickerContextMenu(event) {
    if (!pickerActive) return;
    event.preventDefault();
    stopElementPicker();
  }

  function startElementPicker() {
    if (pickerActive) {
      stopElementPicker();
      return;
    }
    pickerActive = true;
    pickerTarget = null;

    pickerOverlay = document.createElement("div");
    pickerOverlay.id = PICKER_OVERLAY_ID;
    pickerOverlay.style.cssText = [
      "position: fixed",
      "display: none",
      "pointer-events: none",
      "z-index: 2147483646",
      "border: 2px solid #f38020",
      "background: rgba(243, 128, 32, 0.16)",
      "border-radius: 3px",
      "box-sizing: border-box",
      "transition: top 0.04s, left 0.04s, width 0.04s, height 0.04s"
    ].join("; ");

    pickerBanner = document.createElement("div");
    pickerBanner.id = PICKER_BANNER_ID;
    pickerBanner.style.cssText = [
      "position: fixed",
      "top: 14px",
      "left: 50%",
      "transform: translateX(-50%)",
      "z-index: 2147483647",
      "background: #151518",
      "color: #f4f4f5",
      "border: 1px solid #f38020",
      "border-radius: 8px",
      "padding: 8px 12px",
      "box-shadow: 0 8px 24px rgba(0, 0, 0, 0.7)",
      "display: flex",
      "align-items: center",
      "gap: 10px",
      "font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif",
      "font-size: 12px"
    ].join("; ");

    const badge = document.createElement("span");
    badge.textContent = "ELEMENT HIDER";
    badge.style.cssText = "color: #f38020; font-weight: 700; font-size: 10.5px; letter-spacing: 0.05em;";

    pickerSelectorEl = document.createElement("code");
    pickerSelectorEl.textContent = "Hover over an element and click to hide";
    pickerSelectorEl.style.cssText = [
      "background: #121214",
      "color: #faad3f",
      "border: 1px solid #2c2c33",
      "border-radius: 4px",
      "padding: 2px 6px",
      "font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace",
      "font-size: 11.5px",
      "max-width: 340px",
      "overflow: hidden",
      "text-overflow: ellipsis",
      "white-space: nowrap"
    ].join("; ");

    const cancelBtn = document.createElement("button");
    cancelBtn.type = "button";
    cancelBtn.textContent = "Cancel (Esc)";
    cancelBtn.style.cssText = [
      "background: #222227",
      "color: #f4f4f5",
      "border: 1px solid #2c2c33",
      "border-radius: 5px",
      "padding: 4px 8px",
      "cursor: pointer",
      "font-weight: 600",
      "font-size: 11.5px"
    ].join("; ");
    cancelBtn.addEventListener("click", (e) => {
      e.preventDefault();
      e.stopPropagation();
      stopElementPicker();
    });

    pickerBanner.append(badge, pickerSelectorEl, cancelBtn);
    const root = document.body || document.documentElement;
    root.append(pickerOverlay, pickerBanner);

    document.addEventListener("mousemove", onPickerMouseMove, true);
    document.addEventListener("click", onPickerClick, true);
    document.addEventListener("keydown", onPickerKeyDown, true);
    document.addEventListener("contextmenu", onPickerContextMenu, true);
  }

  document.addEventListener("contextmenu", (event) => {
    if (!event || !event.target || pickerActive) return;
    const el = event.target;
    if (!el.tagName || el.tagName === "HTML" || el.tagName === "BODY" || isOwnUiElement(el)) {
      lastRightClickedRule = null;
      return;
    }
    lastRightClickedRule = buildHideRule(el);
  });

  chrome.storage.onChanged.addListener((changes, areaName) => {
    if (areaName === "local" && changes.hiddenElements) {
      loadAndApplyHiddenStyles();
    }
  });

  chrome.runtime.onMessage.addListener((request, sender, sendResponse) => {
    if (!request) return;
    if (request.action === "hideElementClicked") {
      if (!lastRightClickedRule) {
        sendResponse({ success: false, error: "No target element selected." });
        return;
      }
      const ruleToAdd = lastRightClickedRule;
      saveRuleForCurrentSite(ruleToAdd).then((saved) => {
        if (saved) showNotificationPopup(ruleToAdd);
        sendResponse({ success: saved });
      }).catch((err) => {
        sendResponse({ success: false, error: err && err.message ? err.message : String(err) });
      });
      return true;
    }

    if (request.action === "startElementPicker") {
      startElementPicker();
      sendResponse({ success: true, active: pickerActive });
      return true;
    }
  });

  loadAndApplyHiddenStyles();
  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", initObserver);
  } else {
    initObserver();
  }
})();
