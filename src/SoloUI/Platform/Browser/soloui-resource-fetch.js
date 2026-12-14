// Runs only in the embedded resource document. Both Chrome and Firefox can
// leave FetchEvent.request.signal live after the caller has aborted fetch.
(() => {
  const prefix = new URL("./soloui-resource/files/", document.currentScript.src).href;
  const requests = window[Symbol.for("soloui.requests")] = new Map();
  const fetch = window.fetch.bind(window);
  window.fetch = async (input, init) => {
    const signal = init?.signal ?? input?.signal;
    if (!signal || !String(input?.url ?? input).startsWith(prefix)) return fetch(input, init);
    const request = new Request(input, init);
    const id = crypto.randomUUID();
    request.headers.set("X-SoloUI-Request", id);
    requests.set(id, signal);
    try { return await fetch(request); }
    finally { requests.delete(id); }
  };
  document.currentScript.remove();
})();
