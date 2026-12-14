"use strict";

(() => {
  const ok = value => ({ ok: true, value });
  const failed = (code, message) => ({ ok: false, code, message });
  const call = async (request, target) => JSON.parse(await __namedService(target?.instanceId ?? "", JSON.stringify(request)));
  const services = {
    list: target => call({ action: "list", argument: null }, target),
    invoke: (name, command, argument, target) =>
      call({ action: "invoke", name, command: command.id, argument }, target),
  };
  if (__canStartService) {
    services.start = async (name, packagePath) => JSON.parse(await __startService(name, packagePath ?? ""));
    services.stop = async name => JSON.parse(await __stopService(name));
  }
  const storage = {
    open(namespace) {
      const operate = async (action, key = "", data = null) =>
        JSON.parse(await __extensionStorage(action, namespace, key, JSON.stringify(data)));
      return Object.freeze({
        keys: () => operate("keys"),
        get: key => operate("get", key),
        set: (key, value) => operate("set", key, value),
        delete: key => operate("delete", key),
      });
    },
  };

  const surface = { services: Object.freeze(services), storage: Object.freeze(storage) };
  if (__canScheduleService) {
    let nextId = 0;
    surface.scheduleOnce = (delayMilliseconds, action) => {
      if (!Number.isInteger(delayMilliseconds) || delayMilliseconds < 0 || delayMilliseconds > 4294967294)
        throw new RangeError("Use an integer delay between 0 and 4294967294 milliseconds.");
      const id = ++nextId;
      let pending = true;
      function dispose() {
        if (!pending) return;
        pending = false;
        __cancelAfter(id);
      }
      const completion = __runAfter(id, delayMilliseconds).then(async ready => {
        if (!pending || !ready) return failed("cancelled", "The scheduled action was cancelled.");
        pending = false;
        try { await action(); return ok(undefined); }
        catch (error) { return failed("action-failed", String(error)); }
      });
      return Object.freeze({ completion, dispose, [Symbol.dispose]: dispose });
    };
  }
  globalThis.__extensionServices = Object.freeze(surface);
})();
