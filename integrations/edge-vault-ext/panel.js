import * as vault from "./vault.js";

const $ = (id) => document.getElementById(id);
const el = (tag, props = {}, ...children) => {
  const node = Object.assign(document.createElement(tag), props);
  node.append(...children);
  return node;
};
const folderName = (path) => path.join(" / ");
const parseFolder = (text) => text.split("/").map((s) => s.trim()).filter(Boolean);

let items = [];
let session = null;
let unlocking = false;
const closedFolders = new Set();

// ---------- locked / unlocked ----------

function showLocked(message) {
  session = null;
  items = [];
  // Nothing private may stay in the page once locked.
  $("list").replaceChildren();
  $("trashList").replaceChildren();
  $("folders").replaceChildren();
  $("search").value = "";
  for (const id of ["editTitle", "editUrl", "editFolder"]) $(id).value = "";
  document.querySelectorAll("dialog[open]").forEach((d) => d.close());
  hideToast();
  $("mainView").hidden = true;
  $("lockedView").hidden = false;
  $("lockedMsg").textContent = message;
  $("unlockBtn").disabled = unlocking;
}

async function unlock() {
  if (unlocking) return;
  unlocking = true;
  showLocked("请在手机上确认指纹或人脸…");
  try {
    await vault.unlock(); // the storage listener then opens the list
    unlocking = false;
  } catch (e) {
    unlocking = false;
    showLocked(e.message);
  }
}

async function refresh() {
  try {
    const current = await vault.getSession();
    if (!current) return showLocked("点击下方按钮，用手机解锁后查看。");
    const loaded = await vault.loadItems();
    session = await vault.getSession();
    if (!session) return showLocked("已自动锁定。");
    items = loaded;
    $("lockedView").hidden = true;
    $("mainView").hidden = false;
    render();
    renderTrash();
    showRemaining();
  } catch (e) {
    if (session && e.code !== "locked") toast(e.message);
    else showLocked(e.message);
  }
}

function showRemaining() {
  if (!session) return;
  const left = session.expiresAt - Date.now();
  if (left <= 0) {
    vault.forgetToken();
    return showLocked("已到设定的时间，自动锁定。");
  }
  const minutes = Math.ceil(left / 60000);
  $("remaining").textContent =
    session.minutes === 0 ? "锁屏后锁定" : minutes >= 60
      ? `${Math.floor(minutes / 60)} 小时 ${minutes % 60} 分后锁定`
      : `${minutes} 分钟后锁定`;
}

/** Run a change, then show the stored result. Returns whether it worked. */
async function change(action, onError = toast) {
  try {
    await action();
  } catch (e) {
    if (e.code === "locked") showLocked(e.message);
    else onError(e.message);
    return false;
  }
  await refresh();
  return true;
}

// ---------- list ----------

function favicon(url) {
  const src = new URL(chrome.runtime.getURL("/_favicon/"));
  src.searchParams.set("pageUrl", url);
  src.searchParams.set("size", "32");
  return el("img", { src: src.href, alt: "" });
}

function hostOf(url) {
  try {
    return new URL(url).host || url;
  } catch {
    return url;
  }
}

const itemText = (item) =>
  el("div", { className: "text" },
    el("div", { textContent: item.title }),
    el("div", { className: "host", textContent: hostOf(item.url) }));

function openItem(item, event) {
  event.preventDefault();
  if (!vault.isWebUrl(item.url)) return toast("只能打开 http 或 https 网址");
  chrome.tabs.create({ url: item.url, active: !(event.ctrlKey || event.button === 1) });
}

async function openPrivate(item) {
  if (!vault.isWebUrl(item.url)) return toast("只能打开 http 或 https 网址");
  try {
    await chrome.windows.create({ url: item.url, incognito: true });
  } catch (e) {
    toast(`无法打开 InPrivate 窗口：${e.message}`);
  }
}

