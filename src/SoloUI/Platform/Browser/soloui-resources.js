let sequence = 0;
const documents = new Map();
const script = new URL("./soloui-resource-worker.js", import.meta.url);

function dispatch(event) {
  const port = event.ports[0];
  if (!port || event.source?.scriptURL !== script.href) return;
  const entry = documents.get(event.data?.key);
  if (!entry || event.data.document) {
    port.postMessage(entry?.html ?? null);
    if (entry) entry.html = null;
    port.close();
    return;
  }
  if (event.data.download) {
    const url = entry.downloads.get(event.data.download);
    if (!url) { port.postMessage(null); port.close(); return; }
    entry.downloads.delete(event.data.download);
    event.data.url = url;
  }
  let signal = entry.signal;
  const id = event.data.requestId;
  if (id) {
    const request = entry.frame.contentWindow?.[Symbol.for("soloui.requests")]?.get(id);
    if (!request || request.aborted) { port.postMessage(null); port.close(); return; }
    signal = AbortSignal.any([signal, request]);
  }
  serve(entry.api, entry.view, event.data, port, signal);
}

// A dedicated worker scope covers only the inline document, never the application.
export async function resourceDocument(api, view, frame, html, signal) {
  const workers = navigator.serviceWorker;
  if (!workers) throw new Error("Stream resources require HTTPS or localhost with service workers enabled.");
  const scope = new URL("./soloui-resource/", import.meta.url);
  const registration = await workers.register(script, {scope});
  const worker = registration.active ?? registration.installing ?? registration.waiting;
  if (!worker) throw new Error("The WebView resource service worker was not installed.");
  if (worker.state !== "activated") await new Promise((resolve, reject) => {
    function changed() {
      if (worker.state === "activated") resolve();
      else if (worker.state === "redundant") reject(new Error("The WebView resource service worker was retired."));
      else return;
      worker.removeEventListener("statechange", changed);
    }
    worker.addEventListener("statechange", changed);
    changed();
  });
  const key = crypto.randomUUID();
  const owner = await new Promise(resolve => {
    const channel = new MessageChannel();
    channel.port1.onmessage = event => { channel.port1.close(); resolve(event.data); };
    worker.postMessage("owner", [channel.port2]);
  });
  if (signal.aborted) return "";
  if (!documents.size) workers.addEventListener("message", dispatch);
  // Install the request signal bridge before the document's first script, preserving its doctype.
  const bridge = new URL("./soloui-resource-fetch.js", import.meta.url);
  html = html.replace(/^(\s*<!doctype[^>]*>)?/i, prefix => prefix + '<script src="' + bridge.href + '"></script>');
  const address = new URL(encodeURIComponent(owner) + "/" + key, scope).href;
  documents.set(key, {api, view, frame, html, signal, address, downloads:new Map()});
  signal.addEventListener("abort", () => {
    documents.delete(key);
    if (!documents.size) workers.removeEventListener("message", dispatch);
  }, {once:true});
  return address;
}

// A download attribute can bypass the service worker. Navigate to a single-use
// attachment address instead, so the browser streams the response to disk.
export function downloadResource(frame, url) {
  for (const entry of documents.values()) {
    if (entry.frame !== frame) continue;
    const id = crypto.randomUUID();
    entry.downloads.set(id, url);
    frame.contentWindow.location.assign(entry.address + "/save/" + id);
    return;
  }
}

async function serve(api, view, {url,method,range}, port, signal) {
  const id = ++sequence;
  let closed = false;
  function close() {
    if (closed) return;
    closed = true;
    api.CloseResource(id);
    signal.removeEventListener("abort", cancel);
    port.close();
  }
  function cancel() { port.postMessage(null); close(); }
  signal.addEventListener("abort", cancel, {once:true});
  port.onmessage = async event => {
    if (event.data === "cancel") { close(); return; }
    try {
      const count = await api.ReadResource(id);
      if (closed) return;
      const bytes = new Uint8Array(api.ResourceChunk(id, count));
      const done = !bytes.length;
      port.postMessage(bytes, [bytes.buffer]);
      if (done) close();
    } catch { cancel(); }
  };
  try {
    const headers = await api.OpenResource(view, id, url, method, range);
    if (!closed) port.postMessage(headers);
  } catch { cancel(); }
}
