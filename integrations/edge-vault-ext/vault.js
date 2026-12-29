// Talks to the HelloBridge service and keeps the unlock token.
// The token sits in storage.session: memory only, gone when the browser closes.

const HOST_NAME = "com.hellobridge.vault";

export class VaultError extends Error {
  constructor(code, message) {
    super(message);
    this.code = code;
  }
}

async function send(message) {
  let reply;
  try {
    reply = await chrome.runtime.sendNativeMessage(HOST_NAME, message);
  } catch (e) {
    const missing = /not found|forbidden/i.test(e.message);
    throw new VaultError(
      missing ? "host" : "error",
      missing
        ? "没有连上电脑端。请打开 HelloBridge，在「应用锁与私人收藏夹」里点「安装 Edge 扩展」。"
        : `电脑端没有响应：${e.message}`
    );
  }
  if (!reply?.ok) {
    if (reply?.code === "locked") await forgetToken();
    throw new VaultError(reply?.code ?? "error", reply?.error || "未知错误");
  }
  return reply;
}

export async function getSession() {
  const { session } = await chrome.storage.session.get("session");
  return session && session.expiresAt > Date.now() ? session : null;
}

async function keepSession(token, reply) {
  await chrome.storage.session.set({
    session: {
      token,
      expiresAt: Date.now() + reply.expires_in_secs * 1000,
      minutes: reply.unlock_minutes,
    },
  });
}

export const forgetToken = () => chrome.storage.session.remove("session");

async function withToken(build) {
  const session = await getSession();
  if (!session) {
    await forgetToken();
    throw new VaultError("locked", "私人收藏夹已锁定，请重新解锁");
  }
  return { token: session.token, reply: await send(build(session.token)) };
}

export async function unlock() {
  const reply = await send({ cmd: "unlock" });
  await keepSession(reply.token, reply);
}

export async function lock() {
  const session = await getSession();
  await forgetToken();
  if (session) await send({ cmd: "lock", token: session.token });
}

/** Every item, including those in the trash (they have `deleted_ms`). */
export async function loadItems() {
  for (let attempt = 0; attempt < 3; attempt++) {
    const items = [];
    let offset = 0;
    let revision = null;
    while (offset !== null) {
      const from = offset;
      const { reply } = await withToken((token) => ({ cmd: "get", token, offset: from }));
      if (revision !== null && reply.revision !== revision) break;
      revision = reply.revision;
      items.push(...reply.items);
      offset = reply.next_offset;
    }
    if (offset === null) return items;
  }
  throw new VaultError("error", "收藏夹正在被修改，请稍后再试");
}

export const edit = (change) => withToken((token) => ({ cmd: "edit", token, edit: change }));

export async function setMinutes(minutes) {
  const { token, reply } = await withToken((token) => ({ cmd: "set_minutes", token, minutes }));
  await keepSession(token, reply);
}

/** Works while locked: it can only add, never read. */
export const quickAdd = (title, url) => send({ cmd: "quick_add", title, url });

export const isWebUrl = (url) => /^https?:\/\//i.test(url ?? "");
