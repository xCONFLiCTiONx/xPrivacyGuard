if (typeof importScripts === "function") {
  importScripts(
    "filters/defaults.js",
    "filters/parser.js",
    "filters/network.js",
    "filters/procedural.js",
    "filters/storage.js",
    "filters/lists.js",
    "filters/engine.js",
    "cookies/manager.js"
  );
}

let syncQueue = Promise.resolve();
let debugMatchListenerRegistered = false;
function normalizeExcludedDomains(domains) {
  return Array.from(new Set(
    (Array.isArray(domains) ? domains : [])
      .filter((domain) => typeof domain === "string")
      .map((domain) => {
        const value = domain.trim();
        if (!value) return "";
        try {
          return new URL(value.includes("://") ? value : `https://${value}`)
            .hostname.toLowerCase().replace(/\.$/, "");
        } catch (err) {
          return "";
        }
      })
      .filter(Boolean)
  ));
}

function isDomainMuted(domain, list) {
  if (!domain || !list || !list.length) return false;
  const target = domain.toLowerCase();
  return list.some((item) => {
    const d = item.toLowerCase();
    return target === d || target.endsWith("." + d);
  });
}

async function applyTabMute(tabId, tabUrl) {
  if (typeof tabId !== "number" || tabId <= 0 || !chrome.tabs || !chrome.tabs.update) return;
  try {
    let url = tabUrl;
    if (!url && chrome.tabs.get) {
      const t = await chrome.tabs.get(tabId);
      url = t && t.url;
    }
    if (!url) return;
    const parsed = new URL(url);
    if (parsed.protocol !== "http:" && parsed.protocol !== "https:") return;
    const hostname = parsed.hostname.toLowerCase();
    const data = await chrome.storage.local.get(["mutedSites"]);
    const mutedList = normalizeExcludedDomains(data.mutedSites || []);
    const shouldMute = isDomainMuted(hostname, mutedList);
    if (shouldMute) {
      await chrome.tabs.update(tabId, { muted: true });
    }
  } catch (e) {}
}

async function applyAllMutedSites() {
  if (!chrome.tabs || !chrome.tabs.query || !chrome.tabs.update) return;
  try {
    const data = await chrome.storage.local.get(["mutedSites"]);
    const mutedList = normalizeExcludedDomains(data.mutedSites || []);
    const tabs = await chrome.tabs.query({});
    for (const tab of tabs) {
      if (tab.id && tab.url) {
        try {
          const parsed = new URL(tab.url);
          if (parsed.protocol !== "http:" && parsed.protocol !== "https:") continue;
          const hostname = parsed.hostname.toLowerCase();
          const shouldMute = isDomainMuted(hostname, mutedList);
          const isCurrentlyMuted = tab.mutedInfo && tab.mutedInfo.muted;
          if (shouldMute && !isCurrentlyMuted) {
            await chrome.tabs.update(tab.id, { muted: true });
          } else if (!shouldMute && isCurrentlyMuted) {
            await chrome.tabs.update(tab.id, { muted: false });
          }
        } catch (e) {}
      }
    }
  } catch (err) {
    console.error("xPrivacyGuard: Error applying muted sites:", err);
  }
}

function buildExcludePatterns(domains) {
  const patterns = [];
  for (const domain of domains) {
    patterns.push(`*://${domain}/*`);
    if (domain !== "localhost" && !/^\d+\.\d+\.\d+\.\d+$/.test(domain)) {
      patterns.push(`*://*.${domain}/*`);
    }
  }
  return patterns;
}

let allowCopyPasteSyncQueue = Promise.resolve();

function syncAllowCopyPasteScript(allowCopyPasteDomains) {
  allowCopyPasteSyncQueue = allowCopyPasteSyncQueue.catch(() => {}).then(async () => {
    const rawDomains = Array.isArray(allowCopyPasteDomains)
      ? allowCopyPasteDomains
      : ((await chrome.storage.local.get(["allowCopyPasteDomains"])).allowCopyPasteDomains || []);
    const domains = normalizeExcludedDomains(rawDomains);
    const patterns = buildExcludePatterns(domains);
    const scriptId = "xPrivacyGuard-allow-copy-paste";

    const registered = await chrome.scripting.getRegisteredContentScripts({ ids: [scriptId] });
    if (registered && registered.length > 0) {
      try {
        await chrome.scripting.unregisterContentScripts({ ids: [scriptId] });
      } catch (err) {
        if (!err || !err.message || !err.message.includes("does not exist")) {
          throw err;
        }
      }
    }

    if (!patterns.length) {
      return;
    }

    const config = {
      id: scriptId,
      matches: patterns,
      js: ["allow-copy-paste.js"],
      runAt: "document_start",
      world: "MAIN",
      allFrames: true
    };

    try {
      await chrome.scripting.registerContentScripts([config]);
    } catch (err) {
      if (err && err.message && err.message.includes("Duplicate script ID")) {
        await chrome.scripting.updateContentScripts([config]);
      } else {
        throw err;
      }
    }
  });
  return allowCopyPasteSyncQueue;
}

async function syncFilterContentScript(excludedDomains, filterDisabledDomains) {
  const data = excludedDomains && filterDisabledDomains
    ? { excludedDomains, filterDisabledDomains }
    : await chrome.storage.local.get(["excludedDomains", "filterDisabledDomains"]);
  const patterns = buildExcludePatterns([
    ...normalizeExcludedDomains(data.excludedDomains),
    ...normalizeExcludedDomains(data.filterDisabledDomains)
  ]);
  const config = {
    id: "xPrivacyGuard-filter-content",
    matches: ["<all_urls>"],
    js: ["filters/scriptlets.js", "filters/content.js"],
    runAt: "document_start"
  };
  const registered = await chrome.scripting.getRegisteredContentScripts({ ids: [config.id] });
  if (registered.length) {
    config.excludeMatches = patterns;
    await chrome.scripting.updateContentScripts([config]);
  } else {
    if (patterns.length) config.excludeMatches = patterns;
    await chrome.scripting.registerContentScripts([config]);
  }
}

function syncContentScripts() {
  syncQueue = syncQueue.catch(() => {}).then(doSyncContentScripts);
  return syncQueue;
}

