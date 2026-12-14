"use strict";

(() => {
  let invocation;
  globalThis.__scriptBegin = (directory, args, route) => {
    const window = route?.window ? __terminalHydrateWindow(route.window) : null;
    const pane = window?.tabs.flatMap(tab => tab.panes).find(pane => pane.id === route.pane) ?? null;
    invocation = Object.freeze({ directory, args: Object.freeze(args), instanceId: route?.instance ?? null, window, pane });
  };
  Object.defineProperty(globalThis, "ctx", { value: Object.freeze({
    ...__extensionServices,
    get invocation() { return invocation; },
    hostKind: __scriptDesktop ? "desktop" : "headless",
    windows: __terminalWindowSnapshots,
    terminals: __terminalSessions,
    async showNotification(options) { return JSON.parse(await __notify(JSON.stringify(options))); },
  }) });
})();
