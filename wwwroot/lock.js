(() => {
  const I18N = window.TMN_I18N;
  const $ = (id) => document.getElementById(id);
  let currentLang = "zh-CN";

  function post(payload) {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage(payload);
    }
  }

  function applyAppearance(theme, language) {
    if (theme) {
      I18N.applyTheme(theme);
    }
    if (language) {
      currentLang = I18N.normalizeLang(language);
      I18N.applyStaticTranslations(currentLang);
      document.title = I18N.t(currentLang, "lock.title");
    }
  }

  function renderIcon(dataUrl) {
    const box = $("targetIconBox");
    if (dataUrl) {
      box.innerHTML = "";
      const img = document.createElement("img");
      img.src = dataUrl;
      img.alt = "";
      box.appendChild(img);
    } else {
      box.innerHTML = `<svg width="22" height="22" viewBox="0 0 16 16" fill="none" aria-hidden="true">
        <path d="M5 7V5a3 3 0 0 1 6 0v2" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/>
        <rect x="3" y="7" width="10" height="7" rx="1.5" fill="currentColor"/>
      </svg>`;
    }
  }

  function setStatus(status, message) {
    const el = $("lockStatus");
    el.textContent = message || "";
    el.classList.toggle("error", status === "error");

    const helloBtn = $("btnLockHello");
    helloBtn.disabled = status === "hello_busy";
    $("btnLockPhone").disabled = status === "phone_busy";

    if (status === "error") {
      $("lockPassword").select();
      $("lockPassword").focus();
    }
  }

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener("message", (event) => {
      const msg = event.data;
      if (!msg) return;

      if (msg.type === "appearance") {
        applyAppearance(msg.theme, msg.language);
        return;
      }

      if (msg.type === "prompt") {
        applyAppearance(msg.theme, msg.language);
        $("targetName").textContent = msg.title || "TouchMeNot";
        $("targetSubtitle").textContent = msg.subtitle || "";
        $("targetSubtitle").classList.toggle("hidden", !msg.subtitle);
        renderIcon(msg.iconDataUrl);

        $("lockPassword").value = "";
        $("lockPassword").type = "password";
        $("btnLockHello").classList.toggle("hidden", !msg.helloEnabled);
        $("btnLockHello").disabled = false;
        $("btnLockPhone").classList.toggle("hidden", !msg.phoneEnabled);
        setStatus("idle", "");

        setTimeout(() => $("lockPassword").focus(), 30);
        return;
      }

      if (msg.type === "status") {
        setStatus(msg.status, msg.message);
      }
    });
  }

  $("lockForm").addEventListener("submit", (e) => {
    e.preventDefault();
    const pwd = $("lockPassword").value;
    if (!pwd) {
      setStatus("error", I18N.t(currentLang, "lock.errEmpty"));
      return;
    }
    post({ action: "verifyPassword", password: pwd });
  });

  $("btnLockHello").addEventListener("click", () => {
    post({ action: "verifyHello" });
  });

  $("btnLockPhone").addEventListener("click", () => {
    post({ action: "verifyPhone" });
  });

  $("btnCancel").addEventListener("click", () => {
    post({ action: "cancel" });
  });

  $("btnToggleVisibility").addEventListener("click", () => {
    const input = $("lockPassword");
    input.type = input.type === "password" ? "text" : "password";
    input.focus();
  });

  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape") {
      e.preventDefault();
      post({ action: "cancel" });
    }
  });
})();
