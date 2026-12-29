(() => {
  const I18N = window.TMN_I18N;
  const pending = new Map();
  let reqSeq = 1;
  let appState = null;
  let activeTab = "apps";
  let currentLang = "zh-CN";
  let currentTheme = "light";

  let pickerScope = "running";
  let discoveredApps = [];
  let selectedPaths = new Map();
  let authHelloPromptedOnce = false;

  const $ = (id) => document.getElementById(id);
  const tr = (key, vars) => I18N.t(currentLang, key, vars);

  function postRaw(payload) {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage(payload);
    }
  }

  function invoke(action, params = {}) {
    return new Promise((resolve) => {
      const requestId = `req_${reqSeq++}`;
      pending.set(requestId, resolve);
      postRaw({ action, requestId, ...params });
    });
  }

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener("message", (event) => {
      const msg = event.data;
      if (!msg) return;

      if (msg.type === "response" && msg.requestId && pending.has(msg.requestId)) {
        const resolve = pending.get(msg.requestId);
        pending.delete(msg.requestId);
        resolve(msg.data);
        return;
      }

      if (msg.type === "state" && msg.data) {
        applyState(msg.data);
      }
    });
  }

  // Build theme swatch buttons once
  function initThemeGrid() {
    const grid = $("themeGrid");
    grid.innerHTML = "";

    for (const theme of I18N.THEMES) {
      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = "theme-chip";
      btn.dataset.themeId = theme.id;

      const swatchWrap = document.createElement("span");
      swatchWrap.className = "theme-swatches";
      for (const hex of theme.swatches) {
        const dot = document.createElement("span");
        dot.className = "theme-dot";
        dot.style.backgroundColor = hex;
        swatchWrap.appendChild(dot);
      }

      const name = document.createElement("span");
      name.className = "theme-chip-name";
      name.textContent = theme.label;

      btn.appendChild(swatchWrap);
      btn.appendChild(name);

      btn.addEventListener("click", async () => {
        if (currentTheme === theme.id) return;
        currentTheme = I18N.applyTheme(theme.id);
        updateThemeSelection();
        const res = await invoke("updateSettings", { theme: theme.id });
        if (res?.ok) applyState(res);
      });

      grid.appendChild(btn);
    }
  }

  function updateThemeSelection() {
    document.querySelectorAll(".theme-chip").forEach((btn) => {
      btn.classList.toggle("active", btn.dataset.themeId === currentTheme);
    });
  }

  // Window controls (titlebar dragging & double-click maximize are handled natively via WebView2 app-region: drag)
  $("btnWinMin").addEventListener("click", () => postRaw({ action: "windowMinimize" }));
  $("btnWinMax").addEventListener("click", () => postRaw({ action: "windowMaximizeToggle" }));
  $("btnWinClose").addEventListener("click", () => postRaw({ action: "windowClose" }));

  // Tabs
  document.querySelectorAll(".nav-tab").forEach((btn) => {
    btn.addEventListener("click", () => {
      activeTab = btn.dataset.tab;
      renderTabs();
    });
  });

  function renderTabs() {
    document.querySelectorAll(".nav-tab").forEach((btn) => {
      btn.classList.toggle("active", btn.dataset.tab === activeTab);
    });
    $("tabApps").classList.toggle("hidden", activeTab !== "apps");
    $("tabSettings").classList.toggle("hidden", activeTab !== "settings");
    $("settingsError").textContent = "";
  }

  function applyState(state) {
    appState = state;
    if (state.theme) {
      currentTheme = I18N.applyTheme(state.theme);
    }
    if (state.language) {
      currentLang = I18N.normalizeLang(state.language);
    }
    I18N.applyStaticTranslations(currentLang);

    $("setupLangSelect").value = currentLang;
    $("selectLanguage").value = currentLang;
    updateThemeSelection();

    const showSetup = !state.hasPassword;
    const showAuth = state.hasPassword && state.requiresAuth;
    const showWorkspace = state.hasPassword && !state.requiresAuth;

    $("setupView").classList.toggle("hidden", !showSetup);
    $("authView").classList.toggle("hidden", !showAuth);
    $("workspaceView").classList.toggle("hidden", !showWorkspace);
    $("mainNav").classList.toggle("hidden", !showWorkspace);

    if (showSetup) {
      $("setupHelloRow").classList.toggle("hidden", !state.windowsHello?.available);
      setTimeout(() => $("setupPassword").focus(), 40);
      return;
    }

    if (showAuth) {
      const helloEnabled = Boolean(state.windowsHello?.enabled);
      $("btnAuthHello").classList.toggle("hidden", !helloEnabled);
      const phone = state.phoneUnlock || {};
      $("btnAuthPhone").classList.toggle("hidden", !(phone.enabled && phone.available));
      $("authPassword").value = "";
      $("authError").textContent = "";
      setTimeout(() => $("authPassword").focus(), 40);

      if (helloEnabled && state.windowsHello?.autoPrompt && !authHelloPromptedOnce) {
        authHelloPromptedOnce = true;
        triggerSelfHello();
      }
      return;
    }

    authHelloPromptedOnce = false;
    renderTabs();
    renderMainStats(state);
    renderLockedApps(state);
    renderSettings(state);
    updatePickerCount();
  }

  function renderMainStats(state) {
    const enabledCount = state.stats?.enabled ?? 0;
    const unlockedCount = state.stats?.unlocked ?? 0;
    const active = Boolean(state.protectionEnabled);

    $("metricEnabledCount").textContent = String(enabledCount);
    $("metricLabel").textContent = enabledCount === 1
      ? tr("apps.metricLabelSingle")
      : tr("apps.metricLabel");
    $("toggleProtection").checked = active;

    const badge = $("protectionBadge");
    badge.className = `badge ${active ? "badge-ok" : "badge-warn"}`;
    $("protectionBadgeText").textContent = active ? tr("apps.statusActive") : tr("apps.statusPaused");

    const unlockedBadge = $("unlockedCountBadge");
    if (unlockedCount > 0 && active) {
      unlockedBadge.textContent = tr("apps.unlockedCount", { n: unlockedCount });
      unlockedBadge.classList.remove("hidden");
    } else {
      unlockedBadge.classList.add("hidden");
    }

    $("btnRelockAll").disabled = unlockedCount === 0;
  }

  function renderLockedApps(state) {
    const apps = state.lockedApps || [];
    const listEl = $("lockedAppsList");
    const emptyEl = $("emptyAppsState");

    if (apps.length === 0) {
      listEl.innerHTML = "";
      emptyEl.classList.remove("hidden");
      return;
    }

    emptyEl.classList.add("hidden");
    listEl.innerHTML = "";

    for (const app of apps) {
      const row = document.createElement("div");
      row.className = "app-row";

      if (app.iconDataUrl) {
        const img = document.createElement("img");
        img.className = "app-icon";
        img.src = app.iconDataUrl;
        img.alt = "";
        row.appendChild(img);
      } else {
        const fb = document.createElement("span");
        fb.className = "app-icon-fallback";
        fb.textContent = (app.name || "?").slice(0, 1).toUpperCase();
        row.appendChild(fb);
      }

      const nameEl = document.createElement("span");
      nameEl.className = "app-name";
      nameEl.textContent = app.name;
      nameEl.title = app.executablePath || app.processName;
      row.appendChild(nameEl);

      const procEl = document.createElement("span");
      procEl.className = "app-proc mono";
      procEl.textContent = app.processName ? `${app.processName}.exe` : "";
      row.appendChild(procEl);

      const stateCell = document.createElement("div");
      stateCell.className = "app-state-cell";

      const badge = document.createElement("span");
      if (!app.enabled || !state.protectionEnabled) {
        badge.className = "badge badge-neutral";
        badge.textContent = tr("apps.stateDisabled");
      } else if (app.unlocked) {
        badge.className = "badge badge-ok";
        badge.textContent = tr("apps.stateUnlocked");
      } else {
        badge.className = "badge badge-lock";
        badge.textContent = tr("apps.stateLocked");
      }
      stateCell.appendChild(badge);

      if (app.enabled && state.protectionEnabled && app.unlocked) {
        const lockBtn = document.createElement("button");
        lockBtn.type = "button";
        lockBtn.className = "btn btn-ghost btn-sm";
        lockBtn.textContent = tr("apps.lockOne");
        lockBtn.addEventListener("click", async () => {
          const next = await invoke("relockApp", { id: app.id });
          if (next?.ok) applyState(next);
        });
        stateCell.appendChild(lockBtn);
      }

      row.appendChild(stateCell);

      const swLabel = document.createElement("label");
      swLabel.className = "switch";
      const swInput = document.createElement("input");
      swInput.type = "checkbox";
      swInput.checked = Boolean(app.enabled);
      swInput.addEventListener("change", async () => {
        const next = await invoke("toggleApp", { id: app.id, enabled: swInput.checked });
        if (next?.ok) applyState(next);
      });
      const swTrack = document.createElement("span");
      swTrack.className = "switch-track";
      swLabel.appendChild(swInput);
      swLabel.appendChild(swTrack);
      row.appendChild(swLabel);

      const rmBtn = document.createElement("button");
      rmBtn.type = "button";
      rmBtn.className = "btn btn-danger-ghost";
      rmBtn.title = tr("apps.remove");
      rmBtn.setAttribute("aria-label", `${tr("apps.remove")} ${app.name}`);
      rmBtn.innerHTML = `<svg width="14" height="14" viewBox="0 0 16 16" fill="none"><path d="M4 4l8 8M12 4l-8 8" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/></svg>`;
      rmBtn.addEventListener("click", async () => {
        const next = await invoke("removeApp", { id: app.id });
        if (next?.ok) applyState(next);
      });
      row.appendChild(rmBtn);

      listEl.appendChild(row);
    }
  }

  function renderSettings(state) {
    const hello = state.windowsHello || {};
    const badge = $("helloStatusBadge");
    badge.textContent = hello.label || tr("settings.helloUnavailable");
    badge.className = `badge ${hello.available ? "badge-ok" : "badge-neutral"}`;

    const helloToggle = $("toggleWindowsHello");
    helloToggle.checked = Boolean(hello.enabled);
    helloToggle.disabled = !hello.available;

    $("rowAutoHello").classList.toggle("hidden", !hello.enabled);
    $("toggleAutoHello").checked = Boolean(hello.autoPrompt);

    const phone = state.phoneUnlock || {};
    const phoneBadge = $("phoneStatusBadge");
    phoneBadge.textContent = phone.label || "";
    phoneBadge.className = `badge ${phone.available ? "badge-ok" : "badge-neutral"}`;
    const phoneToggle = $("togglePhoneUnlock");
    phoneToggle.checked = Boolean(phone.enabled);
    // Can always be turned off, even when the service is gone.
    phoneToggle.disabled = !phone.available && !phone.enabled;

    $("toggleUnlockAllTogether").checked = state.settings?.unlockAllTogether !== false;
    $("selectRelockPolicy").value = state.settings?.relockPolicy || "on_close";
    $("toggleRelockSession").checked = Boolean(state.settings?.relockOnSessionLock);
    $("toggleStartup").checked = Boolean(state.settings?.startWithWindows);
    $("toggleProtectSelf").checked = Boolean(state.settings?.protectSelf);

    if (state.about) {
      $("aboutVersion").textContent = `${state.about.name} v${state.about.version}`;
      $("aboutDeveloper").textContent = state.about.developer;
      $("btnProjectUrl").textContent = state.about.repository;
    }
  }

  // First-run language switch
  $("setupLangSelect").addEventListener("change", async (e) => {
    currentLang = I18N.normalizeLang(e.target.value);
    I18N.applyStaticTranslations(currentLang);
    const res = await invoke("setLanguage", { language: currentLang });
    if (res?.ok) applyState(res);
  });

  // First-run setup submit
  $("setupForm").addEventListener("submit", async (e) => {
    e.preventDefault();
    const pwd = $("setupPassword").value;
    const confirm = $("setupConfirm").value;
    const errEl = $("setupError");
    errEl.textContent = "";

    if (pwd.length < 4) {
      errEl.textContent = tr("setup.errTooShort");
      return;
    }
    if (pwd !== confirm) {
      errEl.textContent = tr("setup.errMismatch");
      return;
    }

    const enableHello = !$("setupHelloRow").classList.contains("hidden") && $("setupHelloToggle").checked;
    const res = await invoke("setupPassword", { password: pwd, enableHello });
    if (res?.ok) {
      applyState(res);
    } else {
      errEl.textContent = res?.error || tr("setup.errFailed");
    }
  });

  // Self auth submit
  $("authForm").addEventListener("submit", async (e) => {
    e.preventDefault();
    const pwd = $("authPassword").value;
    $("authError").textContent = "";
    const res = await invoke("unlockSelfPassword", { password: pwd });
    if (res?.ok) {
      applyState(res);
    } else {
      $("authError").textContent = res?.error || tr("auth.errWrong");
      $("authPassword").select();
    }
  });

  async function triggerSelfHello() {
    $("authError").textContent = "";
    const res = await invoke("unlockSelfHello");
    if (res?.ok) {
      applyState(res);
    } else if (res?.code !== "canceled") {
      $("authError").textContent = res?.error || tr("auth.errFailed");
    }
  }

  $("btnAuthHello").addEventListener("click", triggerSelfHello);

  $("btnAuthPhone").addEventListener("click", async () => {
    $("authError").textContent = "";
    $("btnAuthPhone").disabled = true;
    const res = await invoke("unlockSelfPhone");
    $("btnAuthPhone").disabled = false;
    if (res?.ok) {
      applyState(res);
    } else {
      $("authError").textContent = res?.error || tr("auth.errFailed");
    }
  });

  // Main actions
  $("toggleProtection").addEventListener("change", async (e) => {
    const res = await invoke("setProtectionEnabled", { enabled: e.target.checked });
    if (res?.ok) applyState(res);
  });

  $("btnRelockAll").addEventListener("click", async () => {
    const res = await invoke("relockAll");
    if (res?.ok) applyState(res);
  });

  // Settings handlers
  $("selectLanguage").addEventListener("change", async (e) => {
    currentLang = I18N.normalizeLang(e.target.value);
    I18N.applyStaticTranslations(currentLang);
    if (appState) {
      renderMainStats(appState);
      renderLockedApps(appState);
      renderSettings(appState);
    }
    const res = await invoke("updateSettings", { language: currentLang });
    if (res?.ok) applyState(res);
  });

  $("toggleWindowsHello").addEventListener("change", async (e) => {
    $("settingsError").textContent = "";
    const want = e.target.checked;
    const res = await invoke("updateSettings", { windowsHelloEnabled: want });
    if (res?.ok) {
      applyState(res);
    } else {
      e.target.checked = !want;
      $("settingsError").textContent = res?.error || tr("settings.errAction");
    }
  });

  $("togglePhoneUnlock").addEventListener("change", async (e) => {
    $("settingsError").textContent = "";
    const want = e.target.checked;
    e.target.disabled = true;
    const res = await invoke("updateSettings", { phoneUnlockEnabled: want });
    e.target.disabled = false;
    if (res?.ok) {
      applyState(res);
    } else {
      e.target.checked = !want;
      $("settingsError").textContent = res?.error || tr("settings.errAction");
    }
  });

  $("toggleAutoHello").addEventListener("change", async (e) => {
    const res = await invoke("updateSettings", { autoPromptWindowsHello: e.target.checked });
    if (res?.ok) applyState(res);
  });

  $("toggleUnlockAllTogether").addEventListener("change", async (e) => {
    const res = await invoke("updateSettings", { unlockAllTogether: e.target.checked });
    if (res?.ok) applyState(res);
  });

  $("selectRelockPolicy").addEventListener("change", async (e) => {
    const res = await invoke("updateSettings", { relockPolicy: e.target.value });
    if (res?.ok) applyState(res);
  });

  $("toggleRelockSession").addEventListener("change", async (e) => {
    const res = await invoke("updateSettings", { relockOnSessionLock: e.target.checked });
    if (res?.ok) applyState(res);
  });

  $("toggleStartup").addEventListener("change", async (e) => {
    const res = await invoke("updateSettings", { startWithWindows: e.target.checked });
    if (res?.ok) applyState(res);
  });

  $("toggleProtectSelf").addEventListener("change", async (e) => {
    const res = await invoke("updateSettings", { protectSelf: e.target.checked });
    if (res?.ok) applyState(res);
  });

  $("btnProjectUrl").addEventListener("click", () => {
    invoke("openProjectUrl");
  });

  // Add Apps Modal
  function openAddModal() {
    selectedPaths.clear();
    $("pickerSearch").value = "";
    pickerScope = "running";
    updateScopeButtons();
    updatePickerCount();
    $("addModal").classList.remove("hidden");
    loadDiscoverableApps();
  }

  function closeAddModal() {
    $("addModal").classList.add("hidden");
  }

  function updateScopeButtons() {
    document.querySelectorAll(".seg-btn").forEach((btn) => {
      btn.classList.toggle("active", btn.dataset.scope === pickerScope);
    });
  }

  function updatePickerCount() {
    const count = selectedPaths.size;
    $("pickerSelectedCount").textContent = tr("picker.selectedCount", { n: count });
    $("btnConfirmAdd").disabled = count === 0;
  }

  async function loadDiscoverableApps() {
    const listEl = $("pickerList");
    listEl.innerHTML = `<div class="empty-state"><span>${tr("picker.loading")}</span></div>`;
    const res = await invoke("discoverApps", { scope: pickerScope });
    discoveredApps = res?.apps || [];
    renderPickerList();
  }

  function renderPickerList() {
    const query = ($("pickerSearch").value || "").trim().toLowerCase();
    const listEl = $("pickerList");

    const filtered = discoveredApps.filter((a) => {
      if (!query) return true;
      return (a.name || "").toLowerCase().includes(query)
        || (a.processName || "").toLowerCase().includes(query);
    });

    if (filtered.length === 0) {
      listEl.innerHTML = `<div class="empty-state"><span>${tr("picker.noMatch")}</span></div>`;
      return;
    }

    listEl.innerHTML = "";
    for (const app of filtered) {
      const key = (app.executablePath || app.processName).toLowerCase();
      const row = document.createElement("label");
      row.className = `picker-row${app.alreadyAdded ? " disabled" : ""}`;

      const cb = document.createElement("input");
      cb.type = "checkbox";
      cb.className = "picker-checkbox";
      cb.disabled = Boolean(app.alreadyAdded);
      cb.checked = Boolean(app.alreadyAdded) || selectedPaths.has(key);
      cb.addEventListener("change", () => {
        if (cb.checked) {
          selectedPaths.set(key, app);
        } else {
          selectedPaths.delete(key);
        }
        updatePickerCount();
      });
      row.appendChild(cb);

      if (app.iconDataUrl) {
        const img = document.createElement("img");
        img.className = "app-icon";
        img.src = app.iconDataUrl;
        img.alt = "";
        row.appendChild(img);
      } else {
        const fb = document.createElement("span");
        fb.className = "app-icon-fallback";
        fb.textContent = (app.name || "?").slice(0, 1).toUpperCase();
        row.appendChild(fb);
      }

      const nameEl = document.createElement("span");
      nameEl.className = "app-name";
      nameEl.textContent = app.name;
      row.appendChild(nameEl);

      const procEl = document.createElement("span");
      procEl.className = "app-proc mono";
      procEl.textContent = `${app.processName}.exe`;
      row.appendChild(procEl);

      const tag = document.createElement("span");
      if (app.alreadyAdded) {
        tag.className = "badge badge-neutral";
        tag.textContent = tr("picker.added");
      } else if (app.isRunning) {
        tag.className = "badge badge-ok";
        tag.textContent = tr("picker.isRunning");
      }
      row.appendChild(tag);

      listEl.appendChild(row);
    }
  }

  $("btnOpenAdd").addEventListener("click", openAddModal);
  $("btnEmptyAdd").addEventListener("click", openAddModal);
  $("btnCloseAddModal").addEventListener("click", closeAddModal);
  $("btnCancelAddModal").addEventListener("click", closeAddModal);

  document.querySelectorAll(".seg-btn").forEach((btn) => {
    btn.addEventListener("click", () => {
      if (pickerScope === btn.dataset.scope) return;
      pickerScope = btn.dataset.scope;
      updateScopeButtons();
      loadDiscoverableApps();
    });
  });

  $("pickerSearch").addEventListener("input", renderPickerList);

  $("btnBrowseExe").addEventListener("click", async () => {
    const res = await invoke("browseExecutable");
    if (res?.ok && !res.canceled && res.state) {
      applyState(res.state);
      closeAddModal();
    }
  });

  $("btnConfirmAdd").addEventListener("click", async () => {
    const apps = Array.from(selectedPaths.values()).map((a) => ({
      name: a.name,
      executablePath: a.executablePath,
      processName: a.processName
    }));
    const res = await invoke("addApps", { apps });
    if (res?.ok) {
      applyState(res);
      closeAddModal();
    }
  });

  // Change Password Modal
  function openPwdModal() {
    $("pwdCurrent").value = "";
    $("pwdNext").value = "";
    $("pwdConfirm").value = "";
    $("pwdError").textContent = "";
    $("pwdModal").classList.remove("hidden");
    setTimeout(() => $("pwdCurrent").focus(), 40);
  }

  function closePwdModal() {
    $("pwdModal").classList.add("hidden");
  }

  $("btnOpenChangePwd").addEventListener("click", openPwdModal);
  $("btnClosePwdModal").addEventListener("click", closePwdModal);
  $("btnCancelPwdModal").addEventListener("click", closePwdModal);

  $("pwdForm").addEventListener("submit", async (e) => {
    e.preventDefault();
    const currentPassword = $("pwdCurrent").value;
    const newPassword = $("pwdNext").value;
    const confirm = $("pwdConfirm").value;
    $("pwdError").textContent = "";

    if (newPassword.length < 4) {
      $("pwdError").textContent = tr("pwd.errTooShort");
      return;
    }
    if (newPassword !== confirm) {
      $("pwdError").textContent = tr("pwd.errMismatch");
      return;
    }

    const res = await invoke("changePassword", { currentPassword, newPassword });
    if (res?.ok) {
      closePwdModal();
    } else {
      $("pwdError").textContent = res?.error || tr("pwd.errFailed");
    }
  });

  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape") {
      if (!$("addModal").classList.contains("hidden")) closeAddModal();
      if (!$("pwdModal").classList.contains("hidden")) closePwdModal();
    }
  });

  initThemeGrid();
  I18N.applyTheme(currentTheme);
  I18N.applyStaticTranslations(currentLang);

  invoke("getState").then((state) => {
    if (state?.ok) applyState(state);
  });
})();