async function doSyncContentScripts() {
  const data = await chrome.storage.local.get([
    "excludedDomains",
    "filterDisabledDomains",
    "allowCopyPasteDomains",
    "mode",
    "enableGPC"
  ]);
  const excludedDomains = normalizeExcludedDomains(data.excludedDomains);
  const filterDisabledDomains = normalizeExcludedDomains(data.filterDisabledDomains);
  const allowCopyPasteDomains = normalizeExcludedDomains(data.allowCopyPasteDomains);
  const cautiousMode = data.mode === "cautious" || data.mode === "extreme";

  const excludePatterns = buildExcludePatterns(excludedDomains);

  const scriptConfig = {
    id: "xPrivacyGuard-inject",
    matches: ["<all_urls>"],
    js: ["inject.js"],
    css: ["daily.css"],
    runAt: "document_start",
    world: "MAIN"
  };

  if (excludePatterns.length > 0) {
    scriptConfig.excludeMatches = excludePatterns;
  }

  const registered = await chrome.scripting.getRegisteredContentScripts({
    ids: ["xPrivacyGuard-inject"]
  });

  if (registered && registered.length > 0) {
    scriptConfig.excludeMatches = excludePatterns;
    await chrome.scripting.updateContentScripts([scriptConfig]);
  } else {
    try {
      await chrome.scripting.registerContentScripts([scriptConfig]);
    } catch (err) {
      if (err && err.message && err.message.includes("Duplicate script ID")) {
        scriptConfig.excludeMatches = excludePatterns;
        await chrome.scripting.updateContentScripts([scriptConfig]);
      } else {
        throw err;
      }
    }
  }

  const extremeScriptConfig = {
    id: "xPrivacyGuard-extreme",
    matches: ["<all_urls>"],
    js: ["extreme.js"],
    css: ["extreme.css"],
    runAt: "document_start",
    world: "MAIN"
  };

  if (excludePatterns.length > 0) {
    extremeScriptConfig.excludeMatches = excludePatterns;
  }

  const extremeRegistered = await chrome.scripting.getRegisteredContentScripts({
    ids: ["xPrivacyGuard-extreme"]
  });

  if (cautiousMode) {
    if (extremeRegistered && extremeRegistered.length > 0) {
      extremeScriptConfig.excludeMatches = excludePatterns;
      await chrome.scripting.updateContentScripts([extremeScriptConfig]);
    } else {
      await chrome.scripting.registerContentScripts([extremeScriptConfig]);
    }
    await chrome.declarativeNetRequest.updateEnabledRulesets({
      enableRulesetIds: ["extreme_rules"]
    });
  } else {
    if (extremeRegistered && extremeRegistered.length > 0) {
      await chrome.scripting.unregisterContentScripts({
        ids: ["xPrivacyGuard-extreme"]
      });
    }
    await chrome.declarativeNetRequest.updateEnabledRulesets({
      disableRulesetIds: ["extreme_rules"]
    });
  }

  await syncGpcState(data.enableGPC !== false);

  await syncAllowCopyPasteScript(allowCopyPasteDomains);
  await syncElementHiderScript();
  await syncFilterContentScript(excludedDomains, filterDisabledDomains);
  await FilterEngine.rebuildDynamicRules();
}

async function syncElementHiderScript() {
  if (!chrome.scripting || !chrome.scripting.getRegisteredContentScripts) return;
  const config = {
    id: "xPrivacyGuard-element-hider",
    matches: ["http://*/*", "https://*/*"],
    js: ["element-hider.js"],
    runAt: "document_start"
  };
  const registered = await chrome.scripting.getRegisteredContentScripts({ ids: [config.id] });
  if (registered && registered.length > 0) {
    await chrome.scripting.updateContentScripts([config]);
  } else {
    try {
      await chrome.scripting.registerContentScripts([config]);
    } catch (err) {
      if (err && err.message && err.message.includes("Duplicate script ID")) {
        await chrome.scripting.updateContentScripts([config]);
      } else {
        throw err;
      }
    }
  }
}

const ELEMENT_HIDER_MENU_ID = "xpg-hide-element";

function ensureElementHiderContextMenu() {
  if (!chrome.contextMenus || !chrome.contextMenus.removeAll || !chrome.contextMenus.create) return;
  chrome.contextMenus.removeAll(() => {
    chrome.contextMenus.create({
      id: ELEMENT_HIDER_MENU_ID,
      title: "Hide Element",
      contexts: ["all"],
      documentUrlPatterns: ["http://*/*", "https://*/*"]
    }, () => {
      if (chrome.runtime && chrome.runtime.lastError) {
        // Ignore duplicate/creation warnings
      }
    });
  });
}

if (chrome.contextMenus && chrome.contextMenus.onClicked) {
  chrome.contextMenus.onClicked.addListener((info, tab) => {
    if (!info || info.menuItemId !== ELEMENT_HIDER_MENU_ID) return;
    if (!tab || typeof tab.id !== "number" || !tab.url) return;
    if (!tab.url.startsWith("http://") && !tab.url.startsWith("https://")) return;
    chrome.tabs.sendMessage(tab.id, { action: "hideElementClicked" }, () => {
      if (chrome.runtime && chrome.runtime.lastError) {
        // Content script unavailable on this tab
      }
    });
  });
}

// GPC State Synchronization
let gpcSyncPromise = Promise.resolve();

function syncGpcState(enabled) {
  gpcSyncPromise = gpcSyncPromise.catch(() => {}).then(async () => {
    if (enabled) {
      await chrome.declarativeNetRequest.updateEnabledRulesets({
        enableRulesetIds: ['gpc_rules']
      });
    } else {
      await chrome.declarativeNetRequest.updateEnabledRulesets({
        disableRulesetIds: ['gpc_rules']
      });
    }

    const scriptId = 'gpc-main-world';
    const registered = await chrome.scripting.getRegisteredContentScripts({
      ids: [scriptId]
    });
    if (registered.length > 0) {
      await chrome.scripting.unregisterContentScripts({ ids: [scriptId] });
    }

    if (enabled) {
      const gpcScriptConfig = {
        id: scriptId,
        matches: ['<all_urls>'],
        js: ['gpc.js'],
        runAt: 'document_start',
        world: 'MAIN',
        allFrames: true
      };
      try {
        await chrome.scripting.registerContentScripts([gpcScriptConfig]);
      } catch (err) {
        if (err && err.message && err.message.includes('Duplicate script ID')) {
          await chrome.scripting.updateContentScripts([gpcScriptConfig]);
        } else {
          throw err;
        }
      }
    }
  });
  return gpcSyncPromise;
}

function initGpc() {
  chrome.storage.local.get(['enableGPC'], (res) => {
    const enabled = res.enableGPC !== false;
    if (res.enableGPC === undefined) {
      chrome.storage.local.set({ enableGPC: true });
    }
    syncGpcState(enabled).catch((err) => {
      console.error('GPC sync error:', err);
    });
  });
}

// --- Dynamic Toolbar Icon (Green = Protected, Orange = Partial / Non-Web, Red = Unprotected) ---
const ICON_PATHS = {
  green: {
    16: "icons/icon-green-16.png",
    32: "icons/icon-green-32.png",
    48: "icons/icon-green-48.png",
    128: "icons/icon-green-128.png"
  },
  orange: {
    16: "icons/icon-orange-16.png",
    32: "icons/icon-orange-32.png",
    48: "icons/icon-orange-48.png",
    128: "icons/icon-orange-128.png"
  },
  red: {
    16: "icons/icon-red-16.png",
    32: "icons/icon-red-32.png",
    48: "icons/icon-red-48.png",
    128: "icons/icon-red-128.png"
  }
};

const tabIconStates = new Map();
let iconListsLoaded = false;
let iconListsLoadPromise = null;
let cachedExcludedDomains = [];
let cachedFilterDisabledDomains = [];

function matchesDomainList(hostname, list) {
  if (!hostname || !Array.isArray(list) || !list.length) return false;
  const host = hostname.toLowerCase().replace(/\.$/, "");
  return list.some((domain) => host === domain || host.endsWith("." + domain));
}

function getProtectionIconState(url, excludedList, filterDisabledList) {
  if (!url || typeof url !== "string") {
    return { state: "orange", title: "xPrivacyGuard — Non-web page" };
  }
  let parsed;
  try {
    parsed = new URL(url);
  } catch (_) {
    return { state: "orange", title: "xPrivacyGuard — Non-web page" };
  }
  if (parsed.protocol !== "http:" && parsed.protocol !== "https:" && parsed.protocol !== "file:") {
    return { state: "orange", title: "xPrivacyGuard — Non-web page" };
  }
  const hostname = (parsed.hostname || "").toLowerCase().replace(/\.$/, "");
  if (hostname && matchesDomainList(hostname, excludedList)) {
    return { state: "red", title: `xPrivacyGuard — Unprotected (${hostname} excluded)` };
  }
  if (hostname && matchesDomainList(hostname, filterDisabledList)) {
    return { state: "orange", title: `xPrivacyGuard — Partial Protection (filters paused on ${hostname})` };
  }
  return { state: "green", title: hostname ? `xPrivacyGuard — Protected (${hostname})` : "xPrivacyGuard — Protected" };
}

