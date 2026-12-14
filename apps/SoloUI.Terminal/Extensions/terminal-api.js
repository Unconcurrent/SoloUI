"use strict";

const __terminalHandlers = new Map();
globalThis.__objectDataFor = (kind, identity) => {
  const call = async request => JSON.parse(await __extensionObjectData(kind, identity(), JSON.stringify(request)));
  return Object.freeze({
    read: () => call({ action: "read" }),
    get: key => call({ action: "get", key }),
    set: (key, value) => call({ action: "set", key, value }),
    delete: key => call({ action: "delete", key }),
    async update(apply) {
      const current = await call({ action: "read" });
      if (!current.ok) return current;
      const { revision, values } = current.value;
      await apply(values);
      return call({ action: "replace", revision, values });
    },
  });
};
async function __service(request) { return JSON.parse(await __terminalServices(JSON.stringify(request))); }
const __terminalSessions = Object.freeze({
  list: () => __service({ action: "list" }),
  start: (name, window, launch) => __service({ action: "start", name, window, launch }),
  attach: (id, window) => __service({ action: "attach", id, window }),
  detach: id => __service({ action: "detach", id }),
  screen: id => __service({ action: "screen", id }),
  async pane(id) {
    const result = await __service({ action: "pane", id });
    return result.ok ? { ok: true, value: __terminalHydratePane(result.value) } : result;
  },
  stop: id => __service({ action: "stop", id }),
});
let __terminalHandlerId = 0;
globalThis.__terminalDeliver = async (id, json, final) => {
  const callback = __terminalHandlers.get(id);
  if (final) __terminalHandlers.delete(id);
  if (json !== null && callback) await callback(JSON.parse(json));
};

async function __observeTerminal(owner, event, handler, subscribe = __screenSubscribe, subject = "pane") {
  if (typeof handler !== "function") throw new TypeError("Expected a terminal callback.");
  const id = ++__terminalHandlerId;
  __terminalHandlers.set(id, value => handler(Object.freeze({ [subject]: owner, ...value })));
  try {
    const registered = JSON.parse(await subscribe(owner.id, event, id));
    if (!registered.ok) {
      __terminalHandlers.delete(id);
      return registered;
    }
  } catch (error) {
    __terminalHandlers.delete(id);
    throw error;
  }
  function dispose() {
    if (__terminalHandlers.delete(id)) void __screenUnsubscribe(id);
  }
  return { ok: true, value: { dispose, [Symbol.dispose]: dispose } };
}

globalThis.__terminalWindowSnapshots = async () => JSON.parse(await __scriptWindows()).map(__terminalHydrateWindow);

function __terminalHydrateWindow(window) {
  window.data = __objectDataFor("window", () => window.id);
  const changeTab = request => __scriptTab(JSON.stringify({ window: window.id, ...request })).then(JSON.parse);
  window.createTab = async (options = {}) => {
    const result = await changeTab({ ...options, action: "create" });
    if (result.ok) result.value = hydrateTab(result.value);
    return result;
  };
  const dock = request => __scriptDock(JSON.stringify({ window: window.id, ...request })).then(JSON.parse);
  window.onTabDockingChanged = handler => __observeTerminal(window, "dock", handler, __scriptDockSubscribe, "window");
  function hydrateTab(tab) {
    tab.data = __objectDataFor("tab", () => tab.id);
    tab.panes = tab.panes.map(__terminalHydratePane);
    tab.hide = () => changeTab({ action: "hide", tab: tab.id });
    tab.show = (select = false) => changeTab({ action: "show", tab: tab.id, select });
    tab.close = () => changeTab({ action: "close", tab: tab.id });
    tab.dockTo = (paneId, edge) => dock({ tab: tab.id, pane: paneId, edge });
    tab.naming = async () => JSON.parse(await __tabNaming(window.id, tab.id));
    tab.setName = async (name, expectedDirectory) => {
      if (name !== null && typeof name !== "string") throw new TypeError("setName expects a name or null.");
      return JSON.parse(await __tabSetName(window.id, tab.id, JSON.stringify({ name, expectedDirectory })));
    };
    tab.promptRename = async () => JSON.parse(await __tabPromptName(window.id, tab.id));
    return tab;
  }
  window.tabs = window.tabs.map(hydrateTab);
  for (const tab of window.dockedTabs ?? []) {
    tab.data = __objectDataFor("tab", () => tab.id);
    tab.panes = tab.panes.map(__terminalHydratePane);
    tab.dockTo = (paneId, edge) => dock({ tab: tab.id, pane: paneId, edge });
    tab.returnToStrip = index => dock({ tab: tab.id, index });
    tab.hide = () => changeTab({ action: "hide", tab: tab.id });
    tab.close = () => changeTab({ action: "close", tab: tab.id });
  }
  return window;
}

function __terminalHydratePane(pane) {
  const id = pane.id;
  const move = request => __scriptDock(JSON.stringify({ sourcePane: id, ...request })).then(JSON.parse);
  pane.moveToTab = index => move({ index });
  pane.dockTo = (paneId, edge) => move({ pane: paneId, edge });
  pane.data = __objectDataFor("pane", () => id);
  pane.screen = Object.freeze({
    read: async () => JSON.parse(await __scriptScreen(id)),
    readRows: async (first, count) => JSON.parse(await __screenRows(id, first, count)),
    replaceGrapheme: async edit => JSON.parse(await __screenEdit(id, JSON.stringify(edit))),
    replaceGraphemes: async edit => JSON.parse(await __screenEditBatch(id, JSON.stringify(edit))),
    onUpdated: handler => __observeTerminal(pane, "updated", handler),
    onAfterPaint: handler => __observeTerminal(pane, "paint", handler),
  });
  pane.shortcuts = async () => JSON.parse(await __scriptShortcuts(id));
  pane.onControlSequence = handler => __observeTerminal(pane, "code", handler);
  pane.onOutput = handler => __observeTerminal(pane, "output", handler);
  pane.onRetired = handler => __observeTerminal(pane, "retired", handler);
  pane.writeStdin = async text => {
    if (typeof text !== "string") throw new TypeError("writeStdin expects UTF-8 text.");
    return JSON.parse(await __scriptWrite(id, text));
  };
  pane.writeBytes = async bytes => {
    if (!(bytes instanceof Uint8Array)) throw new TypeError("writeBytes expects a Uint8Array.");
    return JSON.parse(await __scriptWriteBytes(id, bytes));
  };
  return Object.freeze(pane);
}
