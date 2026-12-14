export function createAudioWorker(openRoute, clipFinished, gain, events, image) {
  const worker = new Worker(new URL("./soloui-audio-worker.js", import.meta.url), { type: "module" });
  const pending = new Map();
  const routes = new Map();
  const clips = new Set();
  let nextRequest = 0;
  let retired = false;
  let resolveReady;
  const ready = new Promise(resolve => { resolveReady = resolve; });

  function closeRoute(id) {
    const route = routes.get(id);
    if (!route) return;
    routes.delete(id);
    route.abort.abort();
  }

  async function connectRoute(id) {
    const abort = new AbortController();
    const route = { abort };
    routes.set(id, route);
    const output = await openRoute(abort.signal, () => {
      closeRoute(id);
      if (!retired) worker.postMessage({ closedRoute: id });
    });
    if (retired || routes.get(id) !== route) {
      output.port?.close();
      return;
    }
    if (!output.port) {
      closeRoute(id);
      worker.postMessage({ route: id, result: output.result });
      return;
    }
    worker.postMessage({ route: id, result: id, port: output.port }, [output.port]);
  }

  worker.addEventListener("message", ({ data }) => {
    if (retired) return;
    if (data.ready) {
      events.ready(host);
      resolveReady(true);
    } else if (data.openRoute) {
      void connectRoute(data.openRoute);
    } else if (data.closeRoute) {
      closeRoute(data.closeRoute);
    } else if (data.clip) {
      if (clips.delete(data.clip)) clipFinished(data.clip, data.played, data.error);
    } else if (data.playerStatus) {
      events.player(host, data.playerStatus, data.snapshot);
    } else if (data.inputRead) {
      events.read(host, data.inputRead, data.readRequest, data.frames, data.seek);
    } else if (data.inputCancel) {
      events.cancel(host, data.inputCancel, data.readRequest);
    } else if (data.request) {
      const reply = pending.get(data.request);
      pending.delete(data.request);
      reply?.(data);
    }
  });
  // Boot includes downloading the runtime. Retire on a real failure or explicit disposal.
  worker.addEventListener("error", dispose);
  worker.addEventListener("messageerror", dispose);
  worker.postMessage({ image, runtimeUrl: new URL("./_framework/dotnet.js", import.meta.url).href, gain });

  function dispose() {
    if (retired) return;
    retired = true;
    resolveReady(false);
    for (const id of routes.keys()) closeRoute(id);
    for (const reply of pending.values()) reply({ retired: true, error: "The browser audio worker retired." });
    pending.clear();
    for (const clip of clips) clipFinished(clip, false, "The browser audio worker retired.");
    clips.clear();
    events.stopped(host);
    const stop = { request: ++nextRequest, command: "stop" };
    const timeout = setTimeout(() => worker.terminate(), 250);
    worker.addEventListener("message", ({ data }) => {
      if (data.request !== stop.request) return;
      clearTimeout(timeout);
      worker.terminate();
    });
    worker.postMessage(stop);
  }

  const host = {
    get retired() { return retired; },
    notify(message, transfer) {
      if (!retired) worker.postMessage(message, transfer);
    },
    async send(command, transfer = []) {
      if (!await ready || retired) return { unavailable: true };
      const request = ++nextRequest;
      return new Promise((resolve, reject) => {
        if (command.command === "clip") clips.add(command.clip);
        pending.set(request, result => {
          if (result.error && command.command === "clip") clips.delete(command.clip);
          resolve(result);
        });
        try {
          worker.postMessage({ ...command, request }, transfer);
        } catch (error) {
          pending.delete(request);
          if (command.command === "clip") clips.delete(command.clip);
          reject(error);
        }
      });
    },
    dispose,
  };
  return host;
}