async function ensureIconDomainListsLoaded() {
  if (iconListsLoaded) return;
  if (!iconListsLoadPromise) {
    iconListsLoadPromise = (async () => {
      try {
        if (chrome.storage && chrome.storage.local) {
          const data = await chrome.storage.local.get(["excludedDomains", "filterDisabledDomains"]);
          cachedExcludedDomains = normalizeExcludedDomains(data && data.excludedDomains);
          cachedFilterDisabledDomains = normalizeExcludedDomains(data && data.filterDisabledDomains);
        }
      } catch (_) {
      } finally {
        iconListsLoaded = true;
        iconListsLoadPromise = null;
      }
    })();
  }
  await iconListsLoadPromise;
}

async function updateTabIcon(tabId, tabUrl) {
  if (typeof tabId !== "number" || tabId <= 0 || !chrome.action || !chrome.action.setIcon) return;
  await ensureIconDomainListsLoaded();

  let url = tabUrl;
  if (url === undefined && chrome.tabs && chrome.tabs.get) {
    try {
      const tab = await chrome.tabs.get(tabId);
      url = tab && tab.url;
    } catch (_) {
      return;
    }
  }

  const { state, title } = getProtectionIconState(url, cachedExcludedDomains, cachedFilterDisabledDomains);
  const cacheKey = `${state}|${title}`;
  if (tabIconStates.get(tabId) === cacheKey) return;
  tabIconStates.set(tabId, cacheKey);

  try {
    await chrome.action.setIcon({ tabId, path: ICON_PATHS[state] || ICON_PATHS.orange });
  } catch (_) {}
  if (chrome.action.setTitle) {
    try {
      await chrome.action.setTitle({ tabId, title });
    } catch (_) {}
  }
}

async function refreshAllTabIcons() {
  if (!chrome.tabs || !chrome.tabs.query) return;
  await ensureIconDomainListsLoaded();
  tabIconStates.clear();
  try {
    const tabs = await chrome.tabs.query({});
    await Promise.all((tabs || []).map((tab) => {
      if (tab && typeof tab.id === "number" && tab.id > 0) {
        return updateTabIcon(tab.id, tab.url || "");
      }
      return Promise.resolve();
    }));
  } catch (_) {}
}

// --- Tab Session Block Counter & Icon Badge ---
const tabBlockCounts = new Map();
const seenBlockRequests = new Map();
let disableFilterStats = false;

function initBadgeAppearance() {
  if (!chrome.action) return;
  try {
    if (chrome.action.setBadgeBackgroundColor) {
      chrome.action.setBadgeBackgroundColor({ color: "#2563eb" }).catch(() => {});
    }
    if (chrome.action.setBadgeTextColor) {
      chrome.action.setBadgeTextColor({ color: "#FFFFFF" }).catch(() => {});
    }
  } catch (err) {}
}

function formatBadgeCount(count) {
  if (!count || count <= 0) return "";
  if (count > 999) return "999+";
  return String(count);
}

function updateTabBadge(tabId, count) {
  if (!chrome.action || !chrome.action.setBadgeText) return;
  if (typeof tabId !== "number" || tabId <= 0) return;
  try {
    const text = disableFilterStats ? "" : formatBadgeCount(count);
    chrome.action.setBadgeText({ text, tabId }).catch(() => {});
  } catch (err) {}
}

async function persistSessionCounts() {
  if (chrome.storage && chrome.storage.session) {
    try {
      const stored = Object.fromEntries(tabBlockCounts);
      await chrome.storage.session.set({ tabBlockCounts: stored });
    } catch (e) {}
  }
}

async function initTabBlockCounts() {
  if (chrome.storage && chrome.storage.session) {
    try {
      const data = await chrome.storage.session.get("tabBlockCounts");
      if (data && data.tabBlockCounts && typeof data.tabBlockCounts === "object") {
        for (const [idStr, count] of Object.entries(data.tabBlockCounts)) {
          const id = Number(idStr);
          if (id > 0 && typeof count === "number" && count > 0) {
            tabBlockCounts.set(id, count);
            updateTabBadge(id, count);
          }
        }
      }
    } catch (e) {}
  }
  if (chrome.tabs && chrome.tabs.query) {
    try {
      const tabs = await chrome.tabs.query({});
      if (tabs && tabs.length) {
        const activeIds = new Set(tabs.map((t) => t.id));
        let changed = false;
        for (const id of tabBlockCounts.keys()) {
          if (!activeIds.has(id)) {
            tabBlockCounts.delete(id);
            seenBlockRequests.delete(id);
            changed = true;
          }
        }
        if (changed) {
          await persistSessionCounts();
        }
      }
    } catch (e) {}
  }
}

function recordBlockedRequest(tabId, requestId) {
  if (typeof tabId !== "number" || tabId <= 0) return;
  if (disableFilterStats) return;

  if (requestId) {
    let tabSeen = seenBlockRequests.get(tabId);
    if (!tabSeen) {
      tabSeen = new Set();
      seenBlockRequests.set(tabId, tabSeen);
    }
    if (tabSeen.has(requestId)) {
      return;
    }
    tabSeen.add(requestId);
    if (tabSeen.size > 2000) {
      const iter = tabSeen.values();
      for (let i = 0; i < 500; i++) {
        const item = iter.next().value;
        if (item) tabSeen.delete(item);
      }
    }
  }

  const current = (tabBlockCounts.get(tabId) || 0) + 1;
  tabBlockCounts.set(tabId, current);
  updateTabBadge(tabId, current);
  persistSessionCounts().catch(() => {});
}

function resetTabBlockCount(tabId) {
  if (typeof tabId !== "number" || tabId <= 0) return;
  tabBlockCounts.delete(tabId);
  seenBlockRequests.delete(tabId);
  updateTabBadge(tabId, 0);
  persistSessionCounts().catch(() => {});
}

function clearAllTabBadges() {
  for (const tabId of tabBlockCounts.keys()) {
    updateTabBadge(tabId, 0);
  }
  tabBlockCounts.clear();
  seenBlockRequests.clear();
  persistSessionCounts().catch(() => {});
}

// Reset block counter when a tab is refreshed or navigates
if (chrome.tabs && chrome.tabs.onUpdated) {
  chrome.tabs.onUpdated.addListener((tabId, changeInfo, tab) => {
    if (changeInfo.status === "loading") {
      resetTabBlockCount(tabId);
    }
    if (changeInfo.status === "complete" && tab && tab.url && typeof CookieManager !== "undefined") {
      CookieManager.trackOrigin(tab.url);
    }
    const urlToCheck = changeInfo.url || (tab && tab.url);
    if (urlToCheck) {
      applyTabMute(tabId, urlToCheck);
    }
    if (changeInfo.url !== undefined || changeInfo.status === "loading" || changeInfo.status === "complete") {
      updateTabIcon(tabId, urlToCheck || "").catch(() => {});
    }
  });
}

if (chrome.tabs && chrome.tabs.onActivated) {
  chrome.tabs.onActivated.addListener((activeInfo) => {
    if (activeInfo && typeof activeInfo.tabId === "number" && activeInfo.tabId > 0) {
      updateTabIcon(activeInfo.tabId).catch(() => {});
    }
  });
}