function rowFor(item) {
  const link = el("a", { href: item.url, title: `${item.title}\n${item.url}` }, favicon(item.url), itemText(item));
  link.addEventListener("click", (e) => openItem(item, e));
  link.addEventListener("auxclick", (e) => e.button === 1 && openItem(item, e));
  const tool = (label, title, onclick) => el("button", { textContent: label, title, onclick });
  return el("div", { className: "row" }, link,
    el("div", { className: "tools" },
      tool("隐私", "在 InPrivate 窗口打开", () => openPrivate(item)),
      tool("编辑", "编辑", () => openEdit(item)),
      tool("删除", "移到回收站", () => remove(item))));
}

function render() {
  const live = items.filter((i) => !i.deleted_ms);
  const words = $("search").value.toLowerCase().split(/\s+/).filter(Boolean);
  const shown = live.filter((i) => {
    const text = `${i.title} ${i.url} ${folderName(i.folder)}`.toLowerCase();
    return words.every((w) => text.includes(w));
  });

  const groups = Map.groupBy(shown, (i) => folderName(i.folder));
  const names = [...groups.keys()].sort((a, b) => a.localeCompare(b, "zh-CN"));
  const nodes = names.map((name) => {
    const rows = groups.get(name).map(rowFor);
    if (!name) return el("div", {}, ...rows);
    const box = el("details", { open: words.length > 0 || !closedFolders.has(name) },
      el("summary", {}, `${name} `, el("span", { textContent: rows.length })), ...rows);
    box.querySelector("summary").addEventListener("click", () => {
      if (words.length) return;
      if (box.open) closedFolders.add(name);
      else closedFolders.delete(name);
    });
    return box;
  });
  if (!nodes.length) {
    nodes.push(el("div", {
      className: "empty",
      textContent: live.length
        ? "没有找到匹配的收藏。"
        : "还没有私人收藏。可以点「收藏当前页」，或在「设置」里从 Edge 收藏夹移入。",
    }));
  }
  const top = document.scrollingElement.scrollTop;
  $("list").replaceChildren(...nodes);
  document.scrollingElement.scrollTop = top;

  const folders = [...new Set(live.map((i) => i.folder.join("/")).filter(Boolean))].sort();
  $("folders").replaceChildren(...folders.map((value) => el("option", { value })));
}

async function remove(item) {
  if (await change(() => vault.edit({ op: "delete", ids: [item.id] }))) {
    toast("已移到回收站", "撤销", () => change(() => vault.edit({ op: "restore", ids: [item.id] })));
  }
}

async function addCurrentPage() {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (!vault.isWebUrl(tab?.url)) return toast("当前页面不是网页，无法收藏");
  const saved = () => items.find((i) => !i.deleted_ms && i.url === tab.url);
  const existed = Boolean(saved());
  const add = { op: "add", items: [{ title: tab.title || tab.url, url: tab.url }] };
  if (await change(() => vault.edit(add))) {
    toast(existed ? "这个网页已经收藏过了" : "已收藏", "编辑", () => saved() && openEdit(saved()));
  }
}

// ---------- toast ----------

let toastTimer;
function hideToast() {
  clearTimeout(toastTimer);
  $("toast").hidden = true;
  $("toast").firstElementChild.textContent = "";
}
function toast(message, label, action) {
  const [text, button] = $("toast").children;
  text.textContent = message;
  button.hidden = !label;
  button.textContent = label ?? "";
  button.onclick = () => {
    hideToast();
    action?.();
  };
  $("toast").hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(hideToast, 8000);
}

// ---------- dialogs ----------

const errorIn = (dialog) => (message) => {
  dialog.querySelector(".error").textContent = message;
};

function openDialog(id) {
  errorIn($(id))("");
  $(id).showModal();
}

let editing = null;
function openEdit(item) {
  editing = item;
  $("editTitle").value = item.title;
  $("editUrl").value = item.url;
  $("editFolder").value = item.folder.join("/");
  openDialog("editDialog");
}

$("editDialog").querySelector("form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const folderText = $("editFolder").value;
  const update = {
    op: "update",
    id: editing.id,
    title: $("editTitle").value,
    url: $("editUrl").value.trim(),
    // A folder name may itself contain "/", so only re-read the field if it was changed.
    folder: folderText === editing.folder.join("/") ? editing.folder : parseFolder(folderText),
  };
  if (await change(() => vault.edit(update), errorIn($("editDialog")))) $("editDialog").close();
});

