if (typeof document !== "undefined") {
  document.addEventListener("DOMContentLoaded", () => {
  const modeSelect = document.getElementById("mode");
  const gpcCheckbox = document.getElementById("enableGPC");
  const domainListEl = document.getElementById("domain-list");
  const newDomainInput = document.getElementById("new-domain-input");
  const addDomainBtn = document.getElementById("add-domain-btn");
  const savedBanner = document.getElementById("saved-banner");
  const errorBanner = document.getElementById("error-banner");
  const listContainer = document.getElementById("filter-lists");
  const customRulesContainer = document.getElementById("custom-filter-rules");
  const debugLogContainer = document.getElementById("filter-debug-log");
  const mutedSitesListEl = document.getElementById("muted-sites-list");
  const newMutedSiteInput = document.getElementById("new-muted-site-input");
  const addMutedSiteBtn = document.getElementById("add-muted-site-btn");

  let excludedDomains = [];
  let mutedSites = [];
  let filterLists = [];
  let customRules = [];
  let debugLog = [];
  let openTabs = [];
  let isLiveLogEnabled = true;
  const debugCategorySelect = document.getElementById("debug-category");
  const debugTabSelect = document.getElementById("debug-tab");
  const refreshDebugLogBtn = document.getElementById("refresh-filter-debug-log");
  const copyDebugLogBtn = document.getElementById("copy-filter-debug-log");
  const exportDebugLogBtn = document.getElementById("export-filter-debug-log");
  const liveDebugLogCheckbox = document.getElementById("live-debug-log");
  const exportSettingsBtn = document.getElementById("export-settings-btn");
  const copySettingsBtn = document.getElementById("copy-settings-btn");
  const importSettingsBtn = document.getElementById("import-settings-btn");
  const importSettingsFileInput = document.getElementById("import-settings-file");
  const cookieOobeNoticeEl = document.getElementById("cookie-oobe-notice");
  const cookieDeleteTabCheck = document.getElementById("cookie-delete-tab-close");
  const cookieDeleteChromeCheck = document.getElementById("cookie-delete-chrome-close");
  const cookieCleanNowBtn = document.getElementById("cookie-clean-now-btn");
  const cookieWhitelistTextarea = document.getElementById("cookie-whitelist-textarea");
  const cookieWhitelistCountEl = document.getElementById("cookie-whitelist-count");
  const saveCookieWhitelistBtn = document.getElementById("save-cookie-whitelist-btn");
  let cookieManagerState = {
    setup: false,
    deleteOnTabClose: false,
    deleteOnChromeClose: false,
    whitelist: []
  };

  function cleanDomain(input) {
    if (!input) return "";
    let str = input.trim().toLowerCase();
    str = str.replace(/^(https?:\/\/)?(www\.)?/, "");
    str = str.split("/")[0].split("?")[0].split("#")[0].split(":")[0];
    return str;
  }

  function showSavedBanner(msg = "Settings saved successfully!") {
    errorBanner.style.display = "none";
    savedBanner.textContent = msg;
    savedBanner.style.display = "block";
    setTimeout(() => {
      savedBanner.style.display = "none";
    }, 2000);
  }

  function showError(error) {
    errorBanner.textContent = error instanceof Error ? error.message : String(error);
    errorBanner.style.display = "block";
    savedBanner.style.display = "none";
  }

  async function sendFilterMessage(action, data = {}) {
    const response = await chrome.runtime.sendMessage({ action, ...data });
    if (!response || !response.success) {
      throw new Error(response && response.error ? response.error : "Filter operation failed.");
    }
    return response;
  }

  function formatDate(value) {
    return value ? new Date(value).toLocaleString() : "Never updated";
  }

  function renderFilterLists() {
    listContainer.replaceChildren();
    if (!filterLists.length) {
      const empty = document.createElement("div");
      empty.className = "empty-notice";
      empty.textContent = "No filter lists configured.";
      listContainer.appendChild(empty);
      return;
    }
    for (const list of filterLists) {
      const row = document.createElement("div");
      row.className = "filter-list";
      const enabled = document.createElement("input");
      enabled.type = "checkbox";
      enabled.checked = list.enabled !== false;
      enabled.setAttribute("aria-label", `Enable ${list.name}`);
      enabled.addEventListener("change", () => updateList(list.id, { enabled: enabled.checked }));

      const main = document.createElement("div");
      main.className = "filter-list-main";
      const title = document.createElement("div");
      title.className = "filter-list-name";
      title.textContent = list.name;
      const meta = document.createElement("div");
      meta.className = "filter-list-meta";
      meta.textContent = `${list.ruleCount || 0} rules · Updated ${formatDate(list.lastSuccess)} · ${list.url}`;
      main.append(title, meta);
      if (list.lastError) {
        const error = document.createElement("div");
        error.className = "filter-list-meta";
        error.textContent = `Last update failed: ${list.lastError}`;
        main.appendChild(error);
      }

      const actions = document.createElement("div");
      actions.className = "filter-list-actions";
      const update = document.createElement("button");
      update.type = "button";
      update.textContent = "Update";
      update.addEventListener("click", () => runListAction("refreshFilterList", { id: list.id }));
      actions.appendChild(update);
      if (!list.isDefault) {
        const remove = document.createElement("button");
        remove.type = "button";
        remove.textContent = "Remove";
        remove.addEventListener("click", () => runListAction("removeFilterList", { id: list.id }));
        actions.appendChild(remove);
      }
      row.append(enabled, main, actions);
      listContainer.appendChild(row);
    }
  }

  function renderCustomRules() {
    customRulesContainer.replaceChildren();
    if (!customRules.length) {
      const empty = document.createElement("div");
      empty.className = "empty-notice";
      empty.textContent = "No custom rules.";
      customRulesContainer.appendChild(empty);
      return;
    }
    for (const item of customRules) {
      const row = document.createElement("div");
      row.className = "custom-rule";
      const enabled = document.createElement("input");
      enabled.type = "checkbox";
      enabled.checked = item.enabled !== false;
      enabled.setAttribute("aria-label", "Enable custom rule");
      enabled.addEventListener("change", () => saveCustomRule(item.id, { enabled: enabled.checked }));
      const value = document.createElement("input");
      value.type = "text";
      value.value = item.rule;
      value.setAttribute("aria-label", "Custom filter rule");
      value.addEventListener("change", () => saveCustomRule(item.id, { rule: value.value }));
      const remove = document.createElement("button");
      remove.type = "button";
      remove.textContent = "Delete";
      remove.addEventListener("click", () => {
        customRules = customRules.filter((rule) => rule.id !== item.id);
        persistCustomRules();
      });
      row.append(enabled, value, remove);
      customRulesContainer.appendChild(row);
    }
  }

  async function updateOpenTabs() {
    try {
      const response = await chrome.runtime.sendMessage({ action: "getOpenTabs" });
      if (response && response.success && Array.isArray(response.tabs)) {
        openTabs = response.tabs;
      }
    } catch (e) {
      // Best-effort
    }
    populateTabSelect();
  }

  function populateTabSelect() {
    if (!debugTabSelect) return;
    const currentVal = debugTabSelect.value || "all";
    debugTabSelect.replaceChildren();

    const allOption = document.createElement("option");
    allOption.value = "all";
    allOption.textContent = "All tabs & background";
    debugTabSelect.appendChild(allOption);

    // Group tabs by ID
    const knownTabIds = new Set();
    for (const tab of openTabs) {
      if (typeof tab.id === "number") {
        knownTabIds.add(tab.id);
        const opt = document.createElement("option");
        opt.value = String(tab.id);
        let label = tab.title ? tab.title.slice(0, 45) : "";
        if (tab.url) {
          try {
            const host = new URL(tab.url).hostname;
            label = label ? `${label} (${host})` : host;
          } catch (e) {}
        }
        opt.textContent = `[Tab ${tab.id}] ${label || "Untitled"}`;
        debugTabSelect.appendChild(opt);
      }
    }

    // Also include any tabs seen in logs that are no longer active
    const loggedTabIds = new Set(debugLog.map((l) => l.tabId).filter((id) => typeof id === "number"));
    for (const id of loggedTabIds) {
      if (!knownTabIds.has(id)) {
        const opt = document.createElement("option");
        opt.value = String(id);
        opt.textContent = `[Tab ${id}] (Closed / Previous)`;
        debugTabSelect.appendChild(opt);
      }
    }

    if ([...debugTabSelect.options].some((o) => o.value === currentVal)) {
      debugTabSelect.value = currentVal;
    } else {
      debugTabSelect.value = "all";
    }
  }

  function getTabDisplay(tabId) {
    if (typeof tabId !== "number") return "";
    const found = openTabs.find((t) => t.id === tabId);
    if (found && found.title) {
      return `Tab ${tabId} ("${found.title.slice(0, 30)}")`;
    }
    return `Tab ${tabId}`;
  }

  async function refreshDebugLogsOnly() {
    try {
      const response = await sendFilterMessage("getFilterData");
      debugLog = response.debugLog || [];
      if (response.stats) {
        for (const cat of ["blocked", "allowed", "cosmetic", "scriptlet"]) {
          const el = document.getElementById(`stat-${cat}`);
          if (el) el.textContent = String(response.stats[cat] || 0);
        }
      }
      await updateOpenTabs();
      renderDebugLog();
    } catch (e) {
      console.warn("xPrivacyGuard: Could not refresh debug logs:", e);
    }
  }

  function getFilteredLogEntries() {
    const category = debugCategorySelect ? debugCategorySelect.value : "all";
    const tabFilter = debugTabSelect ? debugTabSelect.value : "all";
    return debugLog.filter((entry) => {
      const matchCat = category === "all" || entry.category === category;
      const matchTab = tabFilter === "all" || String(entry.tabId) === tabFilter;
      return matchCat && matchTab;
    });
  }

  function formatLogEntry(entry) {
    const tabInfo = typeof entry.tabId === "number" ? ` · ${getTabDisplay(entry.tabId)}` : "";
    return `${new Date(entry.time).toLocaleString()} · ${entry.category}${tabInfo} · ${entry.hostname || "unknown"} · ${entry.message}`;
  }

  function renderDebugLog() {
    const entries = getFilteredLogEntries();
    debugLogContainer.replaceChildren();
    if (!entries.length) {
      const empty = document.createElement("div");
      empty.className = "empty-notice";
      empty.textContent = "No matching debug events.";
      debugLogContainer.appendChild(empty);
      return;
    }
    for (const entry of entries) {
      const row = document.createElement("div");
      row.className = "debug-entry";
      row.style.userSelect = "text";
      row.textContent = formatLogEntry(entry);
      debugLogContainer.appendChild(row);
    }
  }

  async function updateList(id, update) {
    try {
      const response = await sendFilterMessage("setFilterListEnabled", { id, enabled: update.enabled });
      filterLists = filterLists.map((list) => list.id === id ? response.list : list);
      renderFilterLists();
      showSavedBanner();
    } catch (error) {
      showError(error);
      await loadFilterData();
    }
  }

  async function runListAction(action, data) {
    try {
      await sendFilterMessage(action, data);
      await loadFilterData();
      showSavedBanner();
    } catch (error) {
      showError(error);
      await loadFilterData();
    }
  }

  async function loadFilterData() {
    const response = await sendFilterMessage("getFilterData");
    filterLists = response.lists || [];
    customRules = response.rules || [];
    debugLog = response.debugLog || [];
    document.getElementById("filter-debug").checked = response.debug === true;
    document.getElementById("disable-filter-stats").checked = response.disableStats === true;
    document.getElementById("filter-update-hours").value = String(response.updateHours || 24);
    for (const category of ["blocked", "allowed", "cosmetic", "scriptlet"]) {
      document.getElementById(`stat-${category}`).textContent = String(response.stats[category] || 0);
    }
    renderFilterLists();
    renderCustomRules();
    await updateOpenTabs();
    renderDebugLog();
  }

  async function persistCustomRules() {
    try {
      const response = await sendFilterMessage("saveCustomFilterRules", { rules: customRules });
      customRules = response.rules;
      renderCustomRules();
      showSavedBanner();
    } catch (error) {
      showError(error);
      await loadFilterData();
    }
  }

  async function saveCustomRule(id, update) {
    customRules = customRules.map((item) => item.id === id ? { ...item, ...update } : item);
    await persistCustomRules();
  }

  function renderMutedSites() {
    mutedSitesListEl.innerHTML = "";
    if (mutedSites.length === 0) {
      const emptyDiv = document.createElement("div");
      emptyDiv.className = "empty-notice";
      emptyDiv.textContent = "No sites muted";
      mutedSitesListEl.appendChild(emptyDiv);
      return;
    }

    mutedSites.forEach((site) => {
      const itemDiv = document.createElement("div");
      itemDiv.className = "domain-item";
      const textSpan = document.createElement("span");
      textSpan.textContent = site;
      const removeBtn = document.createElement("button");
      removeBtn.className = "remove-btn";
      removeBtn.textContent = "✕";
      removeBtn.title = `Remove ${site}`;
      removeBtn.setAttribute("aria-label", `Remove ${site}`);
      removeBtn.onclick = () => removeMutedSite(site);
      itemDiv.appendChild(textSpan);
      itemDiv.appendChild(removeBtn);
      mutedSitesListEl.appendChild(itemDiv);
    });
  }

  async function saveMutedSites() {
    try {
      await chrome.storage.local.set({ mutedSites });
      if (chrome.runtime && chrome.runtime.sendMessage) {
        chrome.runtime.sendMessage({ action: "syncMutedSites" }).catch(() => {});
      }
      showSavedBanner();
    } catch (err) {
      console.error("xPrivacyGuard: Could not save muted sites:", err);
      showError(err);
    }
  }

  async function removeMutedSite(siteToRemove) {
    mutedSites = mutedSites.filter((s) => s.toLowerCase() !== siteToRemove.toLowerCase());
    renderMutedSites();
    await saveMutedSites();
  }

  async function addMutedSite() {
    const cleaned = cleanDomain(newMutedSiteInput.value);
    if (!cleaned) return;
    if (!mutedSites.some((s) => s.toLowerCase() === cleaned.toLowerCase())) {
      mutedSites.push(cleaned);
      newMutedSiteInput.value = "";
      renderMutedSites();
      await saveMutedSites();
    }
  }

  function renderDomains() {
    domainListEl.innerHTML = "";
    if (excludedDomains.length === 0) {
      const emptyDiv = document.createElement("div");
      emptyDiv.className = "empty-notice";
      emptyDiv.textContent = "No domains excluded";
      domainListEl.appendChild(emptyDiv);
      return;
    }

    excludedDomains.forEach((domain) => {
      const itemDiv = document.createElement("div");
      itemDiv.className = "domain-item";
      const textSpan = document.createElement("span");
      textSpan.textContent = domain;
      const removeBtn = document.createElement("button");
      removeBtn.className = "remove-btn";
      removeBtn.textContent = "✕";
      removeBtn.title = `Remove ${domain}`;
      removeBtn.onclick = () => removeDomain(domain);
      itemDiv.appendChild(textSpan);
      itemDiv.appendChild(removeBtn);
      domainListEl.appendChild(itemDiv);
    });
  }

  function renderCookieManager() {
    if (cookieOobeNoticeEl) {
      cookieOobeNoticeEl.style.display = cookieManagerState.setup ? "none" : "block";
    }
    if (cookieDeleteTabCheck) cookieDeleteTabCheck.checked = cookieManagerState.deleteOnTabClose === true;
    if (cookieDeleteChromeCheck) cookieDeleteChromeCheck.checked = cookieManagerState.deleteOnChromeClose === true;
    if (cookieCleanNowBtn) cookieCleanNowBtn.disabled = !cookieManagerState.setup;
    if (cookieWhitelistTextarea && document.activeElement !== cookieWhitelistTextarea) {
      cookieWhitelistTextarea.value = (cookieManagerState.whitelist || []).join("\n");
    }
    if (cookieWhitelistCountEl) {
      cookieWhitelistCountEl.textContent = String((cookieManagerState.whitelist || []).length);
    }
  }

  async function saveCookieManagerFromUI(includeWhitelist = false) {
    try {
      const payload = {
        action: "saveCookieManagerSettings",
        setup: true,
        deleteOnTabClose: cookieDeleteTabCheck ? cookieDeleteTabCheck.checked : false,
        deleteOnChromeClose: cookieDeleteChromeCheck ? cookieDeleteChromeCheck.checked : false
      };
      if (includeWhitelist && cookieWhitelistTextarea) {
        payload.whitelist = cookieWhitelistTextarea.value.split(/\r?\n/);
      }
      const res = await chrome.runtime.sendMessage(payload);
      if (!res || !res.success) {
        throw new Error((res && res.error) || "Could not save Cookie Manager settings.");
      }
      cookieManagerState = {
        setup: res.setup === true,
        deleteOnTabClose: res.deleteOnTabClose === true,
        deleteOnChromeClose: res.deleteOnChromeClose === true,
        whitelist: Array.isArray(res.whitelist) ? res.whitelist : []
      };
      if (cookieWhitelistTextarea) {
        cookieWhitelistTextarea.value = cookieManagerState.whitelist.join("\n");
      }
      renderCookieManager();
      showSavedBanner(includeWhitelist ? "Cookie whitelist saved!" : "Cookie Manager settings saved!");
    } catch (err) {
      console.error("xPrivacyGuard: Could not save Cookie Manager settings:", err);
      showError(err);
    }
  }

  async function loadSettings() {
    const data = await chrome.storage.local.get([
      "mode",
      "enableGPC",
      "excludedDomains",
      "mutedSites",
      "cookieManagerSetup",
      "cookieDeleteOnTabClose",
      "cookieDeleteOnChromeClose",
      "cookieWhitelist"
    ]);
    const mode = data.mode === "cautious" || data.mode === "extreme"
      ? "cautious"
      : "daily";
    modeSelect.value = mode;
    if (data.mode !== mode) {
      await chrome.storage.local.set({ mode });
    }
    gpcCheckbox.checked = data.enableGPC !== false;
    excludedDomains = data.excludedDomains || [];
    renderDomains();
    mutedSites = data.mutedSites || [];
    renderMutedSites();
    cookieManagerState = {
      setup: data.cookieManagerSetup === true,
      deleteOnTabClose: data.cookieDeleteOnTabClose === true,
      deleteOnChromeClose: data.cookieDeleteOnChromeClose === true,
      whitelist: Array.isArray(data.cookieWhitelist) ? data.cookieWhitelist : []
    };
    renderCookieManager();
    await loadFilterData();
  }

  async function saveSettings(syncExclusions = false, syncScripts = false) {
    await chrome.storage.local.set({
      mode: modeSelect.value,
      enableGPC: gpcCheckbox.checked,
      excludedDomains
    });
    if (syncExclusions || syncScripts) {
      const response = await chrome.runtime.sendMessage({ action: "syncContentScripts" });
      if (!response || !response.success) {
        throw new Error(response && response.error ? response.error : "Could not sync extension settings.");
      }
    }
    showSavedBanner();
  }

  async function removeDomain(domainToRemove) {
    excludedDomains = excludedDomains.filter((d) => d.toLowerCase() !== domainToRemove.toLowerCase());
    renderDomains();
    try {
      await saveSettings(true);
    } catch (err) {
      console.error("xPrivacyGuard: Could not update domain exclusions:", err);
      alert(`Could not update domain exclusions: ${err.message}`);
    }
  }

  async function addDomain() {
    const cleaned = cleanDomain(newDomainInput.value);
    if (!cleaned) return;
    if (!excludedDomains.includes(cleaned)) {
      excludedDomains.push(cleaned);
      newDomainInput.value = "";
      renderDomains();
      try {
        await saveSettings(true);
      } catch (err) {
        console.error("xPrivacyGuard: Could not update domain exclusions:", err);
        alert(`Could not update domain exclusions: ${err.message}`);
      }
    }
  }

  async function addFilterList() {
    try {
      await sendFilterMessage("addFilterList", {
        name: document.getElementById("new-list-name").value,
        url: document.getElementById("new-list-url").value
      });
      document.getElementById("new-list-name").value = "";
      document.getElementById("new-list-url").value = "";
      await loadFilterData();
      showSavedBanner();
    } catch (error) {
      showError(error);
      await loadFilterData();
    }
  }

  async function addCustomRule() {
    const input = document.getElementById("new-filter-rule");
    const rule = input.value.trim();
    if (!rule) return;
    customRules.push({ id: crypto.randomUUID(), rule, enabled: true });
    input.value = "";
    await persistCustomRules();
  }

  modeSelect.addEventListener("change", async () => {
    try {
      await saveSettings(false, true);
    } catch (err) {
      console.error("xPrivacyGuard: Could not update protection mode:", err);
      alert(`Could not update protection mode: ${err.message}`);
    }
  });
  gpcCheckbox.addEventListener("change", () => saveSettings().catch(showError));
  addDomainBtn.addEventListener("click", addDomain);
  if (addMutedSiteBtn) addMutedSiteBtn.addEventListener("click", addMutedSite);
  if (newMutedSiteInput) {
    newMutedSiteInput.addEventListener("keydown", (e) => {
      if (e.key === "Enter") addMutedSite();
    });
  }
  newDomainInput.addEventListener("keydown", (e) => {
    if (e.key === "Enter") addDomain();
  });
  document.getElementById("add-list-btn").addEventListener("click", addFilterList);
  document.getElementById("add-filter-rule-btn").addEventListener("click", addCustomRule);
  document.getElementById("new-filter-rule").addEventListener("keydown", (event) => {
    if (event.key === "Enter") addCustomRule();
  });
  document.getElementById("filter-update-hours").addEventListener("change", async (event) => {
    try {
      await sendFilterMessage("setFilterUpdateHours", { hours: event.target.value });
      showSavedBanner();
    } catch (error) {
      showError(error);
      await loadFilterData();
    }
  });
  document.getElementById("filter-debug").addEventListener("change", async (event) => {
    const requestedState = event.target.checked;
    try {
      if (requestedState) {
        const granted = await chrome.permissions.request({
          permissions: ["declarativeNetRequestFeedback"]
        });
        if (!granted) {
          throw new Error("DNR match feedback permission was not granted.");
        }
      } else {
        await sendFilterMessage("setFilterDebug", { enabled: false });
      }
      if (requestedState) await sendFilterMessage("setFilterDebug", { enabled: true });
      await loadFilterData();
      showSavedBanner();
    } catch (error) {
      event.target.checked = !requestedState;
      showError(error);
    }
  });
  if (debugCategorySelect) {
    debugCategorySelect.addEventListener("change", () => renderDebugLog());
  }
  if (debugTabSelect) {
    debugTabSelect.addEventListener("change", () => renderDebugLog());
  }
  if (refreshDebugLogBtn) {
    refreshDebugLogBtn.addEventListener("click", async () => {
      await refreshDebugLogsOnly();
      showSavedBanner();
    });
  }

  if (copyDebugLogBtn) {
    copyDebugLogBtn.addEventListener("click", async () => {
      const entries = getFilteredLogEntries();
      if (!entries.length) {
        showError("No logs to copy.");
        return;
      }
      const text = entries.map(formatLogEntry).join("\n");
      try {
        await navigator.clipboard.writeText(text);
        showSavedBanner();
      } catch (e) {
        // Fallback using textarea execCommand
        const ta = document.createElement("textarea");
        ta.value = text;
        document.body.appendChild(ta);
        ta.select();
        document.execCommand("copy");
        document.body.removeChild(ta);
        showSavedBanner();
      }
    });
  }

  if (exportDebugLogBtn) {
    exportDebugLogBtn.addEventListener("click", () => {
      const entries = getFilteredLogEntries();
      if (!entries.length) {
        showError("No logs to export.");
        return;
      }
      const text = entries.map(formatLogEntry).join("\r\n");
      const blob = new Blob([text], { type: "text/plain;charset=utf-8" });
      const url = URL.createObjectURL(blob);
      const a = document.createElement("a");
      a.href = url;
      const ts = new Date().toISOString().replace(/[:.]/g, "-");
      a.download = `xprivacyguard-logs-${ts}.txt`;
      document.body.appendChild(a);
      a.click();
      document.body.removeChild(a);
      URL.revokeObjectURL(url);
    });
  }

  if (liveDebugLogCheckbox) {
    liveDebugLogCheckbox.addEventListener("change", (e) => {
      isLiveLogEnabled = e.target.checked;
    });
  }

  if (chrome.storage && chrome.storage.onChanged) {
    chrome.storage.onChanged.addListener((changes, namespace) => {
      if (namespace === "local" && changes.mutedSites && Array.isArray(changes.mutedSites.newValue)) {
        mutedSites = changes.mutedSites.newValue;
        renderMutedSites();
      }
      if (namespace === "local" && (
        changes.cookieManagerSetup !== undefined
        || changes.cookieDeleteOnTabClose !== undefined
        || changes.cookieDeleteOnChromeClose !== undefined
        || changes.cookieWhitelist !== undefined
      )) {
        if (changes.cookieManagerSetup !== undefined) cookieManagerState.setup = changes.cookieManagerSetup.newValue === true;
        if (changes.cookieDeleteOnTabClose !== undefined) cookieManagerState.deleteOnTabClose = changes.cookieDeleteOnTabClose.newValue === true;
        if (changes.cookieDeleteOnChromeClose !== undefined) cookieManagerState.deleteOnChromeClose = changes.cookieDeleteOnChromeClose.newValue === true;
        if (changes.cookieWhitelist !== undefined) cookieManagerState.whitelist = Array.isArray(changes.cookieWhitelist.newValue) ? changes.cookieWhitelist.newValue : [];
        renderCookieManager();
      }
      if (namespace === "local" && (changes.filterDebugLog || changes.filterStats)) {
        if (isLiveLogEnabled) {
          if (changes.filterDebugLog && Array.isArray(changes.filterDebugLog.newValue)) {
            debugLog = changes.filterDebugLog.newValue;
          }
          if (changes.filterStats && typeof changes.filterStats.newValue === "object") {
            const stats = changes.filterStats.newValue;
            const totals = { blocked: 0, allowed: 0, cosmetic: 0, scriptlet: 0 };
            for (const site of Object.values(stats || {})) {
              for (const cat of Object.keys(totals)) totals[cat] += (site[cat] || 0);
            }
            for (const cat of Object.keys(totals)) {
              const el = document.getElementById(`stat-${cat}`);
              if (el) el.textContent = String(totals[cat]);
            }
          }
          updateOpenTabs().then(() => renderDebugLog()).catch(() => renderDebugLog());
        }
      }
    });
  }

  document.getElementById("clear-filter-debug-log").addEventListener("click", async () => {
    try {
      await sendFilterMessage("clearFilterDebugLog");
      debugLog = [];
      populateTabSelect();
      renderDebugLog();
      showSavedBanner();
    } catch (error) {
      showError(error);
    }
  });
  document.getElementById("reset-filter-stats").addEventListener("click", async () => {
    try {
      await sendFilterMessage("resetFilterStats");
      for (const category of ["blocked", "allowed", "cosmetic", "scriptlet"]) {
        const el = document.getElementById(`stat-${category}`);
        if (el) el.textContent = "0";
      }
      showSavedBanner();
    } catch (error) {
      showError(error);
    }
  });
  document.getElementById("disable-filter-stats").addEventListener("change", async (event) => {
    const disabled = event.target.checked;
    try {
      await sendFilterMessage("setDisableFilterStats", { disabled });
      showSavedBanner();
    } catch (error) {
      event.target.checked = !disabled;
      showError(error);
    }
  });

  async function exportSettings() {
    try {
      const data = await chrome.storage.local.get([
        "mode",
        "enableGPC",
        "excludedDomains",
        "mutedSites",
        "allowCopyPasteDomains",
        "filterDisabledDomains",
        "filterLists",
        "customFilterRules",
        "filterUpdateHours",
        "disableFilterStats",
        "filterDebug",
        "cookieManagerSetup",
        "cookieDeleteOnTabClose",
        "cookieDeleteOnChromeClose",
        "cookieWhitelist",
        "hiddenElements"
      ]);
      const payload = buildSettingsExportPayload(data, {
        mode: modeSelect ? modeSelect.value : "daily",
        enableGPC: gpcCheckbox ? gpcCheckbox.checked : true,
        excludedDomains,
        mutedSites,
        filterLists,
        customFilterRules: customRules,
        filterUpdateHours: document.getElementById("filter-update-hours")?.value,
        cookieManager: cookieManagerState,
        hiddenElements: ehHiddenElements
      });
      const jsonStr = JSON.stringify(payload, null, 2);
      const blob = new Blob([jsonStr], { type: "application/json;charset=utf-8" });
      const url = URL.createObjectURL(blob);
      const a = document.createElement("a");
      a.href = url;
      a.download = `xprivacyguard-settings.json`;
      document.body.appendChild(a);
      a.click();
      document.body.removeChild(a);
      URL.revokeObjectURL(url);
      showSavedBanner("Settings exported successfully!");
    } catch (err) {
      console.error("xPrivacyGuard: Could not export settings:", err);
      showError(err);
    }
  }

  async function copySettings() {
    try {
      const data = await chrome.storage.local.get([
        "mode",
        "enableGPC",
        "excludedDomains",
        "mutedSites",
        "allowCopyPasteDomains",
        "filterDisabledDomains",
        "filterLists",
        "customFilterRules",
        "filterUpdateHours",
        "disableFilterStats",
        "filterDebug",
        "cookieManagerSetup",
        "cookieDeleteOnTabClose",
        "cookieDeleteOnChromeClose",
        "cookieWhitelist",
        "hiddenElements"
      ]);
      const payload = buildSettingsExportPayload(data, {
        mode: modeSelect ? modeSelect.value : "daily",
        enableGPC: gpcCheckbox ? gpcCheckbox.checked : true,
        excludedDomains,
        mutedSites,
        filterLists,
        customFilterRules: customRules,
        filterUpdateHours: document.getElementById("filter-update-hours")?.value,
        cookieManager: cookieManagerState,
        hiddenElements: ehHiddenElements
      });
      const jsonStr = JSON.stringify(payload, null, 2);
      try {
        await navigator.clipboard.writeText(jsonStr);
      } catch (e) {
        const ta = document.createElement("textarea");
        ta.value = jsonStr;
        document.body.appendChild(ta);
        ta.select();
        document.execCommand("copy");
        document.body.removeChild(ta);
      }
      showSavedBanner("Settings copied to clipboard!");
    } catch (err) {
      console.error("xPrivacyGuard: Could not copy settings:", err);
      showError(err);
    }
  }

  async function importSettings(file) {
    if (!file) return;
    try {
      const text = await file.text();
      let parsed;
      try {
        parsed = JSON.parse(text);
      } catch (e) {
        // Support legacy Cookie Manager plain-text (.txt) newline-separated domain lists
        const lines = text.split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
        if (lines.length > 0 && lines.every((l) => /^[a-z0-9.*:/_-]+$/i.test(l))) {
          parsed = lines;
        } else {
          throw new Error("Invalid settings file. Please select a valid xPrivacyGuard or Cookie Manager backup.");
        }
      }
      const toSet = parseAndValidateImportSettings(parsed);
      await chrome.storage.local.set(toSet);
      await loadSettings();
      await chrome.runtime.sendMessage({ action: "syncContentScripts" });
      await chrome.runtime.sendMessage({ action: "syncMutedSites" });
      const isCookieOnly = Object.keys(toSet).every((k) => k.startsWith("cookie"));
      const isElementHiderOnly = Object.keys(toSet).length === 1 && toSet.hiddenElements;
      showSavedBanner(
        isCookieOnly
          ? `Imported ${toSet.cookieWhitelist ? toSet.cookieWhitelist.length : 0} Cookie Manager whitelist domains!`
          : isElementHiderOnly
            ? `Imported Element Hider rules for ${Object.keys(toSet.hiddenElements).length} domains!`
            : "Settings imported successfully!"
      );
    } catch (err) {
      console.error("xPrivacyGuard: Could not import settings:", err);
      showError(err);
    } finally {
      if (importSettingsFileInput) {
        importSettingsFileInput.value = "";
      }
    }
  }

  if (exportSettingsBtn) exportSettingsBtn.addEventListener("click", exportSettings);
  if (copySettingsBtn) copySettingsBtn.addEventListener("click", copySettings);
  if (importSettingsBtn && importSettingsFileInput) {
    importSettingsBtn.addEventListener("click", () => importSettingsFileInput.click());
    importSettingsFileInput.addEventListener("change", (e) => {
      const file = e.target.files && e.target.files[0];
      if (file) importSettings(file);
    });
  }
  if (cookieDeleteTabCheck) cookieDeleteTabCheck.addEventListener("change", () => saveCookieManagerFromUI(false));
  if (cookieDeleteChromeCheck) cookieDeleteChromeCheck.addEventListener("change", () => saveCookieManagerFromUI(false));
  if (saveCookieWhitelistBtn) saveCookieWhitelistBtn.addEventListener("click", () => saveCookieManagerFromUI(true));
  if (cookieCleanNowBtn) {
    cookieCleanNowBtn.addEventListener("click", async () => {
      if (!cookieManagerState.setup) return;
      try {
        cookieCleanNowBtn.disabled = true;
        cookieCleanNowBtn.textContent = "Cleaning…";
        const res = await chrome.runtime.sendMessage({ action: "triggerCookieCleanup" });
        if (!res || !res.success) {
          throw new Error((res && res.error) || "Cookie cleanup failed.");
        }
        showSavedBanner(`Cleaned ${res.removedCookies || 0} cookies across ${res.cleanedOrigins || 0} closed origins.`);
      } catch (err) {
        showError(err);
      } finally {
        cookieCleanNowBtn.textContent = "Clean Unwhitelisted Now";
        cookieCleanNowBtn.disabled = !cookieManagerState.setup;
      }
    });
  }

  // Accessible Tabs Navigation (supports #general, #filters, #debug, #diagnostics)
  const tabButtons = Array.from(document.querySelectorAll('.tablist [role="tab"]'));
  const tabPanels = Array.from(document.querySelectorAll('[role="tabpanel"]'));

  function selectTab(targetTab, { updateHash = true } = {}) {
    if (!targetTab) return;
    const panelId = targetTab.dataset.panel;
    for (const tab of tabButtons) {
      const selected = tab === targetTab;
      tab.setAttribute("aria-selected", selected ? "true" : "false");
      tab.tabIndex = selected ? 0 : -1;
    }
    for (const panel of tabPanels) {
      const isMatch = panel.id === panelId;
      if (isMatch) {
        panel.removeAttribute("hidden");
      } else {
        panel.setAttribute("hidden", "until-found");
      }
    }
    if (updateHash && panelId) {
      const hashName = panelId.replace(/^panel-/, "");
      if (location.hash !== `#${hashName}`) {
        history.replaceState(null, "", `#${hashName}`);
      }
    }
  }

  tabButtons.forEach((tab, index) => {
    tab.tabIndex = tab.getAttribute("aria-selected") === "true" ? 0 : -1;
    tab.addEventListener("click", () => selectTab(tab));
    tab.addEventListener("keydown", (e) => {
      let nextIndex = null;
      if (e.key === "ArrowRight") nextIndex = (index + 1) % tabButtons.length;
      else if (e.key === "ArrowLeft") nextIndex = (index - 1 + tabButtons.length) % tabButtons.length;
      else if (e.key === "Home") nextIndex = 0;
      else if (e.key === "End") nextIndex = tabButtons.length - 1;
      if (nextIndex !== null) {
        e.preventDefault();
        tabButtons[nextIndex].focus();
        selectTab(tabButtons[nextIndex]);
      }
    });
  });

  tabPanels.forEach((panel) => {
    panel.addEventListener("beforematch", () => {
      const ownerTab = tabButtons.find((t) => t.dataset.panel === panel.id);
      if (ownerTab) selectTab(ownerTab);
    });
  });

  function syncTabFromHash() {
    const hash = (location.hash || "").replace(/^#/, "").toLowerCase();
    if (!hash) return;
    const match = tabButtons.find((t) => t.dataset.panel === `panel-${hash}`);
    if (match) selectTab(match, { updateHash: false });
  }
  syncTabFromHash();
  window.addEventListener("hashchange", syncTabFromHash);

  // Site & Stream Diagnostics Workbench
  const diagDomainInput = document.getElementById("diag-domain-input");
  const diagToggleBtn = document.getElementById("diag-toggle-btn");
  const diagStatusEl = document.getElementById("diag-status");
  const diagFilterType = document.getElementById("diag-filter-type");
  const diagSearchInput = document.getElementById("diag-search");
  const diagEventLogEl = document.getElementById("diag-event-log");
  const diagCopySummaryBtn = document.getElementById("diag-copy-summary-btn");
  const diagCopyJsonBtn = document.getElementById("diag-copy-json-btn");
  const diagExportJsonBtn = document.getElementById("diag-export-json-btn");
  const diagClearBtn = document.getElementById("diag-clear-btn");
  const diagLiveUpdateCheckbox = document.getElementById("diag-live-update");
  const diagTabBadge = document.getElementById("diag-tab-badge");
  const diagPresetButtons = Array.from(document.querySelectorAll("#diag-presets .chip-btn"));

  let diagState = { enabled: false, targetDomain: "peacocktv.com", events: [] };

  async function copyTextToClipboard(text) {
    try {
      await navigator.clipboard.writeText(text);
    } catch (e) {
      const ta = document.createElement("textarea");
      ta.value = text;
      document.body.appendChild(ta);
      ta.select();
      document.execCommand("copy");
      document.body.removeChild(ta);
    }
  }

  function updateDiagPresetHighlight(domain) {
    const normalized = String(domain || "").trim().toLowerCase();
    for (const btn of diagPresetButtons) {
      btn.classList.toggle("is-active", (btn.dataset.domain || "").toLowerCase() === normalized);
    }
  }

  function getFilteredDiagEvents() {
    const filter = diagFilterType ? diagFilterType.value : "all";
    const query = (diagSearchInput ? diagSearchInput.value : "").trim().toLowerCase();
    return (diagState.events || []).filter((ev) => {
      if (filter === "problems" && ev.outcome !== "http-error" && ev.outcome !== "failed") return false;
      if (filter === "http-error" && ev.outcome !== "http-error") return false;
      if (filter === "failed" && ev.outcome !== "failed") return false;
      if (filter === "concurrency" && ev.classification !== "concurrency" && ev.classification !== "drm") return false;
      if (filter === "media" && ev.classification !== "media") return false;
      if (filter === "ad-delivery" && ev.classification !== "ad-delivery") return false;
      if (query) {
        const hay = [
          ev.method,
          ev.statusCode,
          ev.error,
          ev.classification,
          ev.url,
          ev.requestHeaders && ev.requestHeaders["content-type"],
          ev.responseHeaders && ev.responseHeaders["content-type"]
        ].filter(Boolean).join(" ").toLowerCase();
        if (!hay.includes(query)) return false;
      }
      return true;
    });
  }

  function renderDiagnostics() {
    if (!diagEventLogEl) return;
    const total = diagState.events.length;
    const problemsCount = diagState.events.filter((e) => e.outcome === "http-error" || e.outcome === "failed").length;

    if (diagDomainInput && document.activeElement !== diagDomainInput) {
      diagDomainInput.value = diagState.targetDomain || "peacocktv.com";
    }
    updateDiagPresetHighlight(diagState.targetDomain);

    if (diagStatusEl) {
      const scope = diagState.targetDomain === "*" ? "all sites" : diagState.targetDomain;
      diagStatusEl.textContent = diagState.enabled
        ? `Capture is ON (${scope}) · ${total} events recorded (${problemsCount} errors/blocked, max 1,500).`
        : `Capture is OFF (${scope}) · ${total} saved events (${problemsCount} errors/blocked).`;
    }
    if (diagToggleBtn) {
      diagToggleBtn.textContent = diagState.enabled ? "Stop Capture" : "Start Capture";
      diagToggleBtn.className = diagState.enabled ? "btn btn-danger" : "btn";
    }
    if (diagTabBadge) {
      diagTabBadge.hidden = !diagState.enabled && total === 0;
      diagTabBadge.textContent = diagState.enabled ? `LIVE · ${total}` : String(total);
      diagTabBadge.classList.toggle("is-live", diagState.enabled);
    }
    const empty = total === 0;
    if (diagCopySummaryBtn) diagCopySummaryBtn.disabled = empty;
    if (diagCopyJsonBtn) diagCopyJsonBtn.disabled = empty;
    if (diagExportJsonBtn) diagExportJsonBtn.disabled = empty;
    if (diagClearBtn) diagClearBtn.disabled = empty;

    const filtered = getFilteredDiagEvents();
    diagEventLogEl.replaceChildren();
    if (!filtered.length) {
      const div = document.createElement("div");
      div.className = "empty-notice";
      div.textContent = total === 0
        ? "No captured events yet. Choose a target domain and click Start Capture."
        : "No events match the current filter.";
      diagEventLogEl.appendChild(div);
      return;
    }

    // Show newest first (cap DOM render to latest 300 for responsiveness; export includes all)
    const slice = filtered.slice(-300).reverse();
    const frag = document.createDocumentFragment();
    for (const ev of slice) {
      const row = document.createElement("div");
      row.className = "diag-row"
        + (ev.outcome === "http-error" ? " is-error" : ev.outcome === "failed" ? " is-blocked" : "");

      const head = document.createElement("div");
      head.className = "diag-row-head";

      const timeSpan = document.createElement("span");
      timeSpan.className = "pill";
      timeSpan.textContent = ev.timestamp ? new Date(ev.timestamp).toLocaleTimeString() : "";

      const methodSpan = document.createElement("span");
      methodSpan.className = "pill pill-method";
      methodSpan.textContent = ev.method || "GET";

      const statusSpan = document.createElement("span");
      if (ev.outcome === "http-error") {
        statusSpan.className = "pill pill-err";
        statusSpan.textContent = `HTTP ${ev.statusCode}`;
      } else if (ev.outcome === "failed") {
        statusSpan.className = "pill pill-warn";
        statusSpan.textContent = (ev.error || "FAILED").replace(/^net::/, "");
      } else {
        statusSpan.className = "pill pill-ok";
        statusSpan.textContent = ev.statusCode ? `${ev.statusCode}` : "OK";
      }

      const classSpan = document.createElement("span");
      classSpan.className = "pill";
      classSpan.textContent = ev.classification || "other";

      head.append(timeSpan, methodSpan, statusSpan, classSpan);

      const urlDiv = document.createElement("div");
      urlDiv.className = "diag-url";
      urlDiv.textContent = ev.url || "";

      row.append(head, urlDiv);

      const reqCt = ev.requestHeaders && ev.requestHeaders["content-type"];
      const resCt = ev.responseHeaders && ev.responseHeaders["content-type"];
      if (reqCt || resCt) {
        const hdrDiv = document.createElement("div");
        hdrDiv.className = "diag-headers";
        const parts = [];
        if (reqCt) parts.push(`req: ${reqCt}`);
        if (resCt) parts.push(`res: ${resCt}`);
        hdrDiv.textContent = parts.join("  |  ");
        row.appendChild(hdrDiv);
      }

      frag.appendChild(row);
    }
    diagEventLogEl.appendChild(frag);
  }

  async function refreshDiagnostics() {
    try {
      const res = await chrome.runtime.sendMessage({ action: "getSiteDiagnostics", includeLog: true });
      if (!res || !res.success) return;
      diagState = {
        enabled: res.enabled === true,
        targetDomain: res.targetDomain || "peacocktv.com",
        events: Array.isArray(res.log) ? res.log : []
      };
      renderDiagnostics();
    } catch (err) {
      console.warn("xPrivacyGuard: Could not load site diagnostics:", err);
    }
  }

  function buildDiagnosticsReport() {
    return {
      product: "xPrivacyGuard Desktop",
      diagnostic: "Site & stream request capture",
      targetDomain: diagState.targetDomain,
      exportedAt: new Date().toISOString(),
      eventCount: diagState.events.length,
      events: diagState.events
    };
  }

  function buildProblemsSummary() {
    const important = diagState.events.filter(
      (ev) => ev.outcome === "http-error" || ev.outcome === "failed" || ev.classification === "concurrency" || ev.classification === "drm"
    );
    const list = important.length ? important : diagState.events;
    const lines = [
      `xPrivacyGuard Site Diagnostics (${diagState.targetDomain}) · ${new Date().toISOString()}`,
      `Total events: ${diagState.events.length} · Highlighted: ${list.length}`,
      ""
    ];
    for (const ev of list) {
      const status = ev.outcome === "http-error"
        ? `HTTP ${ev.statusCode}`
        : ev.outcome === "failed"
          ? (ev.error || "FAILED")
          : `HTTP ${ev.statusCode || 200}`;
      const reqCt = ev.requestHeaders && ev.requestHeaders["content-type"] ? ` [req:${ev.requestHeaders["content-type"]}]` : "";
      const resCt = ev.responseHeaders && ev.responseHeaders["content-type"] ? ` [res:${ev.responseHeaders["content-type"]}]` : "";
      lines.push(`${ev.timestamp} | ${ev.method || "GET"} | ${status} | ${ev.classification}${reqCt}${resCt} | ${ev.url}`);
    }
    return lines.join("\n");
  }

  if (diagToggleBtn) {
    diagToggleBtn.addEventListener("click", async () => {
      try {
        const targetDomain = (diagDomainInput && diagDomainInput.value.trim()) || "peacocktv.com";
        const res = await chrome.runtime.sendMessage({
          action: "setSiteDiagnostics",
          enabled: !diagState.enabled,
          targetDomain
        });
        if (!res || !res.success) throw new Error((res && res.error) || "Could not toggle capture.");
        await refreshDiagnostics();
        showSavedBanner(res.enabled ? `Capture started for ${res.targetDomain}` : "Capture stopped.");
      } catch (err) {
        showError(err);
      }
    });
  }

  diagPresetButtons.forEach((btn) => {
    btn.addEventListener("click", async () => {
      const domain = btn.dataset.domain || "peacocktv.com";
      if (diagDomainInput) diagDomainInput.value = domain;
      updateDiagPresetHighlight(domain);
      try {
        await chrome.runtime.sendMessage({
          action: "setSiteDiagnostics",
          enabled: diagState.enabled,
          targetDomain: domain
        });
        await refreshDiagnostics();
      } catch (err) {
        showError(err);
      }
    });
  });

  if (diagFilterType) diagFilterType.addEventListener("change", renderDiagnostics);
  if (diagSearchInput) diagSearchInput.addEventListener("input", renderDiagnostics);

  if (diagCopySummaryBtn) {
    diagCopySummaryBtn.addEventListener("click", async () => {
      await copyTextToClipboard(buildProblemsSummary());
      showSavedBanner("Problems summary copied to clipboard!");
    });
  }

  if (diagCopyJsonBtn) {
    diagCopyJsonBtn.addEventListener("click", async () => {
      await copyTextToClipboard(JSON.stringify(buildDiagnosticsReport(), null, 2));
      showSavedBanner("Diagnostics JSON copied to clipboard!");
    });
  }

  if (diagExportJsonBtn) {
    diagExportJsonBtn.addEventListener("click", () => {
      const blob = new Blob([JSON.stringify(buildDiagnosticsReport(), null, 2)], { type: "application/json" });
      const url = URL.createObjectURL(blob);
      const link = document.createElement("a");
      link.href = url;
      const safeHost = (diagState.targetDomain === "*" ? "all-sites" : diagState.targetDomain).replace(/[^a-z0-9.-]/gi, "_");
      link.download = `xPrivacyGuard-diagnostics-${safeHost}-${new Date().toISOString().replace(/[:.]/g, "-")}.json`;
      document.body.appendChild(link);
      link.click();
      link.remove();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    });
  }

  if (diagClearBtn) {
    diagClearBtn.addEventListener("click", async () => {
      const res = await chrome.runtime.sendMessage({ action: "clearSiteDiagnostics" });
      if (!res || !res.success) {
        showError("Could not clear diagnostics log.");
        return;
      }
      await refreshDiagnostics();
      showSavedBanner("Diagnostics log cleared.");
    });
  }

  if (chrome.storage && chrome.storage.onChanged) {
    chrome.storage.onChanged.addListener((changes, namespace) => {
      if (namespace === "local" && (changes.siteDiagnosticsLog || changes.siteDiagnosticsEnabled || changes.siteDiagnosticsDomain)) {
        if (!diagLiveUpdateCheckbox || diagLiveUpdateCheckbox.checked) {
          refreshDiagnostics();
        }
      }
    });
  }

  // Element Hider Manager
  const ehDomainSelect = document.getElementById("eh-domain-select");
  const ehCustomDomainInput = document.getElementById("eh-custom-domain-input");
  const ehSelectorInput = document.getElementById("eh-selector-input");
  const ehSaveRuleBtn = document.getElementById("eh-save-rule-btn");
  const ehCancelEditBtn = document.getElementById("eh-cancel-edit-btn");
  const ehEditorModeLabel = document.getElementById("eh-editor-mode-label");
  const ehRulesContainer = document.getElementById("eh-rules-container");
  const ehExportBtn = document.getElementById("eh-export-btn");
  const ehImportBtn = document.getElementById("eh-import-btn");
  const ehImportFile = document.getElementById("eh-import-file");
  const ehTabBadge = document.getElementById("eh-tab-badge");

  let ehHiddenElements = {};
  let ehEditingDomain = null;
  let ehEditingIndex = null;

  function resetEhEditorState(clearText = true) {
    ehEditingDomain = null;
    ehEditingIndex = null;
    if (ehEditorModeLabel) ehEditorModeLabel.textContent = "Element Hider — CSS Code Editor";
    if (ehSaveRuleBtn) ehSaveRuleBtn.textContent = "Save to List";
    if (ehCancelEditBtn) ehCancelEditBtn.style.display = "none";
    if (clearText && ehSelectorInput) ehSelectorInput.value = "";
  }

  function updateEhBadge() {
    if (!ehTabBadge) return;
    let total = 0;
    for (const rules of Object.values(ehHiddenElements || {})) {
      if (Array.isArray(rules)) total += rules.length;
    }
    ehTabBadge.hidden = total === 0;
    ehTabBadge.textContent = String(total);
  }

  async function populateEhDomainDropdown() {
    if (!ehDomainSelect) return;
    const prevValue = ehDomainSelect.value;
    const domains = new Set(Object.keys(ehHiddenElements || {}));
    try {
      const tabs = await chrome.tabs.query({});
      for (const tab of tabs || []) {
        if (tab.url && (tab.url.startsWith("http://") || tab.url.startsWith("https://"))) {
          try {
            domains.add(new URL(tab.url).hostname.toLowerCase());
          } catch (_) {}
        }
      }
    } catch (_) {}

    ehDomainSelect.replaceChildren();
    if (domains.size === 0) {
      const opt = document.createElement("option");
      opt.value = "__custom__";
      opt.textContent = "Type Custom Domain…";
      ehDomainSelect.appendChild(opt);
      if (ehCustomDomainInput) ehCustomDomainInput.style.display = "block";
    } else {
      const sorted = Array.from(domains).sort();
      for (const domain of sorted) {
        const opt = document.createElement("option");
        opt.value = domain;
        opt.textContent = domain;
        ehDomainSelect.appendChild(opt);
      }
      const customOpt = document.createElement("option");
      customOpt.value = "__custom__";
      customOpt.textContent = "-- Type Custom Domain --";
      ehDomainSelect.appendChild(customOpt);
      if (prevValue && (sorted.includes(prevValue) || prevValue === "__custom__")) {
        ehDomainSelect.value = prevValue;
      }
      if (ehCustomDomainInput) {
        ehCustomDomainInput.style.display = ehDomainSelect.value === "__custom__" ? "block" : "none";
      }
    }
  }

  function renderEhRules() {
    updateEhBadge();
    if (!ehRulesContainer) return;
    const domains = Object.keys(ehHiddenElements || {}).sort();
    ehRulesContainer.replaceChildren();

    if (!domains.length) {
      const empty = document.createElement("div");
      empty.className = "empty-notice";
      empty.textContent = "No saved hidden element rules yet.";
      ehRulesContainer.appendChild(empty);
      return;
    }

    for (const domain of domains) {
      const rules = Array.isArray(ehHiddenElements[domain]) ? ehHiddenElements[domain] : [];
      if (!rules.length) continue;

      const group = document.createElement("div");
      group.className = "eh-domain-group";

      const header = document.createElement("div");
      header.className = "eh-domain-header";

      const title = document.createElement("span");
      title.className = "eh-domain-title";
      title.textContent = `${domain} (${rules.length})`;

      const clearBtn = document.createElement("button");
      clearBtn.type = "button";
      clearBtn.className = "btn btn-danger";
      clearBtn.style.padding = "4px 10px";
      clearBtn.style.fontSize = "11.5px";
      clearBtn.textContent = "Clear All";
      clearBtn.addEventListener("click", async () => {
        if (ehEditingDomain === domain) resetEhEditorState();
        const updated = { ...ehHiddenElements };
        delete updated[domain];
        await saveEhRules(updated, `Cleared hidden elements for ${domain}.`);
      });

      header.append(title, clearBtn);
      group.appendChild(header);

      const ul = document.createElement("ul");
      ul.className = "eh-rule-list";

      rules.forEach((rule, index) => {
        const li = document.createElement("li");
        li.className = "eh-rule-item";

        const code = document.createElement("pre");
        code.className = "eh-rule-code";
        code.textContent = rule;

        const actions = document.createElement("div");
        actions.className = "eh-rule-actions";

        const editBtn = document.createElement("button");
        editBtn.type = "button";
        editBtn.className = "compact-btn";
        editBtn.textContent = "Edit";
        editBtn.addEventListener("click", () => {
          if (ehDomainSelect) {
            ehDomainSelect.value = domain;
            if (ehCustomDomainInput) ehCustomDomainInput.style.display = "none";
          }
          if (ehSelectorInput) ehSelectorInput.value = rule;
          ehEditingDomain = domain;
          ehEditingIndex = index;
          if (ehEditorModeLabel) ehEditorModeLabel.textContent = `Editing Rule for: ${domain}`;
          if (ehSaveRuleBtn) ehSaveRuleBtn.textContent = "Update Rule";
          if (ehCancelEditBtn) ehCancelEditBtn.style.display = "inline-block";
          if (ehSelectorInput) ehSelectorInput.focus();
          window.scrollTo({ top: 0, behavior: "smooth" });
        });

        const delBtn = document.createElement("button");
        delBtn.type = "button";
        delBtn.className = "btn btn-danger";
        delBtn.style.padding = "5px 10px";
        delBtn.style.fontSize = "11.5px";
        delBtn.textContent = "Delete";
        delBtn.addEventListener("click", async () => {
          if (ehEditingDomain === domain && ehEditingIndex === index) {
            resetEhEditorState();
          }
          const updated = { ...ehHiddenElements };
          const nextRules = [...rules];
          nextRules.splice(index, 1);
          if (nextRules.length === 0) {
            delete updated[domain];
          } else {
            updated[domain] = nextRules;
          }
          await saveEhRules(updated, "Rule deleted.");
        });

        actions.append(editBtn, delBtn);
        li.append(code, actions);
        ul.appendChild(li);
      });

      group.appendChild(ul);
      ehRulesContainer.appendChild(group);
    }
  }

  async function saveEhRules(nextMap, bannerMsg = "Element Hider rules saved!") {
    try {
      ehHiddenElements = normalizeHiddenElementsMap(nextMap);
      await chrome.storage.local.set({ hiddenElements: ehHiddenElements });
      renderEhRules();
      await populateEhDomainDropdown();
      showSavedBanner(bannerMsg);
    } catch (err) {
      showError(err);
    }
  }

  async function refreshElementHider() {
    try {
      const data = await chrome.storage.local.get(["hiddenElements"]);
      ehHiddenElements = normalizeHiddenElementsMap(data && data.hiddenElements);
      renderEhRules();
      await populateEhDomainDropdown();
    } catch (err) {
      console.warn("xPrivacyGuard: Could not load Element Hider rules:", err);
    }
  }

  if (ehDomainSelect) {
    ehDomainSelect.addEventListener("change", () => {
      if (!ehCustomDomainInput) return;
      if (ehDomainSelect.value === "__custom__") {
        ehCustomDomainInput.style.display = "block";
        ehCustomDomainInput.focus();
      } else {
        ehCustomDomainInput.style.display = "none";
      }
    });
  }

  if (ehCancelEditBtn) {
    ehCancelEditBtn.addEventListener("click", () => resetEhEditorState());
  }

  if (ehSaveRuleBtn) {
    ehSaveRuleBtn.addEventListener("click", async () => {
      let targetDomain = ehDomainSelect ? ehDomainSelect.value : "";
      if (targetDomain === "__custom__") {
        targetDomain = cleanDomain(ehCustomDomainInput ? ehCustomDomainInput.value : "");
      } else {
        targetDomain = cleanDomain(targetDomain);
      }
      const cssRule = ehSelectorInput ? ehSelectorInput.value.trim() : "";

      if (!targetDomain) {
        showError("Please select or enter a valid domain.");
        return;
      }
      if (!cssRule) {
        showError("Please enter CSS code in the editor box.");
        return;
      }

      const updated = {};
      for (const [dom, list] of Object.entries(ehHiddenElements)) {
        updated[dom] = [...list];
      }
      if (ehEditingDomain && ehEditingIndex !== null && updated[ehEditingDomain]) {
        updated[ehEditingDomain].splice(ehEditingIndex, 1);
        if (updated[ehEditingDomain].length === 0) delete updated[ehEditingDomain];
      }
      if (!updated[targetDomain]) updated[targetDomain] = [];
      if (!updated[targetDomain].includes(cssRule)) {
        updated[targetDomain].push(cssRule);
      }

      resetEhEditorState();
      if (ehCustomDomainInput) ehCustomDomainInput.value = "";
      await saveEhRules(updated, `Saved rule for ${targetDomain}.`);
    });
  }

  if (ehSelectorInput) {
    ehSelectorInput.addEventListener("keydown", function (e) {
      if (e.key === "Tab") {
        e.preventDefault();
        const start = this.selectionStart;
        const end = this.selectionEnd;
        this.value = this.value.substring(0, start) + "    " + this.value.substring(end);
        this.selectionStart = this.selectionEnd = start + 4;
      }
    });
  }

  if (ehExportBtn) {
    ehExportBtn.addEventListener("click", () => {
      const jsonStr = JSON.stringify(ehHiddenElements || {}, null, 2);
      const blob = new Blob([jsonStr], { type: "application/json;charset=utf-8" });
      const url = URL.createObjectURL(blob);
      const a = document.createElement("a");
      a.href = url;
      a.download = "element-hider-backup.json";
      document.body.appendChild(a);
      a.click();
      a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
      showSavedBanner("Element Hider rules exported!");
    });
  }

  if (ehImportBtn && ehImportFile) {
    ehImportBtn.addEventListener("click", () => ehImportFile.click());
    ehImportFile.addEventListener("change", async (event) => {
      const file = event.target.files && event.target.files[0];
      if (!file) return;
      try {
        const text = await file.text();
        const parsed = JSON.parse(text);
        const rawMap = (parsed && parsed.settings && parsed.settings.hiddenElements)
          ? parsed.settings.hiddenElements
          : (parsed && parsed.hiddenElements && !Array.isArray(parsed.hiddenElements))
            ? parsed.hiddenElements
            : parsed;
        const normalized = normalizeHiddenElementsMap(rawMap);
        if (Object.keys(normalized).length === 0) {
          throw new Error("No valid Element Hider rules found in JSON file.");
        }
        await saveEhRules(normalized, `Imported Element Hider rules for ${Object.keys(normalized).length} domains!`);
      } catch (err) {
        showError(err);
      } finally {
        ehImportFile.value = "";
      }
    });
  }

  if (chrome.storage && chrome.storage.onChanged) {
    chrome.storage.onChanged.addListener((changes, namespace) => {
      if (namespace === "local" && changes.hiddenElements) {
        ehHiddenElements = normalizeHiddenElementsMap(changes.hiddenElements.newValue);
        renderEhRules();
        populateEhDomainDropdown();
      }
    });
  }

  loadSettings().then(() => Promise.all([refreshDiagnostics(), refreshElementHider()])).catch((error) => {
    console.error("xPrivacyGuard: Could not load settings:", error);
    showError(error);
  });
});
}


function cleanDomain(input) {
  if (!input) return "";
  let str = input.trim().toLowerCase();
  str = str.replace(/^(https?:\/\/)?(www\.)?/, "");
  str = str.split("/")[0].split("?")[0].split("#")[0].split(":")[0];
  return str;
}

function normalizeCookieWhitelistDomain(input) {
  if (typeof input !== "string") return null;
  let domain = input.trim().toLowerCase();
  if (!domain) return null;
  domain = domain.replace(/^https?:\/\//, "");
  domain = domain.replace(/^\*\./, "");
  domain = domain.replace(/^\./, "");
  domain = domain.split("/")[0].split("?")[0].split("#")[0].split(":")[0];
  domain = domain.replace(/^www\./, "");
  domain = domain.replace(/\.$/, "");
  if (!domain || !/^[a-z0-9.-]+$/.test(domain)) return null;
  return "*." + domain;
}

function optimizeCookieWhitelist(list) {
  if (!Array.isArray(list)) return [];
  const unique = Array.from(new Set(list.map(normalizeCookieWhitelistDomain).filter(Boolean)));
  unique.sort((a, b) => a.length - b.length);
  const optimized = [];
  for (const item of unique) {
    const base = item.slice(2);
    const redundant = optimized.some((existing) => {
      const eb = existing.slice(2);
      return base === eb || base.endsWith("." + eb);
    });
    if (!redundant) optimized.push(item);
  }
  return optimized.sort();
}

function normalizeHiddenElementsMap(raw) {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) return {};
  const out = {};
  for (const [domainKey, rules] of Object.entries(raw)) {
    const domain = cleanDomain(domainKey);
    if (!domain || !Array.isArray(rules)) continue;
    const cleanedRules = Array.from(new Set(
      rules
        .filter((r) => typeof r === "string")
        .map((r) => r.trim())
        .filter(Boolean)
    ));
    if (cleanedRules.length > 0) {
      out[domain] = cleanedRules;
    }
  }
  return out;
}

function isStandaloneElementHiderBackup(obj) {
  if (!obj || typeof obj !== "object" || Array.isArray(obj)) return false;
  const knownKeys = new Set([
    "version", "exportedAt", "settings", "mode", "enableGPC",
    "excludedDomains", "mutedSites", "allowCopyPasteDomains",
    "filterDisabledDomains", "filterLists", "customFilterRules",
    "filterUpdateHours", "disableFilterStats", "filterDebug",
    "cookieManager", "HiddenElements", "whitelist", "isSetup",
    "deleteOnTabClose", "deleteOnChromeClose", "hiddenElements"
  ]);
  const entries = Object.entries(obj);
  if (entries.length === 0) return false;
  return entries.every(([k, v]) => (
    !knownKeys.has(k) &&
    k.includes(".") &&
    Array.isArray(v) &&
    v.every((item) => typeof item === "string")
  ));
}

function buildSettingsExportPayload(data, fallback = {}) {
  const fbCookie = fallback.cookieManager || {};
  return {
    version: 1,
    exportedAt: new Date().toISOString(),
    settings: {
      mode: data.mode === "cautious" || data.mode === "extreme" ? "cautious" : (data.mode || fallback.mode || "daily"),
      enableGPC: data.enableGPC !== undefined ? data.enableGPC !== false : (fallback.enableGPC !== false),
      excludedDomains: Array.isArray(data.excludedDomains) ? data.excludedDomains : (fallback.excludedDomains || []),
      mutedSites: Array.isArray(data.mutedSites) ? data.mutedSites : (fallback.mutedSites || []),
      allowCopyPasteDomains: Array.isArray(data.allowCopyPasteDomains) ? data.allowCopyPasteDomains : (fallback.allowCopyPasteDomains || []),
      filterDisabledDomains: Array.isArray(data.filterDisabledDomains) ? data.filterDisabledDomains : (fallback.filterDisabledDomains || []),
      filterLists: Array.isArray(data.filterLists) ? data.filterLists : (fallback.filterLists || []),
      customFilterRules: Array.isArray(data.customFilterRules) ? data.customFilterRules : (fallback.customFilterRules || []),
      filterUpdateHours: Number(data.filterUpdateHours) || Number(fallback.filterUpdateHours) || 24,
      disableFilterStats: data.disableFilterStats === true || fallback.disableFilterStats === true,
      filterDebug: data.filterDebug === true || fallback.filterDebug === true,
      hiddenElements: normalizeHiddenElementsMap(data.hiddenElements !== undefined ? data.hiddenElements : fallback.hiddenElements),
      cookieManager: {
        setup: data.cookieManagerSetup !== undefined ? data.cookieManagerSetup === true : (fbCookie.setup === true),
        deleteOnTabClose: data.cookieDeleteOnTabClose !== undefined ? data.cookieDeleteOnTabClose === true : (fbCookie.deleteOnTabClose === true),
        deleteOnChromeClose: data.cookieDeleteOnChromeClose !== undefined ? data.cookieDeleteOnChromeClose === true : (fbCookie.deleteOnChromeClose === true),
        whitelist: Array.isArray(data.cookieWhitelist) ? optimizeCookieWhitelist(data.cookieWhitelist) : optimizeCookieWhitelist(fbCookie.whitelist || [])
      }
    }
  };
}

function parseAndValidateImportSettings(parsed) {
  if (!parsed || typeof parsed !== "object") {
    throw new Error("Invalid settings file format.");
  }

  // Legacy standalone Cookie-Manager export: JSON array of domain strings ["\*.example.com", ...]
  if (Array.isArray(parsed)) {
    const whitelist = optimizeCookieWhitelist(parsed);
    if (!whitelist.length) {
      throw new Error("No valid domains found in Cookie Manager backup.");
    }
    return {
      cookieWhitelist: whitelist,
      cookieManagerSetup: true
    };
  }

  // Legacy standalone Element-Hider export: { "example.com": [".ad { display: none !important; }"] }
  if (isStandaloneElementHiderBackup(parsed)) {
    const hiddenElements = normalizeHiddenElementsMap(parsed);
    if (Object.keys(hiddenElements).length === 0) {
      throw new Error("No valid rules found in Element Hider backup.");
    }
    return { hiddenElements };
  }

  const settings = (parsed.settings && typeof parsed.settings === "object") ? parsed.settings : parsed;
  const toSet = {};
  if (settings.mode === "daily" || settings.mode === "cautious" || settings.mode === "extreme") {
    toSet.mode = settings.mode === "extreme" ? "cautious" : settings.mode;
  }
  if (typeof settings.enableGPC === "boolean") {
    toSet.enableGPC = settings.enableGPC;
  }
  if (Array.isArray(settings.excludedDomains)) {
    toSet.excludedDomains = Array.from(new Set(settings.excludedDomains.map(cleanDomain).filter(Boolean)));
  }
  if (Array.isArray(settings.mutedSites)) {
    toSet.mutedSites = Array.from(new Set(settings.mutedSites.map(cleanDomain).filter(Boolean)));
  }
  if (Array.isArray(settings.allowCopyPasteDomains)) {
    toSet.allowCopyPasteDomains = Array.from(new Set(settings.allowCopyPasteDomains.map(cleanDomain).filter(Boolean)));
  }
  if (Array.isArray(settings.filterDisabledDomains)) {
    toSet.filterDisabledDomains = Array.from(new Set(settings.filterDisabledDomains.map(cleanDomain).filter(Boolean)));
  }
  if (Array.isArray(settings.filterLists)) {
    toSet.filterLists = settings.filterLists.filter((l) => l && typeof l === "object" && l.name && l.url);
  }
  if (Array.isArray(settings.customFilterRules)) {
    toSet.customFilterRules = settings.customFilterRules.filter((r) => r && typeof r === "object" && typeof r.rule === "string");
  }
  if (settings.filterUpdateHours !== undefined) {
    const h = Number(settings.filterUpdateHours);
    if ([12, 24, 48, 168].includes(h)) {
      toSet.filterUpdateHours = h;
    }
  }
  if (typeof settings.disableFilterStats === "boolean") {
    toSet.disableFilterStats = settings.disableFilterStats;
  }
  if (typeof settings.filterDebug === "boolean") {
    toSet.filterDebug = settings.filterDebug;
  }
  if (settings.hiddenElements && typeof settings.hiddenElements === "object" && !Array.isArray(settings.hiddenElements)) {
    toSet.hiddenElements = normalizeHiddenElementsMap(settings.hiddenElements);
  }

  // Unified Cookie Manager section
  if (settings.cookieManager && typeof settings.cookieManager === "object") {
    const cm = settings.cookieManager;
    if (typeof cm.setup === "boolean") toSet.cookieManagerSetup = cm.setup;
    if (typeof cm.deleteOnTabClose === "boolean") toSet.cookieDeleteOnTabClose = cm.deleteOnTabClose;
    if (typeof cm.deleteOnChromeClose === "boolean") toSet.cookieDeleteOnChromeClose = cm.deleteOnChromeClose;
    if (Array.isArray(cm.whitelist)) {
      toSet.cookieWhitelist = optimizeCookieWhitelist(cm.whitelist);
    }
  } else {
    // Legacy Cookie-Manager object format ({ HiddenElements: [...], whitelist: [...], deleteOnTabClose, deleteOnChromeClose, isSetup })
    const legacyList = Array.isArray(settings.HiddenElements)
      ? settings.HiddenElements
      : (Array.isArray(settings.whitelist) ? settings.whitelist : null);
    if (legacyList) {
      toSet.cookieWhitelist = optimizeCookieWhitelist(legacyList);
      toSet.cookieManagerSetup = settings.isSetup !== undefined ? settings.isSetup === true : true;
    }
    if (typeof settings.deleteOnTabClose === "boolean") {
      toSet.cookieDeleteOnTabClose = settings.deleteOnTabClose;
    }
    if (typeof settings.deleteOnChromeClose === "boolean") {
      toSet.cookieDeleteOnChromeClose = settings.deleteOnChromeClose;
    }
  }

  if (Object.keys(toSet).length === 0) {
    throw new Error("No recognizable settings found in the imported file.");
  }
  return toSet;
}

if (typeof module !== "undefined" && module.exports) {
  module.exports = {
    cleanDomain,
    buildSettingsExportPayload,
    parseAndValidateImportSettings
  };
}