if (chrome.tabs && chrome.tabs.onCreated) {
  chrome.tabs.onCreated.addListener((tab) => {
    if (tab && typeof tab.id === "number" && tab.id > 0) {
      updateTabIcon(tab.id, tab.url || tab.pendingUrl || "").catch(() => {});
    }
  });
}

if (chrome.tabs && chrome.tabs.onRemoved) {
  chrome.tabs.onRemoved.addListener((tabId) => {
    tabBlockCounts.delete(tabId);
    seenBlockRequests.delete(tabId);
    tabIconStates.delete(tabId);
    persistSessionCounts().catch(() => {});
    if (typeof CookieManager !== "undefined") {
      CookieManager.scheduleCleanup("tab");
    }
  });
}

if (chrome.windows && chrome.windows.onRemoved) {
  chrome.windows.onRemoved.addListener(() => {
    if (typeof CookieManager !== "undefined") {
      CookieManager.scheduleCleanup("browser");
    }
  });
}

if (chrome.tabs && chrome.tabs.onReplaced) {
  chrome.tabs.onReplaced.addListener((addedTabId, removedTabId) => {
    tabBlockCounts.delete(removedTabId);
    seenBlockRequests.delete(removedTabId);
    tabIconStates.delete(removedTabId);
    persistSessionCounts().catch(() => {});
    if (typeof addedTabId === "number" && addedTabId > 0) {
      updateTabIcon(addedTabId).catch(() => {});
    }
  });
}

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  if (message && (message.action === "setSiteDiagnostics" || message.action === "setPeacockDiagnostics")) {
    const enabled = message.enabled === true;
    const updates = {
      siteDiagnosticsEnabled: enabled,
      peacockDiagnosticsEnabled: enabled
    };
    if (typeof message.targetDomain === "string") {
      updates.siteDiagnosticsDomain = normalizeDiagnosticsDomain(message.targetDomain);
    }
    chrome.storage.local.set(updates).then(
      () => sendResponse({
        success: true,
        enabled,
        targetDomain: updates.siteDiagnosticsDomain !== undefined ? updates.siteDiagnosticsDomain : siteDiagnosticsDomain
      }),
      (error) => sendResponse({ success: false, error: error.message })
    );
    return true;
  }
  if (message && (message.action === "getSiteDiagnostics" || message.action === "getPeacockDiagnostics")) {
    chrome.storage.local.get([
      "siteDiagnosticsEnabled",
      "siteDiagnosticsDomain",
      "siteDiagnosticsLog",
      "peacockDiagnosticsEnabled",
      "peacockDiagnosticsLog"
    ]).then((data) => {
      const enabled = data.siteDiagnosticsEnabled !== undefined
        ? data.siteDiagnosticsEnabled === true
        : data.peacockDiagnosticsEnabled === true;
      const targetDomain = typeof data.siteDiagnosticsDomain === "string" && data.siteDiagnosticsDomain.trim()
        ? normalizeDiagnosticsDomain(data.siteDiagnosticsDomain)
        : "peacocktv.com";
      const log = Array.isArray(data.siteDiagnosticsLog)
        ? data.siteDiagnosticsLog
        : (Array.isArray(data.peacockDiagnosticsLog) ? data.peacockDiagnosticsLog : []);
      sendResponse({
        success: true,
        enabled,
        targetDomain,
        count: log.length,
        log: message.includeLog === true ? log : undefined
      });
    }, (error) => sendResponse({ success: false, error: error.message }));
    return true;
  }
  if (message && (message.action === "clearSiteDiagnostics" || message.action === "clearPeacockDiagnostics")) {
    chrome.storage.local.set({ siteDiagnosticsLog: [], peacockDiagnosticsLog: [] }).then(
      () => sendResponse({ success: true }),
      (error) => sendResponse({ success: false, error: error.message })
    );
    return true;
  }
  if (message && message.action === "toggleAllowCopyPaste") {
    (async () => {
      try {
        const host = normalizeExcludedDomains([message.hostname])[0];
        if (!host) {
          sendResponse({ success: false, error: "Invalid hostname." });
          return;
        }
        const enable = message.enabled === true;
        const stored = await chrome.storage.local.get(["allowCopyPasteDomains"]);
        let domains = normalizeExcludedDomains(stored.allowCopyPasteDomains);
        if (enable) {
          if (!domains.includes(host)) domains.push(host);
        } else {
          domains = domains.filter((item) => !(host === item || host.endsWith("." + item)));
        }
        await chrome.storage.local.set({ allowCopyPasteDomains: domains });
        await syncAllowCopyPasteScript(domains);

        const tabId = typeof message.tabId === "number" ? message.tabId : (sender && sender.tab && sender.tab.id);
        if (typeof tabId === "number" && tabId > 0 && chrome.scripting && chrome.scripting.executeScript) {
          try {
            if (enable) {
              await chrome.scripting.executeScript({
                target: { tabId, allFrames: true },
                files: ["allow-copy-paste.js"],
                world: "MAIN"
              });
            } else {
              await chrome.scripting.executeScript({
                target: { tabId, allFrames: true },
                world: "MAIN",
                func: () => {
                  if (window.__xpgAllowCopyPaste && typeof window.__xpgAllowCopyPaste.disable === "function") {
                    window.__xpgAllowCopyPaste.disable();
                  }
                }
              });
            }
          } catch (_) {
            // Restricted or closed tab; registered content script still applies on next load.
          }
        }
        sendResponse({ success: true, domains, enabled: enable });
      } catch (err) {
        sendResponse({
          success: false,
          error: err instanceof Error ? err.message : String(err)
        });
      }
    })();
    return true;
  }

  if (message && message.action === "openElementHiderOptions") {
    if (chrome.tabs && chrome.tabs.create && chrome.runtime && chrome.runtime.getURL) {
      chrome.tabs.create({ url: chrome.runtime.getURL("settings.html#element-hider") }).then(
        () => sendResponse({ success: true }),
        (err) => sendResponse({ success: false, error: err && err.message ? err.message : String(err) })
      );
      return true;
    }
    sendResponse({ success: false, error: "Tabs API unavailable." });
    return true;
  }

  if (message && message.action === "startElementPicker") {
    (async () => {
      try {
        const tabId = typeof message.tabId === "number" ? message.tabId : (sender && sender.tab && sender.tab.id);
        if (typeof tabId !== "number" || tabId <= 0) {
          sendResponse({ success: false, error: "Invalid tab." });
          return;
        }
        try {
          const res = await chrome.tabs.sendMessage(tabId, { action: "startElementPicker" });
          sendResponse(res || { success: true });
          return;
        } catch (_) {
          if (chrome.scripting && chrome.scripting.executeScript) {
            await chrome.scripting.executeScript({
              target: { tabId },
              files: ["element-hider.js"]
            });
            const res = await chrome.tabs.sendMessage(tabId, { action: "startElementPicker" });
            sendResponse(res || { success: true });
            return;
          }
          throw new Error("Could not connect to page content script.");
        }
      } catch (err) {
        sendResponse({
          success: false,
          error: err instanceof Error ? err.message : String(err)
        });
      }
    })();
    return true;
  }

  if (message && message.action === "syncMutedSites") {
    applyAllMutedSites().then(
      () => sendResponse({ success: true }),
      (err) => sendResponse({ success: false, error: err.message })
    );
    return true;
  }

  if (message && message.action === "syncContentScripts") {
    syncContentScripts().then(
      () => sendResponse({ success: true }),
      (err) => {
        console.error("xPrivacyGuard: Error syncing content scripts:", err);
        sendResponse({
          success: false,
          error: err instanceof Error ? err.message : String(err)
        });
      }
    );
    return true;
  }

  if (message && message.action === "getTabBlockCount") {
    const tabId = typeof message.tabId === "number" ? message.tabId : (sender && sender.tab && sender.tab.id);
    const count = (typeof tabId === "number" && tabBlockCounts.get(tabId)) || 0;
    sendResponse({ success: true, count });
    return true;
  }

  if (message && message.action === "getOpenTabs") {
    if (chrome.tabs && chrome.tabs.query) {
      chrome.tabs.query({}).then((tabs) => {
        const list = (tabs || []).map((t) => ({
          id: t.id,
          title: t.title || "",
          url: t.url || "",
          favIconUrl: t.favIconUrl || ""
        }));
        sendResponse({ success: true, tabs: list });
      }).catch((err) => {
        sendResponse({ success: false, error: err.message, tabs: [] });
      });
      return true;
    } else {
      sendResponse({ success: true, tabs: [] });
      return true;
    }
  }

  if (message && message.action === "resetFilterStats") {
    clearAllTabBadges();
  }

  if (message && message.action === "recordFilterEvent" && message.category === "blocked") {
    const tabId = sender && sender.tab && sender.tab.id;
    if (typeof tabId === "number" && tabId > 0) {
      recordBlockedRequest(tabId, message.requestId);
    }
  }

  if (message && [
    "getCookieManagerState",
    "addCookieWhitelistDomains",
    "saveCookieManagerSettings",
    "triggerCookieCleanup"
  ].includes(message.action) && typeof CookieManager !== "undefined") {
    CookieManager.handleMessage(message, sender).then(
      (response) => sendResponse(response || { success: false, error: "Unknown cookie manager action." }),
      (err) => {
        console.error("xPrivacyGuard: Cookie manager operation failed:", err);
        sendResponse({
          success: false,
          error: err instanceof Error ? err.message : String(err)
        });
      }
    );
    return true;
  }

  if (message && [
    "getPageFilters",
    "recordFilterEvent",
    "getFilterData",
    "addFilterList",
    "refreshFilterList",
    "setFilterListEnabled",
    "removeFilterList",
    "saveCustomFilterRules",
    "toggleFilterSite",
    "setFilterDebug",
    "clearFilterDebugLog",
    "resetFilterStats",
    "setDisableFilterStats",
    "setFilterUpdateHours"
  ].includes(message.action)) {
    FilterEngine.handleMessage(message, sender).then(
      (response) => sendResponse(response || { success: false, error: "Unknown filter action." }),
      (err) => {
        console.error("xPrivacyGuard: Filter operation failed:", err);
        sendResponse({
          success: false,
          error: err instanceof Error ? err.message : String(err)
        });
      }
    );
    return true;
  }
});