function showCustom() {
  const custom = $("minutes").value === "custom";
  $("customRow").hidden = !custom;
  $("customMinutes").required = custom;
  $("customMinutes").disabled = !custom;
}
$("minutes").addEventListener("change", showCustom);

$("settingsBtn").addEventListener("click", () => {
  const known = [...$("minutes").options].some((o) => o.value === String(session.minutes));
  $("minutes").value = known ? String(session.minutes) : "custom";
  $("customMinutes").value = session.minutes || 15;
  showCustom();
  openDialog("settingsDialog");
});

$("settingsDialog").querySelector("form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const minutes = Number($("minutes").value === "custom" ? $("customMinutes").value : $("minutes").value);
  if (await change(() => vault.setMinutes(minutes), errorIn($("settingsDialog")))) {
    $("settingsDialog").close();
    if (session) toast("设置已保存");
  }
});

function renderTrash() {
  const trash = items.filter((i) => i.deleted_ms).sort((a, b) => b.deleted_ms - a.deleted_ms);
  $("emptyTrash").hidden = trash.length === 0;
  $("trashList").replaceChildren(
    ...(trash.length
      ? trash.map((item) =>
          el("div", { className: "row" }, itemText(item),
            el("button", {
              textContent: "恢复",
              onclick: () =>
                change(() => vault.edit({ op: "restore", ids: [item.id] }), errorIn($("trashDialog"))),
            })))
      : [el("div", { className: "empty", textContent: "回收站是空的。" })])
  );
}
$("trashBtn").addEventListener("click", () => {
  $("settingsDialog").close();
  openDialog("trashDialog");
});
$("emptyTrash").addEventListener("click", () => {
  const ids = items.filter((i) => i.deleted_ms).map((i) => i.id);
  if (confirm(`永久删除回收站里的 ${ids.length} 条收藏？删除后无法恢复。`)) {
    change(() => vault.edit({ op: "purge", ids }), errorIn($("trashDialog")));
  }
});

// ---------- move in from Edge ----------

/** Bookmarks under `node`, each with its folder path relative to `node`. */
function collect(node, folder = []) {
  return (node.children ?? []).flatMap((child) =>
    child.url
      ? [{ nodeId: child.id, title: child.title || child.url, url: child.url, folder }]
      : collect(child, [...folder, child.title || "未命名文件夹"]));
}

let pendingDelete = null;

$("importBtn").addEventListener("click", async () => {
  $("settingsDialog").close();
  const [root] = await chrome.bookmarks.getTree();
  const options = [];
  const walk = (node, depth) => {
    const count = collect(node).length;
    if (count) {
      options.push(el("option", {
        value: node.id,
        textContent: `${"\u3000".repeat(depth)}${node.title || "未命名文件夹"}（${count}）`,
      }));
    }
    for (const child of node.children ?? []) if (!child.url) walk(child, depth + 1);
  };
  for (const top of root.children) walk(top, 0);

  const select = $("importSource");
  select.replaceChildren(...options);
  if (options.some((o) => o.value === "2")) select.value = "2"; // 其他收藏夹
  pendingDelete = null;
  $("importPick").hidden = options.length === 0;
  $("importResult").textContent = options.length ? "" : "Edge 收藏夹是空的。";
  $("importRun").hidden = options.length === 0;
  $("importDelete").hidden = true;
  openDialog("importDialog");
});

async function readSource(id) {
  const [node] = await chrome.bookmarks.getSubTree(id);
  // A top-level folder ("其他收藏夹") is a container, not a folder the user made.
  const isTop = node.parentId === "0";
  return { isTop, found: collect(node, isTop ? [] : [node.title]) };
}

/** Of `found`, those the vault really holds right now. */
async function confirmStored(found) {
  const live = (await vault.loadItems()).filter((i) => !i.deleted_ms);
  const byUrl = Map.groupBy(live, (i) => i.url);
  return found.filter((b) =>
    byUrl.get(b.url)?.some((i) =>
      b.folder.length === 0 || JSON.stringify(i.folder) === JSON.stringify(b.folder)));
}

