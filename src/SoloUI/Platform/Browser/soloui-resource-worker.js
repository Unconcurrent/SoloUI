// Each controlled frame has its own random document path. Resolve the owning
// page on each request so a restarted worker needs no resident resource table.
self.addEventListener("message", event => {
  if (event.data === "owner") event.ports[0].postMessage(event.source.id);
});

self.addEventListener("fetch", event => {
  const url = new URL(event.request.url);
  if (url.href.startsWith(self.registration.scope + "files/")) {
    event.respondWith(respond(event, null, false));
  } else if (event.request.mode === "navigate" && url.href.startsWith(self.registration.scope)) {
    const parts = url.href.slice(self.registration.scope.length).split("/");
    const download = parts.length === 4 && parts[2] === "save" ? parts[3] : null;
    const address = download ? self.registration.scope + parts.slice(0,2).join("/") : url.href;
    event.respondWith(respond(event, address, !download, download));
  }
});

async function respond(event, address, document, download) {
  const {url, method, headers, signal} = event.request;
  if (!address && event.clientId) address = (await self.clients.get(event.clientId))?.url;
  const scope = self.registration.scope;
  if (!address?.startsWith(scope)) return new Response(null, {status:403});
  const [client, key, extra] = address.slice(scope.length).split("/");
  if (extra || !client || !key || client === "files") return new Response(null, {status:403});
  const owner = await self.clients.get(decodeURIComponent(client));
  if (!owner || signal.aborted) return new Response(null, {status:410});
  const {port1: port, port2} = new MessageChannel();
  const receive = () => new Promise(resolve => { port.onmessage = e => resolve(e.data); });
  let cancelled = false;
  function cancel() {
    if (cancelled) return;
    cancelled = true;
    port.postMessage("cancel");
    port.onmessage?.({data:null});
    port.close();
  }
  signal.addEventListener("abort", cancel, {once:true});
  const requestId = headers.get("X-SoloUI-Request");
  owner.postMessage({document, download, url, method, range:headers.get("Range") ?? "", key, requestId}, [port2]);
  const value = await receive();
  if (document) {
    port.close();
    return new Response(value, {status:value === null ? 410 : 200, headers:{
      "Content-Type":"text/html;charset=utf-8", "Referrer-Policy":"no-referrer", "Cache-Control":"no-store"
    }});
  }
  if (!value) { port.close(); return new Response(null, {status:500}); }
  const [code, ...fields] = value.split("\n");
  const response = new Headers();
  for (const field of fields) {
    const colon = field.indexOf(":");
    if (colon > 0) response.set(field.slice(0,colon), field.slice(colon+1).trim());
  }
  const status = Number(code);
  if (download && !response.has("Content-Disposition")) response.set("Content-Disposition","attachment");
  if (method === "HEAD" || status >= 400 || response.get("Content-Length") === "0") {
    cancel();
    return new Response(null,{status,headers:response});
  }
  const body = new ReadableStream({
    async pull(controller) {
      port.postMessage("read");
      const bytes = await receive();
      if (cancelled) return;
      if (!bytes) controller.error(new Error("The WebView resource was closed."));
      else if (bytes.length) controller.enqueue(bytes);
      else { controller.close(); port.close(); }
    },
    cancel
  });
  return new Response(body,{status,headers:response});
}