chrome.runtime.onInstalled.addListener((details) => {
  initBadgeAppearance();
  ensureElementHiderContextMenu();
  refreshAllTabIcons().catch(() => {});
  applyAllMutedSites().catch(() => {});
  syncContentScripts().catch((err) => {
    console.error("xPrivacyGuard: Error syncing content scripts:", err);
  });
  initGpc();
  if (typeof CookieManager !== "undefined") {
    CookieManager.ensureOobeDefaults()
      .then(() => {
        if (details && details.reason !== "install") {
          return CookieManager.scheduleCleanup("browser");
        }
      })
      .catch((err) => console.error("xPrivacyGuard: Could not initialize Cookie Manager:", err));
  }
  FilterEngine.ensureDefaults()
    .then(() => FilterEngine.rebuildDynamicRules())
    .then(() => FilterEngine.refreshDueLists())
    .catch((err) => console.error("xPrivacyGuard: Could not initialize filter lists:", err));
});

chrome.runtime.onStartup.addListener(() => {
  initBadgeAppearance();
  ensureElementHiderContextMenu();
  initTabBlockCounts();
  refreshAllTabIcons().catch(() => {});
  syncContentScripts().catch((err) => {
    console.error("xPrivacyGuard: Error syncing content scripts:", err);
  });
  initGpc();
  if (typeof CookieManager !== "undefined") {
    CookieManager.ensureOobeDefaults()
      .then(() => CookieManager.scheduleCleanup("browser"))
      .catch((err) => console.error("xPrivacyGuard: Could not run Cookie Manager startup check:", err));
  }
  FilterEngine.ensureDefaults()
    .then(() => FilterEngine.rebuildDynamicRules())
    .then(() => FilterEngine.refreshDueLists())
    .catch((err) => console.error("xPrivacyGuard: Could not initialize filter lists:", err));
});

chrome.alarms.onAlarm.addListener((alarm) => {
  if (alarm.name === FILTER_UPDATE_ALARM) {
    FilterEngine.refreshDueLists().catch((err) => {
      console.error("xPrivacyGuard: Scheduled filter-list update failed:", err);
    });
  } else if (alarm.name && alarm.name.startsWith(PEACOCK_STOPSTREAM_GUARD_ALARM_PREFIX)) {
    const tabId = Number(alarm.name.slice(PEACOCK_STOPSTREAM_GUARD_ALARM_PREFIX.length));
    if (Number.isInteger(tabId) && tabId > 0) {
      disarmPeacockStopStreamGuard(tabId).catch(() => {});
    }
  }
});

chrome.storage.onChanged.addListener((changes, namespace) => {
  if (namespace === "local") {
    if (changes.excludedDomains) {
      cachedExcludedDomains = normalizeExcludedDomains(changes.excludedDomains.newValue);
      iconListsLoaded = true;
    }
    if (changes.filterDisabledDomains) {
      cachedFilterDisabledDomains = normalizeExcludedDomains(changes.filterDisabledDomains.newValue);
      iconListsLoaded = true;
    }
    if (changes.excludedDomains || changes.filterDisabledDomains) {
      refreshAllTabIcons().catch(() => {});
    }
    if (changes.excludedDomains || changes.mode || changes.enableGPC) {
      syncContentScripts().catch((err) => {
        console.error("xPrivacyGuard: Error syncing protection settings:", err);
      });
    }
    if (changes.mutedSites) {
      applyAllMutedSites().catch((err) => {
        console.error("xPrivacyGuard: Error syncing muted sites:", err);
      });
    }
    if (changes.allowCopyPasteDomains) {
      syncAllowCopyPasteScript(changes.allowCopyPasteDomains.newValue).catch((err) => {
        console.error("xPrivacyGuard: Error syncing allow copy/paste sites:", err);
      });
    }
    if (changes.filterDisabledDomains) {
      syncFilterContentScript().catch((err) => {
        console.error("xPrivacyGuard: Error syncing site filter settings:", err);
      });
    }
    if (changes.disableFilterStats !== undefined) {
      disableFilterStats = changes.disableFilterStats.newValue === true;
      if (disableFilterStats) {
        clearAllTabBadges();
      }
    }
  }
});

initBadgeAppearance();
initTabBlockCounts();
refreshAllTabIcons().catch(() => {});
if (chrome.storage && chrome.storage.local) {
  chrome.storage.local.get(["disableFilterStats"], (res) => {
    disableFilterStats = res && res.disableFilterStats === true;
    if (disableFilterStats) {
      clearAllTabBadges();
    }
  });
}