const cleanPath = (folder) => folder.map((f) => f.trim().slice(0, 100)).filter(Boolean);

$("importRun").addEventListener("click", async () => {
  const fail = errorIn($("importDialog"));
  fail("");
  $("importRun").disabled = true;
  try {
    const { found } = await readSource($("importSource").value);
    const web = found.filter((b) => vault.isWebUrl(b.url)).map((b) => ({ ...b, folder: cleanPath(b.folder) }));
    const skipped = found.length - web.length;
    let stored = [];
    const ok = await change(async () => {
      await vault.edit({ op: "add", items: web.map(({ title, url, folder }) => ({ title, url, folder })) });
      stored = await confirmStored(web);
    }, fail);
    if (!ok) return;
    pendingDelete = stored;
    $("importPick").hidden = true;
    $("importRun").hidden = true;
    $("importResult").textContent =
      `已核对：${stored.length} 条都在私人收藏夹里了。` +
      (skipped ? `另有 ${skipped} 条不是网页，仍留在 Edge。` : "") +
      (stored.length
        ? "Edge 里还有明文原件，要删除吗？如果开了 Edge 同步，其他设备上的也会一起删除。"
        : "");
    $("importDelete").hidden = stored.length === 0;
    $("importDelete").textContent = `从 Edge 删除这 ${stored.length} 条原件`;
  } catch (e) {
    fail(e.message);
  } finally {
    $("importRun").disabled = false;
  }
});

$("importDelete").addEventListener("click", async () => {
  const fail = errorIn($("importDialog"));
  fail("");
  $("importDelete").disabled = true;
  let removed = 0;
  try {
    // Check once more right before deleting; the vault may have changed since.
    const safe = await confirmStored(pendingDelete);
    const parents = new Set();
    for (const b of safe) {
      const [node] = await chrome.bookmarks.get(b.nodeId).catch(() => []);
      if (node?.url !== b.url) continue;
      await chrome.bookmarks.remove(b.nodeId);
      parents.add(node.parentId);
      removed++;
    }
    await removeEmptyFolders(parents);
    $("importDelete").hidden = true;
    $("importResult").textContent = `已从 Edge 删除 ${removed} 条原件。`;
  } catch (e) {
    if (e.code === "locked") showLocked(e.message);
    else fail(`删除了 ${removed} 条后停止：${e.message}`);
  } finally {
    $("importDelete").disabled = false;
  }
});

/** Remove folders this move emptied, and parents that become empty with them. */
async function removeEmptyFolders(ids) {
  for (let id of ids) {
    while (id) {
      const [node] = await chrome.bookmarks.getSubTree(id).catch(() => []);
      // Top-level folders belong to the browser.
      if (!node || node.children.length || node.parentId === "0" || node.id === "0") break;
      await chrome.bookmarks.remove(id);
      id = node.parentId;
    }
  }
}

// ---------- wiring ----------

document.querySelectorAll("[data-close]").forEach((b) =>
  b.addEventListener("click", () => b.closest("dialog").close()));
$("unlockBtn").addEventListener("click", unlock);
$("lockBtn").addEventListener("click", () => vault.lock().catch(() => {}));
$("addBtn").addEventListener("click", addCurrentPage);
$("search").addEventListener("input", render);

chrome.storage.session.onChanged.addListener((changes) => {
  if (changes.session) {
    const next = changes.session.newValue;
    if (!next) {
      if (session) showLocked("已锁定。");
    } else if (next.token !== session?.token) {
      refresh();
    } else {
      session = next;
      showRemaining();
    }
  } else if (changes.changedAt && session) {
    refresh();
  }
});
setInterval(showRemaining, 1000);
document.addEventListener("visibilitychange", () => {
  if (!document.hidden && session) refresh();
});

// Opening the panel is the request to unlock; after an auto-lock the user has to ask again.
if (await vault.getSession()) await refresh();
else await unlock();
