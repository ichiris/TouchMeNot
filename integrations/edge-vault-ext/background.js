import { forgetToken, isWebUrl, lock, quickAdd } from "./vault.js";

const DEFAULT_TITLE = "私人收藏夹 (HelloBridge)";

chrome.sidePanel.setPanelBehavior({ openPanelOnActionClick: true });

chrome.runtime.onInstalled.addListener(() => {
  chrome.contextMenus.removeAll(() => {
    const documentUrlPatterns = ["http://*/*", "https://*/*"];
    chrome.contextMenus.create({
      id: "page",
      title: "把此网页加入私人收藏夹",
      contexts: ["page"],
      documentUrlPatterns,
    });
    chrome.contextMenus.create({
      id: "link",
      title: "把此链接加入私人收藏夹",
      contexts: ["link"],
      targetUrlPatterns: documentUrlPatterns,
    });
  });
});

async function showResult(ok, message) {
  await chrome.action.setBadgeBackgroundColor({ color: ok ? "#059669" : "#e11d48" });
  await chrome.action.setBadgeText({ text: ok ? "✓" : "!" });
  await chrome.action.setTitle({ title: message });
  setTimeout(() => {
    chrome.action.setBadgeText({ text: "" });
    chrome.action.setTitle({ title: DEFAULT_TITLE });
  }, ok ? 2000 : 8000);
}

async function add(title, url) {
  try {
    if (!isWebUrl(url)) throw new Error("这个页面不是网页，无法收藏");
    await quickAdd(title || url, url);
    await showResult(true, "已加入私人收藏夹");
    // Tells an open, unlocked panel to refresh.
    await chrome.storage.session.set({ changedAt: Date.now() });
  } catch (e) {
    await showResult(false, `没有收藏成功：${e.message}`);
  }
}

chrome.contextMenus.onClicked.addListener((info, tab) => {
  if (info.menuItemId === "link") add("", info.linkUrl);
  else add(tab?.title, tab?.url ?? info.pageUrl);
});

chrome.commands.onCommand.addListener((command, tab) => {
  if (command === "quick-add") add(tab?.title, tab?.url);
});

// The service ends the session itself when Windows locks; this clears what is on screen.
chrome.idle.onStateChanged.addListener((state) => {
  if (state === "locked") forgetToken();
});

// Edge can keep running in the background after its last window closes.
chrome.windows.onRemoved.addListener(async () => {
  const windows = await chrome.windows.getAll();
  if (windows.length === 0) await lock().catch(() => {});
});