syncContentScripts().catch((err) => {
  console.error("xPrivacyGuard: Error syncing content scripts:", err);
});
initGpc();
FilterEngine.rebuildDynamicRules()
  .catch((err) => console.error("xPrivacyGuard: Could not initialize filter engine:", err));

function registerDebugMatchListener() {
  if (debugMatchListenerRegistered
    || !chrome.declarativeNetRequest.onRuleMatchedDebug
    || !chrome.permissions) return;
  chrome.permissions.contains(
    { permissions: ["declarativeNetRequestFeedback"] },
    (granted) => {
      if (!granted || debugMatchListenerRegistered) return;
      debugMatchListenerRegistered = true;
      chrome.declarativeNetRequest.onRuleMatchedDebug.addListener((details) => {
        const actionType = details.rule && details.rule.action ? details.rule.action.type : "";
        if (actionType !== "block" && actionType !== "redirect" && actionType !== "allow") return;
        const category = actionType === "allow" ? "allowed" : "blocked";
        if (category === "blocked" && details.request && typeof details.request.tabId === "number" && details.request.tabId > 0) {
          recordBlockedRequest(details.request.tabId, details.request.requestId);
        }
        let hostname = "";
        try {
          hostname = new URL(details.request.initiator || details.request.url).hostname;
        } catch (err) {
          return;
        }
        const reqTabId = details.request && typeof details.request.tabId === "number" && details.request.tabId > 0
          ? details.request.tabId
          : null;
        const verb = actionType === "redirect" ? "Redirected" : category === "blocked" ? "Blocked" : "Allowed";
        FilterEngine.addStats(
          category,
          hostname,
          `${verb} ${details.request.url} (rule ${details.rule.ruleId}).`,
          reqTabId
        ).catch((err) => console.error("xPrivacyGuard: Could not record filter match:", err));
      });
    }
  );
}

registerDebugMatchListener();
chrome.storage.onChanged.addListener((changes, namespace) => {
  if (namespace === "local" && changes.filterDebug) {
    FilterEngine.setDebugEnabled(changes.filterDebug.newValue === true);
    registerDebugMatchListener();
  }
});

// Opt-in Site & Stream Request Diagnostics (observes traffic only; never modifies requests).
const SITE_DIAGNOSTICS_MAX_EVENTS = 1500;
let siteDiagnosticsEnabled = false;
let siteDiagnosticsDomain = "peacocktv.com";
let siteDiagnosticsWriteQueue = Promise.resolve();
const siteDiagnosticsRequestMeta = new Map();

function normalizeDiagnosticsDomain(value) {
  const raw = String(value || "").trim().toLowerCase();
  if (!raw || raw === "*" || raw === "all") return "*";
  const cleaned = raw.replace(/^(?:https?:\/\/)?(?:www\.)?/, "").split(/[/?#:]/)[0].replace(/\.$/, "");
  return cleaned || "peacocktv.com";
}

chrome.storage.local.get([
  "siteDiagnosticsEnabled",
  "siteDiagnosticsDomain",
  "peacockDiagnosticsEnabled"
], (data) => {
  siteDiagnosticsEnabled = data.siteDiagnosticsEnabled !== undefined
    ? data.siteDiagnosticsEnabled === true
    : data.peacockDiagnosticsEnabled === true;
  siteDiagnosticsDomain = normalizeDiagnosticsDomain(data.siteDiagnosticsDomain || "peacocktv.com");
});
chrome.storage.onChanged.addListener((changes, namespace) => {
  if (namespace !== "local") return;
  if (changes.siteDiagnosticsEnabled) {
    siteDiagnosticsEnabled = changes.siteDiagnosticsEnabled.newValue === true;
  } else if (changes.peacockDiagnosticsEnabled) {
    siteDiagnosticsEnabled = changes.peacockDiagnosticsEnabled.newValue === true;
  }
  if (changes.siteDiagnosticsDomain) {
    siteDiagnosticsDomain = normalizeDiagnosticsDomain(changes.siteDiagnosticsDomain.newValue);
  }
});

function isPeacockHost(hostname) {
  const host = String(hostname || "").toLowerCase().replace(/\.$/, "");
  return host === "peacocktv.com" || host.endsWith(".peacocktv.com");
}

function matchesDiagnosticsHost(hostname, targetDomain) {
  const host = String(hostname || "").toLowerCase().replace(/\.$/, "");
  if (!host) return false;
  if (!targetDomain || targetDomain === "*") return true;
  return host === targetDomain || host.endsWith(`.${targetDomain}`);
}

async function siteDiagnosticsContext(details) {
  for (const candidate of [details.initiator, details.documentUrl]) {
    if (!candidate || candidate === "null") continue;
    try {
      const parsed = new URL(candidate);
      if (matchesDiagnosticsHost(parsed.hostname, siteDiagnosticsDomain)) return parsed.origin;
    } catch (_) {}
  }
  if (typeof details.tabId === "number" && details.tabId >= 0 && chrome.tabs && chrome.tabs.get) {
    try {
      const tab = await chrome.tabs.get(details.tabId);
      const parsed = new URL(tab.url || "");
      if (matchesDiagnosticsHost(parsed.hostname, siteDiagnosticsDomain)) return parsed.origin;
    } catch (_) {}
  }
  return "";
}

function sanitizePeacockRequestUrl(value) {
  try {
    const url = new URL(value);
    const sensitive = /^(?:access_token|auth|authorization|bearer|code|device(?:id)?|email|key|nonce|password|session(?:id)?|sig(?:nature)?|token|user(?:id)?|skyott_usertoken|jwt|x-amz-customauthorizer-signature)$/i;
    for (const key of Array.from(url.searchParams.keys())) {
      if (sensitive.test(key)) url.searchParams.set(key, "[REDACTED]");
    }
    url.username = "";
    url.password = "";
    return url.href.slice(0, 4096);
  } catch (_) {
    return String(value || "").slice(0, 4096);
  }
}

function extractSafeHeaders(headers, allowList) {
  const out = {};
  for (const header of headers || []) {
    const name = String(header.name || "").toLowerCase();
    if (allowList.has(name)) {
      out[name] = String(header.value || "").slice(0, 256);
    }
  }
  return out;
}

function classifyDiagnosticsRequest(details) {
  const url = String(details.url || "").toLowerCase();
  const type = String(details.type || "other").toLowerCase();
  if (/\/concurrency\/|\/playouts\/|heartbeat|stopstream/.test(url)) return "concurrency";
  if (/\/drm\/|widevine|fairplay|playready|acquirelicense|certificate/.test(url)) return "drm";
  if (/fwmrm|freewheel|doubleclick|\/(?:ad|ads|advert|vast|vmap|dai|intpsfvod)(?:\/|[?.])|adserver|vam_params|requestvamapi/.test(url)) return "ad-delivery";
  if (type === "media" || /\.(?:m3u8|mpd|psf|mp4|m4s|ts|cmfv|cmfa)(?:$|[?#])/.test(url)
    || /(?:manifest|playlist|segment|\/cmaf\/)/.test(url)) return "media";
  if (/scorecardresearch|omtrdc|imrworldwide|conviva|newrelic|nr-data|analytics|pixel|\/trk(?:[/?]|$)/.test(url)) return "measurement";
  return "other";
}

function captureDiagnosticsRequestHeaders(details) {
  if (!siteDiagnosticsEnabled || !details || !details.requestId || details.tabId < 0) return;
  const reqHeaders = extractSafeHeaders(
    details.requestHeaders,
    new Set(["content-type", "accept", "origin", "x-requested-with"])
  );
  siteDiagnosticsRequestMeta.set(details.requestId, {
    method: details.method || "GET",
    requestHeaders: reqHeaders,
    ts: Date.now()
  });
  if (siteDiagnosticsRequestMeta.size > 400) {
    const cutoff = Date.now() - 60000;
    for (const [id, meta] of siteDiagnosticsRequestMeta.entries()) {
      if (meta.ts < cutoff) siteDiagnosticsRequestMeta.delete(id);
    }
  }
}

async function recordSiteDiagnostic(details, baseOutcome) {
  if (!siteDiagnosticsEnabled || !details || details.tabId < 0) return;
  const meta = details.requestId ? siteDiagnosticsRequestMeta.get(details.requestId) : null;
  if (details.requestId) siteDiagnosticsRequestMeta.delete(details.requestId);
  const initiator = await siteDiagnosticsContext(details);
  if (!initiator) return;
  const responseHeaders = extractSafeHeaders(
    details.responseHeaders,
    new Set(["content-type", "content-length", "location", "retry-after"])
  );
  const statusCode = typeof details.statusCode === "number" ? details.statusCode : null;
  const outcome = baseOutcome === "completed" && statusCode !== null && statusCode >= 400
    ? "http-error"
    : baseOutcome;
  const event = {
    timestamp: new Date(details.timeStamp || Date.now()).toISOString(),
    tabId: details.tabId,
    initiator,
    method: (meta && meta.method) || details.method || "GET",
    url: sanitizePeacockRequestUrl(details.url),
    resourceType: details.type || "other",
    classification: classifyDiagnosticsRequest(details),
    outcome,
    statusCode,
    error: details.error || null,
    requestHeaders: (meta && meta.requestHeaders) || {},
    responseHeaders
  };
  siteDiagnosticsWriteQueue = siteDiagnosticsWriteQueue.catch(() => {}).then(async () => {
    const data = await chrome.storage.local.get(["siteDiagnosticsLog"]);
    const log = Array.isArray(data.siteDiagnosticsLog) ? data.siteDiagnosticsLog : [];
    log.push(event);
    if (log.length > SITE_DIAGNOSTICS_MAX_EVENTS) {
      log.splice(0, log.length - SITE_DIAGNOSTICS_MAX_EVENTS);
    }
    await chrome.storage.local.set({ siteDiagnosticsLog: log });
  }).catch((error) => console.warn("xPrivacyGuard: Site diagnostics write failed:", error));
}

function registerPeacockDiagnosticsListeners() {
  if (!chrome.webRequest) return;
  const filter = { urls: ["<all_urls>"] };
  if (chrome.webRequest.onBeforeSendHeaders) {
    chrome.webRequest.onBeforeSendHeaders.addListener(
      (details) => captureDiagnosticsRequestHeaders(details),
      filter,
      ["requestHeaders"]
    );
  }
  chrome.webRequest.onCompleted.addListener(
    (details) => recordSiteDiagnostic(details, "completed"),
    filter,
    ["responseHeaders"]
  );
  chrome.webRequest.onErrorOccurred.addListener(
    (details) => recordSiteDiagnostic(details, "failed"),
    filter
  );
}

registerPeacockDiagnosticsListeners();

// Prevent Peacock's premature stopStream during /intpsfvod/ + /dai/ ad-manifest
// failover from deleting the active streamingTicket on Peacock's server (which
// otherwise causes the 10-minute concurrency heartbeat to fail with HTTP 403 /
// 1010 "streamingTicket not found").
const PEACOCK_STOPSTREAM_GUARD_ID_BASE = 990000;
const PEACOCK_STOPSTREAM_GUARD_ALARM_PREFIX = "xPrivacyGuard-peacock-stopstream-guard:";
const PEACOCK_STOPSTREAM_GUARD_MAX_MS = 75000;
const PEACOCK_STOPSTREAM_GUARD_POST_FALLBACK_MS = 25000;
const PEACOCK_STOPSTREAM_GUARD_POST_BLOCK_MS = 20000;
const peacockStopStreamGuardTimers = new Map();
const peacockStopStreamGuardDeadlines = new Map();
const peacockStopStreamGuardScheduledAt = new Map();
let peacockGuardDisabled = false;

function refreshPeacockGuardDisabledState() {
  if (!chrome.storage || !chrome.storage.local) return;
  chrome.storage.local.get(["excludedDomains", "filterDisabledDomains"], (data) => {
    const disabled = [
      ...normalizeExcludedDomains(data && data.excludedDomains),
      ...normalizeExcludedDomains(data && data.filterDisabledDomains)
    ];
    peacockGuardDisabled = disabled.some((d) => isPeacockHost(d));
  });
}

refreshPeacockGuardDisabledState();
if (chrome.storage && chrome.storage.onChanged) {
  chrome.storage.onChanged.addListener((changes, namespace) => {
    if (namespace === "local" && (changes.excludedDomains || changes.filterDisabledDomains)) {
      refreshPeacockGuardDisabledState();
    }
  });
}

function peacockStopStreamGuardRuleId(tabId) {
  return PEACOCK_STOPSTREAM_GUARD_ID_BASE + (Math.abs(tabId) % 9000);
}

async function disarmPeacockStopStreamGuard(tabId) {
  const existingTimer = peacockStopStreamGuardTimers.get(tabId);
  if (existingTimer) {
    clearTimeout(existingTimer);
    peacockStopStreamGuardTimers.delete(tabId);
  }
  peacockStopStreamGuardDeadlines.delete(tabId);
  peacockStopStreamGuardScheduledAt.delete(tabId);
  if (chrome.alarms && chrome.alarms.clear) {
    chrome.alarms.clear(`${PEACOCK_STOPSTREAM_GUARD_ALARM_PREFIX}${tabId}`).catch(() => {});
  }
  if (!chrome.declarativeNetRequest || !chrome.declarativeNetRequest.updateSessionRules) return;
  const ruleId = peacockStopStreamGuardRuleId(tabId);
  try {
    await chrome.declarativeNetRequest.updateSessionRules({ removeRuleIds: [ruleId] });
  } catch (err) {
    console.warn("xPrivacyGuard: Could not remove Peacock stopStream guard rule:", err);
  }
}

function schedulePeacockStopStreamGuardDisarm(tabId, delayMs, { onlyExtend = false } = {}) {
  const now = Date.now();
  const deadline = peacockStopStreamGuardDeadlines.get(tabId) || (now + PEACOCK_STOPSTREAM_GUARD_MAX_MS);
  const clampedTarget = Math.min(deadline, now + Math.max(0, delayMs));
  const currentTarget = peacockStopStreamGuardScheduledAt.get(tabId) || 0;
  if (onlyExtend && currentTarget >= clampedTarget) {
    return;
  }
  const effectiveDelay = Math.max(0, clampedTarget - now);
  const existingTimer = peacockStopStreamGuardTimers.get(tabId);
  if (existingTimer) clearTimeout(existingTimer);
  const timer = setTimeout(() => {
    disarmPeacockStopStreamGuard(tabId).catch(() => {});
  }, effectiveDelay);
  peacockStopStreamGuardTimers.set(tabId, timer);
  peacockStopStreamGuardScheduledAt.set(tabId, clampedTarget);
}

async function armPeacockStopStreamGuard(tabId) {
  if (peacockGuardDisabled || typeof tabId !== "number" || tabId <= 0) return;
  if (!chrome.declarativeNetRequest || !chrome.declarativeNetRequest.updateSessionRules) return;
  const ruleId = peacockStopStreamGuardRuleId(tabId);
  try {
    await chrome.declarativeNetRequest.updateSessionRules({
      removeRuleIds: [ruleId],
      addRules: [
        {
          id: ruleId,
          priority: 500,
          action: { type: "block" },
          condition: {
            urlFilter: "||play.ovp.peacocktv.com/concurrency/streams/",
            requestMethods: ["put"],
            tabIds: [tabId],
            resourceTypes: ["xmlhttprequest", "other"]
          }
        }
      ]
    });
    peacockStopStreamGuardDeadlines.set(tabId, Date.now() + PEACOCK_STOPSTREAM_GUARD_MAX_MS);
    schedulePeacockStopStreamGuardDisarm(tabId, PEACOCK_STOPSTREAM_GUARD_MAX_MS);
    if (chrome.alarms && chrome.alarms.create) {
      chrome.alarms.create(`${PEACOCK_STOPSTREAM_GUARD_ALARM_PREFIX}${tabId}`, {
        delayInMinutes: 1.5
      });
    }
  } catch (err) {
    console.warn("xPrivacyGuard: Could not install Peacock stopStream guard rule:", err);
  }
}

function registerPeacockStopStreamGuardListeners() {
  if (!chrome.webRequest || !chrome.declarativeNetRequest) return;
  if (chrome.webRequest.onBeforeRequest) {
    chrome.webRequest.onBeforeRequest.addListener(
      (details) => {
        if (details && details.method === "POST" && typeof details.tabId === "number" && details.tabId > 0) {
          armPeacockStopStreamGuard(details.tabId).catch(() => {});
        }
      },
      { urls: ["https://play.ovp.peacocktv.com/video/playouts/*"] }
    );
  }
  if (chrome.webRequest.onCompleted) {
    chrome.webRequest.onCompleted.addListener(
      (details) => {
        if (
          details
          && typeof details.tabId === "number"
          && details.tabId > 0
          && typeof details.statusCode === "number"
          && details.statusCode >= 200
          && details.statusCode < 300
          && peacockStopStreamGuardTimers.has(details.tabId)
        ) {
          schedulePeacockStopStreamGuardDisarm(details.tabId, PEACOCK_STOPSTREAM_GUARD_POST_FALLBACK_MS);
        }
      },
      {
        urls: [
          "https://*.cdn.peacocktv.com/pub/global/*/master_cmaf.mpd*",
          "https://*.pck.netskrt.net/pub/global/*/master_cmaf.mpd*"
        ]
      }
    );
  }
  if (chrome.webRequest.onErrorOccurred) {
    // Peacock retries premature stopStream calls multiple times (~3s apart) after
    // /intpsfvod/ + /dai/ ad-manifest failover. Extend the quiet window whenever a
    // retry is blocked (up to the hard deadline) so later retries cannot slip through
    // and delete the streamingTicket before the 10-minute heartbeat.
    chrome.webRequest.onErrorOccurred.addListener(
      (details) => {
        if (
          details
          && details.method === "PUT"
          && details.error === "net::ERR_BLOCKED_BY_CLIENT"
          && typeof details.tabId === "number"
          && details.tabId > 0
          && peacockStopStreamGuardTimers.has(details.tabId)
        ) {
          schedulePeacockStopStreamGuardDisarm(details.tabId, PEACOCK_STOPSTREAM_GUARD_POST_BLOCK_MS, {
            onlyExtend: true
          });
        }
      },
      { urls: ["https://play.ovp.peacocktv.com/concurrency/streams/*"] }
    );
  }
  if (chrome.tabs && chrome.tabs.onRemoved) {
    chrome.tabs.onRemoved.addListener((tabId) => {
      if (peacockStopStreamGuardTimers.has(tabId)) {
        disarmPeacockStopStreamGuard(tabId).catch(() => {});
      }
    });
  }
}

registerPeacockStopStreamGuardListeners();

function registerWebRequestBlockListener() {
  if (!chrome.webRequest || !chrome.webRequest.onErrorOccurred) return;
  chrome.webRequest.onErrorOccurred.addListener(
    async (details) => {
      if (details.error !== "net::ERR_BLOCKED_BY_CLIENT") return;

      let hostname = "";
      try {
        hostname = new URL(details.initiator || details.url).hostname;
      } catch (err) {
        try {
          hostname = new URL(details.url).hostname;
        } catch (e) {
          hostname = "unknown";
        }
      }

      try {
        const data = await chrome.storage.local.get(["excludedDomains", "filterDisabledDomains"]);
        const disabled = [
          ...normalizeExcludedDomains(data.excludedDomains),
          ...normalizeExcludedDomains(data.filterDisabledDomains)
        ];
        const host = hostname.toLowerCase().replace(/\.$/, "");
        if (disabled.some((domain) => host === domain || host.endsWith(`.${domain}`))) return;
      } catch (err) {
        // Keep best-effort blocked-request accounting available if settings cannot be read.
      }

      if (typeof details.tabId === "number" && details.tabId > 0) {
        recordBlockedRequest(details.tabId, details.requestId);
      }
      const reqTabId = typeof details.tabId === "number" && details.tabId > 0 ? details.tabId : null;
      FilterEngine.addStats("blocked", hostname, `Blocked ${details.url}`, reqTabId)
        .catch((err) => console.error("xPrivacyGuard: Could not record blocked request:", err));
    },
    { urls: ["<all_urls>"] }
  );
}

registerWebRequestBlockListener();

// SiteTunnel companion integration: atomically replaces a single managed proxy IP in excludedDomains
// and removes any previous SiteTunnel IP on switch or disconnect so stale IPs never accumulate.
if (chrome.runtime && chrome.runtime.onMessageExternal) {
  chrome.runtime.onMessageExternal.addListener((message, sender, sendResponse) => {
    if (!message || message.type !== "SITETUNNEL_SET_MANAGED_BYPASS_IP") return false;
    (async () => {
      try {
        const rawIp = typeof message.ip === "string" ? message.ip.trim() : "";
        const validIpv4 = /^\d{1,3}(\.\d{1,3}){3}$/.test(rawIp) ? rawIp : "";
        const data = await chrome.storage.local.get(["excludedDomains", "siteTunnelManagedIp"]);
        const prevIp = typeof data.siteTunnelManagedIp === "string" ? data.siteTunnelManagedIp.trim() : "";
        let list = normalizeExcludedDomains(data.excludedDomains || []);
        if (prevIp) {
          list = list.filter((d) => d !== prevIp);
        }
        if (validIpv4 && !list.includes(validIpv4)) {
          list.push(validIpv4);
        }
        await chrome.storage.local.set({
          excludedDomains: list,
          siteTunnelManagedIp: validIpv4 || null
        });
        sendResponse({ ok: true, ip: validIpv4 || null });
      } catch (err) {
        sendResponse({ ok: false, error: err && err.message ? err.message : String(err) });
      }
    })();
    return true;
  });
}

if (typeof module !== "undefined" && module.exports) {
  module.exports = {
    initBadgeAppearance,
    formatBadgeCount,
    updateTabBadge,
    recordBlockedRequest,
    resetTabBlockCount,
    clearAllTabBadges,
    isDomainMuted,
    applyTabMute,
    applyAllMutedSites,
    syncAllowCopyPasteScript,
    syncGpcState,
    getProtectionIconState,
    updateTabIcon,
    refreshAllTabIcons,
    tabBlockCounts,
    seenBlockRequests
  };
}
