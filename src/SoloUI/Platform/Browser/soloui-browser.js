import { resourceDocument, downloadResource } from "./soloui-resources.js";
import { paint } from "./soloui-pixels.js";
import { attachBrowserAudio } from "./soloui-audio.js";
import { attachSemantics, textOffset } from "./soloui-semantics.js";
import { image as published } from "./soloui-runtime.js";

const cursors = {
  IBeam: "text", Hand: "pointer", Wait: "wait", Progress: "progress", Crosshair: "crosshair",
  Move: "move", NotAllowed: "not-allowed", Grab: "grab", Grabbing: "grabbing",
  ResizeHorizontal: "ew-resize", ResizeVertical: "ns-resize",
  ResizeTopLeftBottomRight: "nwse-resize", ResizeTopRightBottomLeft: "nesw-resize",
  Alias: "alias", Cell: "cell", Copy: "copy", Help: "help",
  NoDrop: "no-drop", VerticalText: "vertical-text", ZoomIn: "zoom-in", ZoomOut: "zoom-out",
  ResizeEast: "e-resize", ResizeNorth: "n-resize", ResizeNorthEast: "ne-resize", ResizeNorthWest: "nw-resize",
  ResizeSouth: "s-resize", ResizeSouthEast: "se-resize", ResizeSouthWest: "sw-resize", ResizeWest: "w-resize",
};

// The publish step names the image by its content, so a cached copy never needs revalidation.
// `progress` receives the share of the image received so far, from 0 to 1. The total is the
// published size because a compressed response reports only its encoded length.
export async function startSoloUI(builder, progress) {
  // Keep the response as a browser-managed Blob for the audio worker. The page
  // can still stream compilation while the resource is arriving.
  let image;
  const runtime = await builder.withResourceLoader((type, name, url) => {
    if (type !== "dotnetwasm") return null;
    return fetch(new URL(published.name, url)).then(response => {
      if (!response.ok) throw new Error("WebAssembly download failed: " + response.status);
      let received = 0;
      const arriving = response.clone().body.pipeThrough(new TransformStream({
        transform(chunk, controller) {
          received += chunk.byteLength;
          progress?.(Math.min(1, received / published.bytes));
          controller.enqueue(chunk);
        }
      }));
      image = new Response(arriving, { headers: { "Content-Type": "application/wasm" } }).blob().catch(error => error);
      return response;
    });
  }).create();
  const resource = await image;
  if (resource instanceof Error) throw resource;
  if (!resource) throw new Error("Missing WebAssembly resource");
  await attachSoloUI(runtime, resource);
  return runtime;
}

export async function attachSoloUI(runtime, image) {
  const exports = await runtime.getAssemblyExports("SoloUI.dll");
  const api = exports.SoloUI?.Platform?.Browser?.BrowserInterop;
  if (!api) throw new Error("The managed SoloUI browser exports are unavailable.");
  const decoder = new TextDecoder();
  const retireAudio = await attachBrowserAudio(runtime, image);
  const surfaces = new Map();
  const webViews = new Map();
  const contacts = new Map();
  const hosts = new Set();
  const appearance = matchMedia("(prefers-color-scheme: dark)");
  const lifetime = new AbortController();
  let attached = true;
  let frame = 0;
  let viewChanged = false;
  let timestamp;
  let dayStart = 0, tomorrow = 0, localDay = 0;

  function readLocalDay() {
    const now = Date.now();
    if (now < dayStart || now >= tomorrow) {
      const day = new Date(now);
      // January 1, 1970 is day 719162 on the proleptic Gregorian timeline.
      localDay = Date.UTC(day.getFullYear(), day.getMonth(), day.getDate()) / 86400000 + 719162;
      dayStart = day.setHours(0, 0, 0, 0);
      tomorrow = day.setDate(day.getDate() + 1);
    }
    return localDay;
  }

  let timer = 0;
  let timerAt = Infinity;
  let clipboardEvent = null;
  let clipboardShortcut = null;
  let textDrag = null;
  let retiredDragPointer = null;
  function schedule(delay) {
    if (!attached) return;
    if (delay <= 0) {
      if (!frame) frame = requestAnimationFrame(() => {
        frame = 0;
        if (viewChanged) {
          viewChanged = false;
          for (const surface of surfaces.values()) {
            if (!surface.owner && surface.shown && surface.element.isConnected) {
              viewport(surface, surface.element.getBoundingClientRect(), surface.scale);
            }
          }
        }
        api.Tick();
      });
      return;
    }
    const when = performance.now() + delay;
    if (when >= timerAt) return;
    clearTimeout(timer);
    timerAt = when;
    timer = setTimeout(() => {
      timerAt = Infinity;
      schedule(0);
    }, delay);
  }

  function viewport(surface, rect, scale) {
    if (!rect.width || !rect.height || surface.owner) return;
    const view = window.visualViewport;
    let x = view?.offsetLeft ?? 0, y = view?.offsetTop ?? 0;
    let right = x + (view?.width ?? innerWidth), bottom = y + (view?.height ?? innerHeight);
    if (rect.bottom > y && rect.top < bottom && rect.left < right && rect.right > x) {
      for (let p = surface.host; p && p !== document.body; p = p.parentElement) {
        const style = getComputedStyle(p);
        if (style.overflowX === "visible" && style.overflowY === "visible") continue;
        const clip = p.getBoundingClientRect();
        if (style.overflowX !== "visible") { x = Math.max(x, clip.left); right = Math.min(right, clip.right); }
        if (style.overflowY !== "visible") { y = Math.max(y, clip.top); bottom = Math.min(bottom, clip.bottom); }
      }
    }
    const dx = surface.element.clientWidth * scale / rect.width;
    const dy = surface.element.clientHeight * scale / rect.height;
    let l = Math.floor(Math.max(0, x - rect.left) * dx), t = Math.floor(Math.max(0, y - rect.top) * dy);
    let r = Math.ceil(Math.min(rect.width, right - rect.left) * dx);
    let b = Math.ceil(Math.min(rect.height, bottom - rect.top) * dy);
    if (r <= l || b <= t) l = t = r = b = 0;
    const old = surface.viewport;
    if (old && old.l === l && old.t === t && old.r === r && old.b === b && old.scale === scale) return;
    surface.viewport = { l, t, r, b, scale };
    api.SetViewport(surface.id, l, t, r - l, b - t, scale);
  }

  function size(surface) {
    if (!surface.shown || surface.popup || !surface.element.isConnected) return;
    const { clientWidth: width, clientHeight: height } = surface.element;
    if (!width || !height) return;
    const bounds = surface.element.getBoundingClientRect();
    const density = Math.max(bounds.width / width, bounds.height / height);
    const scale = devicePixelRatio * density;
    viewport(surface, bounds, scale);
    if (width === surface.width && height === surface.height && scale === surface.scale) return;
    Object.assign(surface, { width, height, scale });
    api.Resize(surface.id, width, height, scale);
  }

  function removeEntry(surface) {
    const shelf = surface.entry?.parentNode;
    surface.entry?.remove();
    surface.entry = null;
    if (shelf && !shelf.childElementCount) shelf.remove();
  }

  function showEntry(surface, x, bottom, width, icon) {
    const root = surface.host;
    let shelf = root.querySelector(":scope > [data-soloui-minimized]");
    if (!shelf) {
      shelf = document.createElement("div");
      shelf.dataset.solouiMinimized = "";
      shelf.setAttribute("role","group");
      shelf.setAttribute("aria-label","Minimized windows");
      Object.assign(shelf.style,{position:"absolute", display:"flex", gap:"3px", overflowX:"auto", overflowY:"hidden",
        height:"34px", zIndex:"2147483646", scrollbarWidth:"thin", alignItems:"start"});
      root.append(shelf);
    }
    Object.assign(shelf.style,{left:x+"px",top:Math.max(0,bottom-34)+"px",width:width+"px"});
    if (!surface.entry) {
      const button = surface.entry = document.createElement("button");
      button.type = "button";
      const badge = document.createElement("canvas");
      badge.width = badge.height = 20;
      badge.setAttribute("aria-hidden","true");
      const label = document.createElement("span");
      Object.assign(label.style,{overflow:"hidden",textOverflow:"ellipsis",whiteSpace:"nowrap"});
      Object.assign(button.style,{display:"flex",alignItems:"center",gap:"6px",padding:"3px 10px",height:"29px",
        maxWidth:"180px",minWidth:"86px",flexShrink:0,border:"1px solid #8497ac",borderRadius:"4px",cursor:"pointer",
        color:"#142339",background:"#f3f6fa",font:"13px system-ui"});
      button.append(badge,label);
      button.onclick = () => api.RestoreWindow(surface.id);
      shelf.append(button);
    }
    const badge = surface.entry.firstChild, context = badge.getContext("2d");
    if (icon) {
      const image = context.createImageData(20,20);
      for (let i=0;i<icon.length;i+=4) {
        const a=icon[i+3], factor=a ? 255/a : 0;
        image.data[i]=icon[i+2]*factor; image.data[i+1]=icon[i+1]*factor;
        image.data[i+2]=icon[i]*factor; image.data[i+3]=a;
      }
      context.putImageData(image,0,0);
    } else {
      context.clearRect(0,0,20,20);
      context.fillStyle="#356290"; context.fillRect(1,3,18,14); context.clearRect(3,7,14,8);
    }
    labelEntry(surface);
  }

  function labelEntry(surface) {
    const title = surface.canvas.title || "Window";
    if (surface.entry) {
      surface.entry.lastChild.textContent = title;
      surface.entry.setAttribute("aria-label","Restore " + title);
    }
  }

  function create(id, host, owner, popup, acceptsInput) {
    const element = document.createElement("div");
    element.dataset.solouiSurface = id;
    const canvas = document.createElement("canvas");
    const input = createTextInput();
    input.id = "soloui-text-input-" + id;
    // The raster lives in WebAssembly. This canvas receives uploads and never needs pixel readback.
    const surface = { id, host, owner, popup, acceptsInput, element, canvas, input, context: canvas.getContext("2d"),
      lifetime: new AbortController(), width: 0, height: 0, scale: 0, session: 0, pointer: null, buttons: 0, connected:true };
    if (!surface.context) return false;
    Object.assign(element.style, owner ? { position: "absolute", zIndex: popup ? "3" : "2" }
      : { position: "relative", width: "100%", height: "100%" });
    Object.assign(canvas.style, { display: "block", width: "100%", height: "100%", touchAction: "auto" });
    canvas.tabIndex = acceptsInput && !popup ? 0 : -1;
    if (!acceptsInput) element.style.pointerEvents = "none";
    element.append(canvas, input);
    host.append(element);
    surfaces.set(id, surface);
    if (acceptsInput) {
      wire(surface, api, routeWheel, beginTouch, cancelTouches, dispatchClipboard, clipboardFocusChanged, dispatchKey);
    }
    surface.semantics = attachSemantics(api, surface, dispatchKey);
    if (!popup) {
      surface.observer = new ResizeObserver(() => size(surface));
      surface.observer.observe(element);
      if (!owner) {
        surface.scaleObserver = new MutationObserver(() => {
          for (const current of surfaces.values()) {
            let root = current;
            while (root.owner) root = root.owner;
            if (root === surface) size(current);
          }
        });
        surface.scaleObserver.observe(host, {attributes:true, attributeFilter:["style", "class"]});
      }
    }
    return true;
  }

  function retire(id) {
    const surface = surfaces.get(id);
    if (!surface) return;
    for (const [key, view] of webViews) if (view.owner === id) webRetire(key);
    surfaces.delete(id);
    surface.lifetime.abort();
    surface.semantics?.dispose();
    cancelClipboard(surface);
    surface.documentRequest?.finish(2);
    for (const url of surface.pdfUrls ?? []) URL.revokeObjectURL(url);
    cancelTouches(owner => owner === surface, false);
    if (surface.pointer !== null) releaseCapture(surface.canvas, surface.pointer);
    surface.observer?.disconnect();
    surface.scaleObserver?.disconnect();
    const hadFocus = surface.element.contains(document.activeElement);
    removeEntry(surface);
    surface.element.remove();
    if (!surface.owner) hosts.delete(surface.host);
    if (hadFocus && surface.owner) {
      const owner = surface.owner;
      // The owner of a closing dialog is still inert until its modal scope unwinds.
      queueMicrotask(() => {
        if (document.activeElement === document.body && !owner.canvas.inert) focus(owner);
      });
    }
  }

  function focus(surface) {
    if (!surface?.element.isConnected) return false;
    const target = surface.semanticFocus ?? surface.input;
    target.focus({ preventScroll: true });
    return document.activeElement === target;
  }

  let panSurface;
  function beginTouch(surface, event) {
    const pointer = event.pointerId;
    const windowSurface = showingWindow(surface);
    event.preventDefault();
    // A second finger cancels a drag that a lifted finger is carrying.
    if (textDrag?.touch) cancelTextDrag();
    if (windowSurface.canvas.inert || contacts.has(pointer)) return;
    focus(surface);
    if (surface.lifetime.signal.aborted || windowSurface.canvas.inert) return;
    try {
      surface.canvas.setPointerCapture(pointer);
    } catch (error) {
      if (error.name === "NotFoundError") return;
      throw error;
    }
    panSurface = surface.id;
    contacts.set(pointer, {surface});
    api.Touch(surface.id, 0, pointer, ...localPoint(surface, event));
  }

  function routeTouch(event, phase) {
    const pointer = event.pointerId;
    const contact = contacts.get(pointer);
    if (!contact) return;
    const {surface, panBounds} = contact;
    if (event.type === "lostpointercapture" &&
        ((event.target !== surface.canvas && event.target !== document) || surface.canvas.hasPointerCapture(pointer))) return;
    // Up and cancel implicitly release capture and can then emit lostpointercapture for the same contact.
    if (phase !== 1) contacts.delete(pointer);
    const [x, y] = phase === 3 ? [0, 0] : localPoint(surface, event, panBounds);
    const arrivals = surface.focusArrivals;
    api.Touch(surface.id, phase, pointer, x, y);
    // A keyboard its user dismissed returns when a finger lifts in the field that is still being edited.
    if (phase === 2 && surface.textEnabled && surface.focusArrivals === arrivals &&
        document.activeElement === surface.input) arriveAgain(surface);
  }

  function cancelTouches(matches, deliver = true) {
    for (const [pointer, {surface}] of contacts) {
      if (matches && !matches(surface)) continue;
      contacts.delete(pointer);
      releaseCapture(surface.canvas, pointer);
      if (deliver) api.Touch(surface.id, 3, pointer, 0, 0);
    }
  }

  function beginTextDrag(id) {
    const source = surfaces.get(id);
    if (textDrag || !source ||
        showingWindow(source).canvas.inert || source.element.hidden || !source.element.isConnected) return false;
    // Without a held mouse or pen button the drag continues the one finger that was lifted on this surface.
    const fingers = source.pointer !== null && (source.buttons & 1) ? null
        : [...contacts].filter(([, contact]) => contact.surface === source);
    if (fingers && fingers.length !== 1) return false;
    const pointer = fingers ? fingers[0][0] : source.pointer;
    try {
      source.canvas.setPointerCapture(pointer);
    } catch (error) {
      if (error.name === "NotFoundError" || error.name === "InvalidStateError") return false;
      throw error;
    }
    textDrag = { source, pointer, released: false, touch: fingers !== null };
    if (fingers) {
      contacts.delete(pointer);
      return true;
    }
    // The captured drag and the canvas's ordinary mouse or pen press have separate lifetimes.
    clearOrdinaryPointer(source);
    applyCursor(source, "grabbing");
    return true;
  }

  function endTextDrag(id) {
    const drag = textDrag;
    if (drag?.source.id !== id) return;
    textDrag = null;
    drag.image?.remove();
    if (!drag.released && !drag.touch) retiredDragPointer = drag.pointer;
    const { source, pointer } = drag;
    applyCursor(source, source.cursor ?? "default");
    releaseCapture(source.canvas, pointer);
  }

  function cancelTextDrag() {
    if (textDrag) api.TextDrag(textDrag.source.id, 0, 0, 0, 0, 2);
  }

  function routeTextDrag(event) {
    const pointer = event.pointerId;
    if (event.pointerType === "touch") {
      if (!textDrag?.touch) return;
    } else if (retiredDragPointer === pointer) {
      event.stopPropagation();
      if (event.type === "pointercancel" || (event.type !== "lostpointercapture" && !(event.buttons & 1))) {
        retiredDragPointer = null;
      }
      return;
    }
    const drag = textDrag;
    if (!drag || drag.pointer !== pointer) return;
    if (event.type === "lostpointercapture") {
      if (event.target !== drag.source.canvas || drag.source.canvas.hasPointerCapture(pointer)) return;
    }
    event.stopPropagation();
    const release = !(event.buttons & 1) && event.button === 0 &&
        (event.type === "pointerup" || event.type === "pointermove");
    if (!release && (event.type === "pointercancel" || event.type === "lostpointercapture" || !(event.buttons & 1))) {
      cancelTextDrag();
      return;
    }
    const hit = document.elementFromPoint(event.clientX, event.clientY);
    let target = surfaces.get(Number(hit?.closest?.("[data-soloui-surface]")?.dataset.solouiSurface));
    if (target && !ownsSurfacePointer(target, hit)) target = undefined;
    if (target && showingWindow(target).canvas.inert) target = undefined;
    const [x, y] = target ? localPoint(target, event) : [0, 0];
    if (drag.image) {
      drag.image.hidden = false;
      drag.image.style.transform = "translate(" + event.clientX + "px," + event.clientY + "px)";
    }
    drag.released = release;
    api.TextDrag(drag.source.id, target?.id ?? 0, x, y, modifiers(event), release ? 1 : 0);
  }

  function retireOutsidePress(event) {
    const pointer = event.pointerId;
    for (const surface of surfaces.values()) {
      const { canvas } = surface;
      if (surface.pointer === pointer && canvas !== event.target && !canvas.hasPointerCapture(pointer)) {
        cancelOrdinaryPointer(surface, api);
      }
    }
  }

  function pageSelection(surface) {
    const selection = document.getSelection();
    return selection && !selection.isCollapsed &&
      (!surface.element.contains(selection.anchorNode) || !surface.element.contains(selection.focusNode));
  }

  function dispatchClipboard(surface, event, kind) {
    if (!event.isTrusted || event.defaultPrevented || surfaceForInput(document.activeElement) !== surface ||
        pageSelection(surface)) return;
    if (surface.session || clipboardEvent) { event.preventDefault(); return; }
    let grant = 0;
    if (clipboardShortcut?.kind === kind) {
      const shortcut = clipboardShortcut;
      clipboardShortcut = null;
      if (!shortcut.grant || shortcut.source !== surface.id) return;
      grant = shortcut.grant;
    }
    event.preventDefault();
    const data = event.clipboardData;
    clipboardEvent = { kind, data };
    try {
      let text = null;
      if (kind === 2 && data) {
        try { text = data.getData("text/plain"); } catch { /* The browser refused to read this event. */ }
      }
      api.ClipboardEvent(surface.id, kind, text, grant);
    } finally {
      clipboardEvent = null;
    }
  }

  function dispatchKey(surface, event, down) {
    if (down && (event.key.length !== 1 || event.ctrlKey || event.metaKey)) consumeEditor(surface, api);
    clipboardShortcut = null;
    if (down && event.key === "Escape" && textDrag) {
      event.preventDefault();
      cancelTextDrag();
      return;
    }
    if (event.isComposing || surface.session) return;
    if (event.ctrlKey || event.metaKey) {
      if (["+", "=", "-", "0"].includes(event.key)) return;
      if (/^[acxv]$/i.test(event.key) && pageSelection(surface)) return;
    }
    const kind = down && event.isTrusted && event.ctrlKey !== event.metaKey && !event.altKey && !event.shiftKey &&
        /^[cxv]$/i.test(event.key) ? "cxv".indexOf(event.key.toLowerCase()) : -1;
    if (kind < 0 && (event.key === "Tab" || event.key === "Enter" ||
        event.key === "BrowserBack" || event.key === "BrowserForward" ||
        event.key === "Backspace" || event.key === "Delete" || event.ctrlKey || event.metaKey)) event.preventDefault();
    const physical = keyName(event.code);
    const keypad = event.location === 3 && (/^[0-9+*/.\-]$/.test(event.key) || event.key === "Enter");
    const logical = /^(Shift|Control|Alt|Meta)$/.test(event.key) || keypad ? physical : keyName(event.key);
    const grant = api.KeyEvent(surface.id, logical, physical, down, event.repeat, modifiers(event), kind);
    if (kind < 0 && grant < 0) event.preventDefault();
    if (kind >= 0) {
      clipboardShortcut = { kind, grant, source: surface.id };
      if (!grant) event.preventDefault();
    }
  }

  function surfaceForInput(element) {
    for (const surface of surfaces.values()) {
      if (surface.element.isConnected && (surface.input === element || surface.semanticFocus === element)) return surface;
    }
  }

  function cancelWindowClipboard(owner) {
    for (const surface of surfaces.values()) {
      if (showingWindow(surface) === owner) cancelClipboard(surface);
    }
  }

  function clipboardFocusChanged(surface, relatedTarget) {
    const owner = showingWindow(surface);
    const next = surfaceForInput(relatedTarget);
    if (!next || showingWindow(next) !== owner) cancelWindowClipboard(owner);
    if (textDrag?.source === surface && next !== surface) cancelTextDrag();
  }

  function clipboardRequest(id, text, write, reply) {
    const focused = surfaceForInput(document.activeElement);
    const source = id ? surfaces.get(id) : focused;
    if (!focused || !source) {
      reply(1, "");
      return;
    }
    const owner = showingWindow(source);
    if (owner.canvas.inert || owner !== showingWindow(focused)) {
      reply(1, "");
      return;
    }
    const signal = (source.clipboardLifetime ??= new AbortController()).signal;
    let pending = true;
    const finish = (status, value = "") => {
      if (!pending) return;
      pending = false;
      signal.removeEventListener("abort", cancel);
      reply(status, value);
    };
    const cancel = () => finish(2);
    signal.addEventListener("abort", cancel, { once: true });
    try {
      const clipboard = navigator.clipboard;
      const request = write ? clipboard.writeText(text) : clipboard.readText();
      request.then(value => finish(0, write ? "" : value), () => finish(1));
    } catch {
      finish(1);
    }
  }

  function documentRequest(id, save, name, text, reply) {
    const surface = surfaces.get(id);
    if (!surface?.shown || surface.element.hidden || !surface.element.isConnected ||
        surface.canvas.inert || surface.documentRequest || !navigator.userActivation?.isActive) {
      reply(1, "", "");
      return;
    }
    if (save && typeof window.showSaveFilePicker !== "function") {
      reply(3, "", "");
      return;
    }
    const operation = beginDocumentRequest(surface, reply);
    if (save) {
      void saveDocument(operation, name, text);
    } else {
      try {
        openDocument(operation, surface.element, name);
      } catch {
        operation.finish(1);
      }
    }
  }

  function presentPdf(id, name, download, address, length) {
    const surface = surfaces.get(id);
    if (!surface?.shown || surface.element.hidden || !surface.element.isConnected ||
        surface.canvas.inert || !navigator.userActivation?.isActive) return false;
    const bytes = runtime.localHeapViewU8().slice(address, address + length);
    const url = URL.createObjectURL(new Blob([bytes], { type: "application/pdf" }));
    let viewer = null;
    try {
      if (download) {
        const link = document.createElement("a");
        link.href = url;
        link.download = name;
        link.click();
      } else {
        viewer = window.open("", "_blank");
        if (!viewer) { URL.revokeObjectURL(url); return false; }
        viewer.opener = null;
        viewer.location.replace(url);
      }
      (surface.pdfUrls ??= []).push(url);
      return true;
    } catch {
      URL.revokeObjectURL(url);
      viewer?.close();
      return false;
    }
  }

  function webRetire(id) {
    const view = webViews.get(id);
    if (!view) return;
    webViews.delete(id);
    view.finish?.("");
    view.resources?.abort();
    view.lifetime.abort();
    view.documentLifetime?.abort();
    view.frame.remove();
  }

  function wireWebDocument(view) {
    view.documentLifetime?.abort();
    const doc = view.frame.contentDocument, win = view.frame.contentWindow;
    if (!doc || !win) return;
    const documentLifetime = new AbortController(), signal = documentLifetime.signal;
    view.documentLifetime = documentLifetime;
    view.lifetime.signal.addEventListener("abort", () => documentLifetime.abort(), {signal,once:true});
    // Every actual document owns its input listeners, including reload after a host reconnects.
    doc.addEventListener("click", event => {
      const link = event.target.closest?.("a[href]");
      if (!link || event.defaultPrevented) return;
      event.preventDefault();
      if (link.href.startsWith(imports.webResourceOrigin() + "/")) downloadResource(view.frame, link.href);
    }, {signal});
    doc.addEventListener("submit", event => event.preventDefault(), {signal});
    doc.addEventListener("keydown", event => {
      if (view.reservedKey(keyName(event.key),modifiers(event),event.repeat)) { event.preventDefault(); return; }
      if (event.key !== "Tab" || event.altKey || event.ctrlKey || event.metaKey) return;
      const fields = [...doc.querySelectorAll('a[href],button,input,textarea,select,[tabindex]')]
        .filter(el => !el.disabled && el.tabIndex >= 0 && el.getClientRects().length);
      const current = fields.indexOf(doc.activeElement);
      if ((!fields.length || (event.shiftKey ? current <= 0 : current === fields.length-1)) && view.moveFocus(event.shiftKey)) {
        event.preventDefault();
      }
    }, {signal});
    const entered = () => { api.Activate(view.owner, true); view.focus(true); };
    doc.addEventListener("focusin", entered, {signal});
    win.addEventListener("focus", entered, {signal});
    win.addEventListener("blur", () => view.focus(false), {signal});
  }

  const inspectorReplies = new Map();
  let inspectorRequest = 0;
  const imports = {
    attachInspector(handler) {
      globalThis.soloUIInspector = request => new Promise(resolve => {
        const id = ++inspectorRequest;
        inspectorReplies.set(id, resolve);
        handler(request, id);
      });
    },
    replyInspector(id, result) {
      const resolve = inspectorReplies.get(id);
      inspectorReplies.delete(id);
      resolve?.(result);
    },
    detachInspector() {
      delete globalThis.soloUIInspector;
      for (const resolve of inspectorReplies.values()) resolve('{"ok":false,"error":"StaleTarget","message":"Inspection ended."}');
      inspectorReplies.clear();
    },
    inspectorBounds(id) {
      const surface = surfaces.get(id);
      if (!surface) throw new Error("The inspected showing retired.");
      const b = surface.canvas.getBoundingClientRect();
      return [b.x + scrollX, b.y + scrollY, b.width, b.height];
    },
    webResourceOrigin() { return new URL("./soloui-resource/files", import.meta.url).href; },
    webCreate(id, owner, focus, moveFocus, reservedKey) {
      const surface = surfaces.get(owner);
      if (!surface) throw new Error("The document owner is unavailable.");
      const frame = document.createElement("iframe");
      frame.title = "Embedded document";
      Object.assign(frame.style, {position:"absolute", border:"0", display:"none", zIndex:"1"});
      const view = {frame, owner, focus, moveFocus, reservedKey, lifetime:new AbortController()};
      webViews.set(id, view);
      frame.addEventListener("load", () => wireWebDocument(view), {signal:view.lifetime.signal});
      surface.element.append(frame);
    },
    webAttach(id, owner) {
      const view = webViews.get(id), surface = surfaces.get(owner);
      if (!view) return;
      view.owner = owner;
      if (surface) surface.element.append(view.frame);
      else view.frame.remove();
    },
    webPlace(id, x, y, width, height, cx, cy, cw, ch, visible, input) {
      const view = webViews.get(id);
      if (!view) return;
      Object.assign(view.frame.style, {left:x+"px", top:y+"px", width:width+"px", height:height+"px",
        display:visible?"block":"none", pointerEvents:input?"auto":"none",
        clipPath:`inset(${Math.max(0,cy-y)}px ${Math.max(0,x+width-cx-cw)}px ${Math.max(0,y+height-cy-ch)}px ${Math.max(0,cx-x)}px)`});
      view.frame.inert = !input;
    },
    async webLoad(id, html, resources) {
      const view = webViews.get(id);
      if (!view) return Promise.resolve("");
      view.finish?.("");
      view.resources?.abort();
      const controller = view.resources = new AbortController();
      const address = resources ? await resourceDocument(api, id, view.frame, html, controller.signal) : null;
      if (controller.signal.aborted) return "";
      return new Promise(resolve => {
        let done = false;
        const loaded = () => {
          if (done) return;
          done = true;
          view.finish = null;
          resolve(view.frame.contentDocument?.title ?? "");
        };
        view.finish = value => { if (done) return; done=true; view.frame.removeEventListener("load",loaded); resolve(value); };
        view.frame.addEventListener("load", loaded, {once:true});
        if (address) {
          view.frame.src = address;
          view.frame.removeAttribute("srcdoc");
        } else {
          view.frame.srcdoc = html;
        }
      });
    },
    webScript(id, source) {
      try { return {success:true,value:JSON.stringify(webViews.get(id)?.frame.contentWindow.eval(source)) ?? "null"}; }
      catch (error) { return {success:false,error:String(error.message ?? error)}; }
    },
    webFocus(id, focused) {
      const view = webViews.get(id);
      if (focused) view?.frame.contentWindow?.focus();
      else view?.frame.blur();
    },
    webRetire,
    scheduleDescriptions(id) {
      const surface = surfaces.get(id);
      if (!surface) return;
      // Read the latest tree once after paint, even if several scrolls coalesce.
      const publish = () => {
        if (!surface.lifetime.signal.aborted && surfaces.get(id) === surface) api.PublishDescriptions(id);
      };
      if (window.requestIdleCallback) window.requestIdleCallback(publish, {timeout:100});
      else requestAnimationFrame(() => setTimeout(publish, 0));
    },
    settleEditor(id) {
      const surface = surfaces.get(id);
      if (!surface) return;
      clearTimeout(surface.editorTimer);
      surface.editorTimer = setTimeout(() => consumeEditor(surface, api), 50);
    },
    descriptions(id, address, length) {
      const bytes = runtime.localHeapViewU8().subarray(address, address + length);
      surfaces.get(id)?.semantics?.update(JSON.parse(decoder.decode(bytes)));
    },
    editorRevision(id, revision) {
      const surface = surfaces.get(id);
      if (!surface) return;
      surface.editorRevision = revision;
      if (!surface.editorTimer) surface.semantics?.refreshEditor();
    },
    isAttached: () => attached,
    isDark: () => appearance.matches,
    localDay: readLocalDay,
    cultureReady(duration) {
      performance.measure("SoloUI.applicationCulture", {end: performance.now(), duration});
    },
    cultureName(tag, language) {
      if (!tag) return "Invariant Language (Invariant Country)";
      const names = new Intl.DisplayNames(language || "en", {type:"language", languageDisplay:"standard"});
      return names.of(tag);
    },
    numberSymbols() {
      const formatter = new Intl.NumberFormat(undefined, {signDisplay:"always",useGrouping:true});
      const parts = formatter.formatToParts(-1234567.8);
      const part = type => parts.find(p => p.type === type)?.value;
      const positive = formatter.formatToParts(1).find(p => p.type === "plusSign")?.value;
      const percent = new Intl.NumberFormat(undefined,{style:"percent"}).formatToParts(1);
      const leading = percent.findIndex(p=>p.type==="percentSign") < percent.findIndex(p=>p.type==="integer");
      const space = percent.some(p=>p.type==="literal" && /\s/.test(p.value));
      const digits = Array.from({length:10},(_,i)=>formatter.formatToParts(i).find(p=>p.type==="integer").value);
      return [part("decimal"), part("group"), part("minusSign"), positive,
        percent.find(p=>p.type==="percentSign").value, leading ? (space?3:2) : (space?0:1), ...digits].join("\u001f");
    },
    shortTimestamp(milliseconds) {
      timestamp ??= new Intl.DateTimeFormat(undefined, {
        calendar:"gregory",dateStyle:"short",timeStyle:"short",timeZone:"UTC"
      });
      return timestamp.format(milliseconds);
    },
    calendarNames() {
      const locale = new Intl.Locale(new Intl.DateTimeFormat().resolvedOptions().locale);
      const week = locale.getWeekInfo?.() ?? locale.weekInfo;
      const names = [week ? week.firstDay % 7 : -1];
      const list = (type, style, count) => {
        const formatter = new Intl.DateTimeFormat(locale,{calendar:"gregory",timeZone:"UTC",[type]:style});
        for(let i=0;i<count;i++) names.push(formatter.format(Date.UTC(2023,type==="month"?i:0,type==="month"?1:i+1)));
      };
      list("weekday","short",7);
      list("month","long",12);
      list("month","short",12);
      const era = new Intl.DateTimeFormat(locale,{calendar:"gregory",timeZone:"UTC",era:"short",year:"numeric"});
      names.push(era.formatToParts(Date.UTC(2023,0,1)).find(p=>p.type==="era")?.value ?? "");
      return names.join("\u001f");
    },
    shortDatePattern(locale) {
      try {
        // Single digit month and day reveal padding. Use the host's short
        // order and punctuation, with a full year for the civil timeline.
        const format = new Intl.DateTimeFormat(locale || undefined, {
          calendar: "gregory", dateStyle: "short", numberingSystem: "latn", timeZone: "UTC"
        });
        let pattern = "";
        for (const {type, value} of format.formatToParts(Date.UTC(2006, 1, 3))) {
          switch (type) {
            case "year": pattern += "yyyy"; break;
            case "month": pattern += value.length === 2 ? "MM" : "M"; break;
            case "day": pattern += value.length === 2 ? "dd" : "d"; break;
            case "literal":
              for (const c of value) pattern += "\\" + c;
              break;
            default: return "";
          }
        }
        return pattern;
      } catch (error) {
        if (error instanceof RangeError) return "";
        throw error;
      }
    },
    reserve(id, element) {
      const host = document.getElementById(element);
      if (!host?.isConnected || hosts.has(host) || !host.clientWidth || !host.clientHeight) return false;
      if (!create(id, host, null, false, true)) return false;
      hosts.add(host);
      return true;
    },
    attach(id, ownerId, popup, acceptsInput) {
      const owner = surfaces.get(ownerId);
      return !!owner && create(id, owner.element, owner, popup, acceptsInput);
    },
    show(id, title, width, height) {
      const surface = surfaces.get(id);
      surface.shown = true;
      surface.element.hidden = false;
      surface.canvas.title = title;
      if (surface.owner) {
        // The described window inside is the one dialog a reader meets; the element around it stays unnamed.
        Object.assign(surface.element.style,{boxShadow:"0 6px 23px #0004",outline:"1px solid #73869b"});
        return;
      }
      size(surface);
    },
    visible(id, value) {
      const surface = surfaces.get(id);
      surface.element.hidden = !value;
      if (!value) {
        surface.documentRequest?.finish(2);
        if (textDrag?.source === surface) cancelTextDrag();
      }
    },
    title(id, value) {
      const surface = surfaces.get(id);
      surface.canvas.title = value;
      labelEntry(surface);
    },
    stackWindow(id, index) { surfaces.get(id).element.style.zIndex = String(10 + index); },
    placeWindow(id, x, y, width, height, visible, slot, left, bottom, available, icon) {
      const surface = surfaces.get(id);
      if (slot >= 0) showEntry(surface, left, bottom, available, icon);
      else removeEntry(surface);
      surface.element.hidden = !visible;
      Object.assign(surface.element.style, {left:x+"px", top:y+"px", width:width+"px", height:height+"px"});
      Object.assign(surface, {width,height,scale:surface.host === surface.owner.element ? surface.owner.scale : 0});
    },
    place(id, x, y, width, height) {
      const surface = surfaces.get(id);
      Object.assign(surface.element.style, { left: x + "px", top: y + "px", width: width + "px", height: height + "px" });
      Object.assign(surface, { width, height });
    },
    block(id, value) {
      const surface = surfaces.get(id);
      surface.canvas.inert = value;
      if (surface.semanticRoot) surface.semanticRoot.inert = value;
      surface.input.inert = value;
      if (!value) return;
      cancelWindowClipboard(surface);
      if (textDrag && showingWindow(textDrag.source) === surface) cancelTextDrag();
      // The managed modal transition settles gestures for this window and its popups.
      cancelTouches(showing => showingWindow(showing) === surface, false);
    },
    modal: (id, value) => { surfaces.get(id).element.style.boxShadow = value ? "0 6px 32px #0006" : ""; },
    focus: id => focus(surfaces.get(id)),
    cursor(id, cursor) {
      const surface = surfaces.get(id);
      surface.cursor = cursors[cursor] ?? "default";
      if (textDrag?.source !== surface) applyCursor(surface, surface.cursor);
    },
    capture(id, value) {
      const surface = surfaces.get(id);
      if (surface.pointer === null) return;
      const { canvas, pointer } = surface;
      if (value) canvas.setPointerCapture(pointer);
      else releaseCapture(canvas, pointer);
    },
    beginTextDrag,
    touchLifted() { navigator.vibrate?.(10); },
    dragImage(width, height, address, x, y, scale) {
      if (!textDrag) return;
      const canvas = document.createElement("canvas");
      const context = canvas.getContext("2d");
      paint({canvas, context}, width, height, runtime.localHeapViewU8(), address, 0, 0, width, height);
      canvas.hidden = true;
      canvas.setAttribute("aria-hidden", "true");
      Object.assign(canvas.style, {position:"fixed", pointerEvents:"none", zIndex:2147483647, opacity:0.8,
        left:-x/scale+"px", top:-y/scale+"px", width:width/scale+"px", height:height/scale+"px"});
      textDrag.image = canvas;
      document.body.append(canvas);
    },
    endTextDrag,
    textDragEffect(id, accepted) {
      if (textDrag?.source.id === id) applyCursor(textDrag.source, accepted ? "copy" : "not-allowed");
    },
    textState(id, enabled, password, x, y, contentFocus) {
      const surface = surfaces.get(id);
      surface.textEnabled = enabled;
      if (surface.contentFocus !== contentFocus) {
        surface.contentFocus = contentFocus;
        cancelClipboard(surface);
      }
      if (!enabled) { surface.session = 0; surface.input.value = ""; }
      const input = surface.input;
      input.style.left = x + "px";
      input.style.top = y + "px";
      surface.caretX = x;
      surface.caretY = y;
      input.autocapitalize = password ? "none" : "sentences";
      const mode = enabled ? "text" : "none";
      if (input.inputMode !== mode) {
        input.inputMode = mode;
        if (document.activeElement === input) arriveAgain(surface);
      }
    },
    scrollParent(id, dx, dy, unit, touch) {
      const surface = surfaces.get(id);
      if (!surface || (touch && panSurface !== id)) return 0;
      // Once the page moves under a captured finger, keep measuring that pan in its original frame.
      if (touch) for (const contact of contacts.values()) {
        if (contact.surface === surface) contact.panBounds ??= surface.canvas.getBoundingClientRect();
      }
      let moved = 0;
      const rect = surface.element.getBoundingClientRect();
      const line = parseFloat(getComputedStyle(surface.element).lineHeight) || 16;
      let x = dx * (unit === 0 ? line : unit === 2 ? innerWidth : rect.width / surface.width);
      let y = dy * (unit === 0 ? line : unit === 2 ? innerHeight : rect.height / surface.height);
      // Only partial wheel consumption and claimed touch pans need manual chaining.
      for (let node = surface.element.parentElement; node && node !== document.scrollingElement; node = node.parentElement) {
        const style = getComputedStyle(node);
        const left = node.scrollLeft, top = node.scrollTop;
        const canX = /^(auto|scroll)$/.test(style.overflowX) && node.scrollWidth > node.clientWidth;
        const canY = /^(auto|scroll)$/.test(style.overflowY) && node.scrollHeight > node.clientHeight;
        if (!canX && !canY) continue;
        node.scrollBy({left:canX ? x : 0, top:canY ? y : 0, behavior:"instant"});
        if (node.scrollLeft !== left) moved |= 1;
        if (node.scrollTop !== top) moved |= 2;
        x = canX && style.overscrollBehaviorX !== "auto" ? 0 : x - (node.scrollLeft - left);
        y = canY && style.overscrollBehaviorY !== "auto" ? 0 : y - (node.scrollTop - top);
        if (!x && !y) return moved;
      }
      const left = window.scrollX, top = window.scrollY;
      window.scrollBy({left:x, top:y, behavior:"instant"});
      return moved | (left !== window.scrollX ? 1 : 0) | (top !== window.scrollY ? 2 : 0);
    },
    fillBytes: (address, length, value) => {
      const start = address >>> 0;
      runtime.localHeapViewU8().fill(value, start, start + length);
    },
    paint: (id, width, height, address, x, y, w, h) =>
      paint(surfaces.get(id), width, height, runtime.localHeapViewU8(), address, x, y, w, h),
    schedule,
    retire,
    clipboardRequest,
    documentRequest,
    presentPdf,
    offerClipboardEvent(text) {
      if (!clipboardEvent?.data || clipboardEvent.kind === 2) return false;
      try {
        clipboardEvent.data.setData("text/plain", text);
        return true;
      } catch {
        return false;
      }
    },
    detach() {
      attached = false;
      lifetime.abort();
      cancelAnimationFrame(frame);
      clearTimeout(timer);
      try { retireAudio(); }
      finally { for (const id of surfaces.keys()) retire(id); }
    },
    openUrl(url) {
      if (!attached || !navigator.userActivation?.isActive) return false;
      let page;
      try {
        page = window.open("about:blank", "_blank");
        if (!page || page.closed) return false;
        page.opener = null;
        page.location.replace(url);
        return true;
      } catch {
        try { page?.close(); } catch { /* The browser already owns or retired the context. */ }
        return false;
      }
    },
  };
  runtime.setModuleImports("soloui-browser", imports);
  const signal = lifetime.signal;
  const routeWheel = createWheelInput(api,signal,imports.scrollParent);
  const changed = () => { viewChanged = true; schedule(0); };
  const resetLocalDay = () => { tomorrow = 0; };
  window.addEventListener("scroll", changed, { signal, capture:true, passive:true });
  window.visualViewport?.addEventListener("resize", changed, { signal });
  window.visualViewport?.addEventListener("scroll", changed, { signal, passive:true });
  window.addEventListener("focus", resetLocalDay, { signal });
  window.addEventListener("timezonechange", resetLocalDay, { signal });
  document.addEventListener("visibilitychange", resetLocalDay, { signal });
  const connections = new MutationObserver(() => {
    for (const surface of surfaces.values()) {
      const connected = surface.element.isConnected;
      if (connected === surface.connected) continue;
      surface.connected = connected;
      if (connected) surface.semantics = attachSemantics(api, surface, dispatchKey);
      else { surface.semantics?.dispose(); surface.semantics = null; }
      api.SemanticConnection(surface.id, connected);
    }
  });
  connections.observe(document, {childList:true,subtree:true});
  signal.addEventListener("abort", () => connections.disconnect(), {once:true});
  try {
    appearance.addEventListener("change", () => api.SetAppearance(appearance.matches), { signal });
    window.addEventListener("resize", () => {
      for (const surface of surfaces.values()) size(surface);
    }, { signal });
    // Firefox can send copy to the DOM selection container instead of the focused label.
    // Editors handle their event at the input, before it bubbles to the document.
    for (const [name, kind] of Object.entries({ copy: 0, cut: 1, paste: 2 })) {
      document.addEventListener(name, event => {
        const surface = surfaceForInput(document.activeElement);
        if (surface && document.activeElement !== surface.input) dispatchClipboard(surface, event, kind);
      }, { signal });
    }
    const stopPagePan = () => { panSurface = null; };
    for (const name of ["keydown", "wheel", "pointerdown"]) {
      document.addEventListener(name, stopPagePan, {signal, capture:true, passive:true});
    }
    const losePageFocus = () => {
      stopPagePan();
      clipboardShortcut = null;
      cancelTextDrag();
      for (const surface of surfaces.values()) cancelClipboard(surface);
      cancelTouches();
    };
    window.addEventListener("blur", losePageFocus, { signal });
    document.addEventListener("visibilitychange", () => {
      if (document.hidden) losePageFocus();
    }, { signal });
    for (const [name, phase] of Object.entries({ pointermove: 1, pointerup: 2, pointercancel: 3, lostpointercapture: 3 })) {
      document.addEventListener(name, event => {
        if (contacts.has(event.pointerId)) routeTouch(event, phase);
        else if (event.pointerType === "touch") routeTextDrag(event);
        else {
          routeTextDrag(event);
          if ((phase === 2 && event.buttons === 0) || name === "pointercancel") retireOutsidePress(event);
        }
      }, { capture: true, signal });
    }
    document.addEventListener("pointerdown", e => {
      clipboardShortcut = null;
      const owner = surfaceForInput(document.activeElement);
      if (owner) consumeEditor(owner, api);
      // A press keeps the word being composed, as it does in a native field, and the keyboard starts afresh.
      if (owner?.session) arriveAgain(owner);
      if (e.pointerType !== "touch" && retiredDragPointer === e.pointerId) retiredDragPointer = null;
      for (const surface of surfaces.values()) {
        if (surface.element.contains(e.target)) return;
      }
      api.OutsidePointer();
    }, { capture: true, signal });
  } catch (error) {
    attached = false;
    lifetime.abort();
    retireAudio();
    throw error;
  }
}

function beginDocumentRequest(surface, reply) {
  const lifetime = new AbortController();
  const operation = {
    get pending() { return reply !== null; },
    signal: lifetime.signal,
    finish(status, name = "", text = "") {
      if (!reply) return;
      const complete = reply;
      reply = null;
      surface.documentRequest = null;
      surface = null;
      lifetime.abort();
      if (status !== 0) operation.abortWrite?.();
      operation.abortWrite = null;
      complete(status, name, text);
    }
  };
  surface.documentRequest = operation;
  return operation;
}

function openDocument(operation, owner, accept) {
  const picker = document.createElement("input");
  picker.type = "file";
  picker.accept = accept;
  picker.hidden = true;
  const signal = operation.signal;
  signal.addEventListener("abort", () => picker.remove(), { once: true });
  picker.addEventListener("cancel", () => operation.finish(2), { signal, once: true });
  picker.addEventListener("change", async () => {
    const file = picker.files?.[0];
    if (!file) {
      operation.finish(2);
      return;
    }
    try {
      const bytes = await file.arrayBuffer();
      if (operation.pending) {
        operation.finish(0, file.name, new TextDecoder("utf-8", { fatal: true }).decode(bytes));
      }
    } catch {
      operation.finish(1);
    }
  }, { signal, once: true });
  owner.append(picker);
  picker.showPicker();
}

async function saveDocument(operation, name, text) {
  let handle;
  try {
    handle = await window.showSaveFilePicker({ suggestedName: name });
  } catch (error) {
    operation.finish(error?.name === "AbortError" ? 2 : 1);
    return;
  }
  if (!operation.pending) return;
  try {
    const writable = await handle.createWritable();
    if (!operation.pending) {
      abortDocumentWrite(writable);
      return;
    }
    operation.abortWrite = () => abortDocumentWrite(writable);
    await writable.write(text);
    if (!operation.pending) return;
    await writable.close();
    operation.finish(0);
  } catch {
    operation.finish(1);
  }
}

function abortDocumentWrite(writable) {
  try {
    void writable.abort().catch(() => {});
  } catch {
    // Closing or already retired.
  }
}

function cancelClipboard(surface) {
  const lifetime = surface.clipboardLifetime;
  surface.clipboardLifetime = null;
  lifetime?.abort();
}

function showingWindow(surface) {
  while (surface.popup) surface = surface.owner;
  return surface;
}

function ownsSurfacePointer(surface, target) {
  return surface.acceptsInput && target?.closest?.("[data-soloui-surface]") === surface.element &&
    (target === surface.canvas || surface.semanticRoot?.contains(target));
}

function applyCursor(surface, cursor) {
  for (const element of [surface.canvas, surface.semanticRoot]) {
    if (!element) continue;
    element.style.cursor = cursor;
    // Rejected cursor declarations leave the previous value in place.
    if (cursor === "grabbing" && element.style.cursor !== cursor) element.style.cursor = "move";
  }
}

function releaseCapture(canvas, pointer) {
  if (canvas.hasPointerCapture(pointer)) canvas.releasePointerCapture(pointer);
}

function clearOrdinaryPointer(surface) {
  surface.pointer = null;
  surface.buttons = 0;
}

function cancelOrdinaryPointer(surface, api) {
  clearOrdinaryPointer(surface);
  api.CaptureLost(surface.id);
}

function localPoint(surface, event, bounds = surface.canvas.getBoundingClientRect()) {
  return [(event.clientX - bounds.left) * surface.width / bounds.width,
    (event.clientY - bounds.top) * surface.height / bounds.height];
}

function modifiers(e) {
  return Number(e.shiftKey) | Number(e.ctrlKey) << 1 | Number(e.altKey) << 2 | Number(e.metaKey) << 3;
}

const keyNames = { '-': 'Minus', '=': 'Equal', '[': 'LeftBracket', ']': 'RightBracket', '\\': 'Backslash',
  ';': 'Semicolon', "'": 'Apostrophe', '`': 'Grave', ',': 'Comma', '.': 'Period', '/': 'Slash',
  BracketLeft: 'LeftBracket', BracketRight: 'RightBracket', Quote: 'Apostrophe', Backquote: 'Grave',
  AudioVolumeMute: 'VolumeMute', AudioVolumeDown: 'VolumeDown', AudioVolumeUp: 'VolumeUp',
  MediaTrackNext: 'MediaNextTrack', MediaTrackPrevious: 'MediaPreviousTrack' };

function keyName(key) {
  if (/^Key[A-Z]$/.test(key)) return key.slice(3);
  if (key.startsWith("Arrow")) return key.slice(5);
  if (key === " ") return "Space";
  if (/^[a-z]$/i.test(key)) return key.toUpperCase();
  if (/^[0-9]$/.test(key)) return "Digit" + key;
  const modifier = /^(Shift|Control|Alt|Meta)(Left|Right)$/.exec(key);
  if (modifier) return modifier[2] + modifier[1];
  if (keyNames[key]) return keyNames[key];
  return key;
}

// A phone reads the keyboard kind, and raises its keyboard, when focus arrives, so focus arrives again; nothing else
// sees it leave.
function arriveAgain(surface) {
  surface.focusArrivals = (surface.focusArrivals ?? 0) + 1;
  surface.movingInput = true;
  try {
    surface.input.blur();
    surface.endComposition();
    surface.input.focus({ preventScroll: true });
  } finally { surface.movingInput = false; }
}

function createTextInput() {
  const input = document.createElement("textarea");
  // A phone zooms the page onto a focused field whose text is smaller than 16 pixels.
  Object.assign(input.style, {position:"absolute", opacity:"0", width:"1px", height:"1px",
    padding:"0", pointerEvents:"none", resize:"none", fontSize:"16px"});
  // The element holds keyboard focus for the whole surface; an on-screen keyboard is asked for only while text is edited.
  input.inputMode = "none";
  input.tabIndex = -1;
  input.spellcheck = false;
  input.autocomplete = "off";
  input.wrap = "off";
  input.setAttribute("aria-hidden", "true");
  return input;
}

// DOM wheel events carry neither a device identity nor a finger-up phase. Keep the browser's own
// deceleration when present. Only a rapid pixel stream ending at speed needs a release estimate.
function createWheelInput(api, signal, scrollParent) {
  // Convert once at the host boundary. HTML scrolling and direct finger tracking stay native.
  const sensitivity = .7;
  let gesture, pending, frame, release, passiveHost, declined;
  const reset = () => {
    clearTimeout(release);
    cancelAnimationFrame(frame);
    passiveHost?.(false);
    passiveHost = pending = gesture = declined = null;
  };
  function deliver(g, dx, dy, inertial) {
    if (g.surface) {
      if (!g.surface.element.isConnected || g.surface.lifetime.signal.aborted) return false;
      const result = api.WheelPixels(g.surface.id, g.x, g.y, dx, dy, g.mods, inertial);
      if (result) return result === 2;
      return scrollParent(g.surface.id, dx, dy, 1, false) !== 0;
    }
    const left = scrollX, top = scrollY;
    window.scrollBy({left:dx,top:dy,behavior:"instant"});
    return scrollX !== left || scrollY !== top;
  }
  function flush() {
    if (!pending) return;
    const {g,dx,dy} = pending;
    pending = null;
    deliver(g,dx,dy,g.native);
  }
  function interrupt() {
    flush();
    reset();
  }
  function end() {
    flush();
    const g = gesture;
    // A native fling is authoritative, even if the last deltas are large or constant.
    // Engines without WheelEvent.momentum expose neither finger lift nor a phase.
    // Preserve a falling tail and only supply a continuation for an abrupt stop.
    passiveHost?.(false);
    passiveHost = null;
    if (!g || g.native || g.count < 3 || (g.falling >= 3 && g.speed < g.peak * .6) ||
        performance.now()-g.received > 200) {
      reset();
      return;
    }
    api.ReleaseWheel(g.vx,g.vy,g.travelX,g.travelY);
    g.released = true;
    let previous = performance.now();
    const advance = timestamp => {
      if (gesture !== g) return;
      // Queued callbacks can have almost identical timestamps even when a synchronous
      // control paint took several milliseconds. The document uses the compositor clock.
      const now = g.surface ? performance.now() : timestamp;
      const seconds = Math.min((now-previous)/1000,1/30);
      if (seconds > 0) {
        previous = now;
        const dx = api.AdvanceWheel(true,seconds), dy = api.AdvanceWheel(false,seconds);
        if ((!dx && !dy) || !deliver(g,dx,dy,true)) { reset(); return; }
      }
      frame = requestAnimationFrame(advance);
    };
    frame = requestAnimationFrame(advance);
  }
  function sample(e, surface, x, y, dx, dy) {
    const now = e.timeStamp;
    const mods = modifiers(e);
    let g = gesture;
    if (!g || g.released || g.surface !== surface || now-g.last > 90 || g.mods !== mods ||
        g.dy*dy < 0 || g.dx*dx < 0) {
      interrupt();
      gesture = g = {surface,mods,last:now,count:0,vx:0,vy:0,travelX:0,travelY:0,peak:0,falling:0,speed:0};
    }
    g.native ||= e.momentum === true;
    const dt = now-g.last;
    const speed = Math.hypot(dx,dy);
    if (dt > 0) {
      const weight = g.count === 1 ? 1 : .4;
      g.vx += weight * (1000*dx/Math.max(4,dt)-g.vx);
      g.vy += weight * (1000*dy/Math.max(4,dt)-g.vy);
    }
    g.falling = speed < g.speed ? g.falling+1 : speed === g.speed ? g.falling : 0;
    g.peak = Math.max(g.peak,speed);
    g.speed = speed;
    g.travelX += Math.abs(dx);
    g.travelY += Math.abs(dy);
    // A browser may queue wheel input. Use its timestamps for speed, receipt time for
    // detecting a suspended tab so dispatch latency does not erase a real release.
    g.received = performance.now();
    g.last = now;
    g.x = x;
    g.y = y;
    g.dx = dx;
    g.dy = dy;
    g.count++;
    clearTimeout(release);
    release = setTimeout(end,80);
    return g;
  }
  const precise = e => !!api.WheelPixels && e.deltaMode === 0 && !e.ctrlKey && !e.metaKey && !e.altKey && !e.shiftKey &&
    Math.max(Math.abs(e.deltaX),Math.abs(e.deltaY)) <= 48;
  // Only a page explicitly using SoloUI for document momentum delegates its release. Native
  // scrolling, zoom and nested HTML scrolling keep their normal event handling.
  window.addEventListener("wheel", e => {
    if (e.defaultPrevented) return;
    if (!precise(e) || !document.documentElement.hasAttribute("data-soloui-momentum")) { interrupt(); return; }
    for (let node=e.target; node && node!==document.scrollingElement; node=node.parentElement) {
      if (node.scrollHeight > node.clientHeight && /^(auto|scroll)$/.test(getComputedStyle(node).overflowY)) {
        interrupt();
        return;
      }
    }
    const listener = declined?.event === e ? declined.passive : null;
    sample(e,null,0,0,e.deltaX,e.deltaY);
    if (listener) {
      passiveHost?.(false);
      passiveHost=listener;
      passiveHost(true);
    }
    declined=null;
  }, {signal,passive:true});
  for (const name of ["pointerdown","keydown","touchstart"]) {
    window.addEventListener(name,interrupt,{signal,capture:true,passive:true});
  }
  window.addEventListener("blur",reset,{signal});
  document.addEventListener("visibilitychange",reset,{signal});
  signal.addEventListener("abort",reset,{once:true});
  return (surface, e, passive) => {
    const [x,y] = localPoint(surface,e);
    const unit = [1,0,2][e.deltaMode] ?? 1;
    let dx=e.deltaX*sensitivity, dy=e.deltaY*sensitivity;
    if (e.shiftKey && !dx) { dx=dy; dy=0; }
    if (unit===1) {
      const rect=surface.element.getBoundingClientRect();
      if (rect.width && rect.height) { dx*=surface.width/rect.width; dy*=surface.height/rect.height; }
    }
    if (!precise(e)) {
      interrupt();
      const handled = unit === 1 && e.momentum && api.WheelPixels
        ? api.WheelPixels(surface.id,x,y,dx,dy,modifiers(e),true)
        : api.Wheel(surface.id,x,y,dx,dy,unit,modifiers(e));
      if (handled) e.preventDefault();
      return;
    }
    // The first event is routed synchronously. Coalesce only confirmed scrolling, preserving
    // the sum of fractional deltas. Discrete actions still see each individual event.
    const g = gesture;
    if (g?.surface===surface && !g.released && e.timeStamp-g.last <= 80 && g.mods===modifiers(e) &&
        g.dx*dx>=0 && g.dy*dy>=0 && g.x===x && g.y===y) {
      if (e.momentum && !g.native) flush();
      sample(e,surface,x,y,dx,dy);
      if (!pending) { pending={g,dx:0,dy:0}; frame=requestAnimationFrame(flush); }
      pending.dx+=dx;
      pending.dy+=dy;
      e.preventDefault();
      return;
    }
    if (g?.surface) flush();
    const result = api.WheelPixels(surface.id,x,y,dx,dy,modifiers(e),e.momentum === true);
    if (result) e.preventDefault();
    if (result===2) sample(e,surface,x,y,dx,dy);
    else if (result===1) interrupt();
    else if (document.documentElement.hasAttribute("data-soloui-momentum")) {
      declined={event:e,passive};
    } else {
      interrupt();
    }
  };
}

function wire(surface, api, routeWheel, beginTouch, cancelTouches, dispatchClipboard, clipboardFocusChanged, dispatchKey) {
  const { canvas, lifetime, id } = surface;
  const pointerHost = surface.element;
  const ownsPointer = event => ownsSurfacePointer(surface, event.target);
  const signal = lifetime.signal;
  canvas.addEventListener("focus", () => surface.input.focus({ preventScroll: true }), { signal });
  wireTextInput(surface, api, cancelTouches, dispatchClipboard, clipboardFocusChanged, dispatchKey);

  pointerHost.addEventListener("touchstart", event => {
    if (!ownsPointer(event)) return;
    for (const touch of event.changedTouches) {
      if (api.ClaimsTouch(id, ...localPoint(surface, touch))) { event.preventDefault(); break; }
    }
  }, {signal, passive:false});
  const kinds = { pointerenter: 0, pointerleave: 1, pointermove: 2, pointerdown: 3, pointerup: 4 };
  for (const [event, kind] of Object.entries(kinds)) {
    pointerHost.addEventListener(event, e => {
      // Enter and leave do not bubble. Their target is the host itself, unlike ordinary pointer events.
      if (kind <= 1 ? !surface.acceptsInput || e.target !== pointerHost : !ownsPointer(e)) return;
      if (e.pointerType === "touch") {
        if (kind === 3) beginTouch(surface, e);
        return;
      }
      if (surface.pointer !== null && surface.pointer !== e.pointerId) {
        if (kind !== 3 || canvas.hasPointerCapture(surface.pointer)) return;
        cancelOrdinaryPointer(surface, api);
      }
      if (kind === 3) {
        surface.pointer = e.pointerId;
        surface.input.focus({ preventScroll: true });
        e.preventDefault();
      }
      const [x, y] = localPoint(surface, e);
      const buttons = (e.buttons & ~6) | ((e.buttons & 2) << 1) | ((e.buttons & 4) >> 1);
      const outside = x < 0 || y < 0 || x >= surface.width || y >= surface.height;
      const device = e.pointerType === "mouse" ? 1 : 0;
      const changed = surface.buttons ^ buttons;
      const edge = kind === 2 && surface.pointer === e.pointerId && changed !== 0;
      // DOM pointermove carries the intermediate down and up edges of a multi-button press.
      const actualKind = edge ? (buttons & changed ? 3 : 4) : kind;
      surface.buttons = buttons;
      api.Pointer(id, actualKind, x, y, e.button + 1, buttons, modifiers(e), device, outside);
      if (surface.pointer === e.pointerId) {
        if (kind === 4 && buttons === 0) clearOrdinaryPointer(surface);
        else if (kind === 1 && !canvas.hasPointerCapture(e.pointerId)) cancelOrdinaryPointer(surface, api);
      }
    }, { signal });
  }
  const cancelPointer = e => {
    if (e.pointerType === "touch" || surface.pointer !== e.pointerId) return;
    cancelOrdinaryPointer(surface, api);
  };
  canvas.addEventListener("lostpointercapture", cancelPointer, { signal });
  canvas.addEventListener("pointercancel", cancelPointer, { signal });
  pointerHost.addEventListener("contextmenu", e => { if (ownsPointer(e)) e.preventDefault(); }, { signal });
  pointerHost.addEventListener("auxclick", e => {
    if (ownsPointer(e) && (e.button === 3 || e.button === 4)) e.preventDefault();
  }, { signal });
  const wheel = e => {
    if (!ownsPointer(e) || e.ctrlKey || e.metaKey || e.defaultPrevented || !e.cancelable) return;
    routeWheel(surface,e,passive);
  };
  const passive = enabled => {
    pointerHost.removeEventListener("wheel",wheel);
    if (!enabled && !signal.aborted) pointerHost.addEventListener("wheel",wheel,{signal,passive:false});
  };
  passive(false);

}

// Keep the native draft until an input operation needs a snapshot or the edit burst settles.
function consumeEditor(surface, api) {
  if (!surface.editorTimer) return;
  clearTimeout(surface.editorTimer);
  surface.editorTimer = 0;
  if (surface.lifetime.signal.aborted) return;
  api.ConsumeEditor(surface.id);
  surface.semantics?.refreshEditor();
}

// A changed recipient retires the old DOM endpoint.
function wireTextInput(surface, api, cancelTouches, dispatchClipboard, clipboardFocusChanged, dispatchKey) {
  const {input, id} = surface;
  const lifetime = new AbortController(), signal = lifetime.signal;
  surface.inputLifetime = lifetime;
  surface.lifetime.signal.addEventListener("abort", () => lifetime.abort(), {signal,once:true});
  input.addEventListener("focus", () => { if (!surface.movingInput) api.Activate(id, true); }, { signal });
  input.addEventListener("blur", e => {
    if (surface.movingInput) return;
    consumeEditor(surface, api);
    clipboardFocusChanged(surface, e.relatedTarget);
    surface.endComposition();
    input.value = "";
    if (!surface.element.contains(e.relatedTarget)) {
      cancelTouches(owner => owner === surface);
      api.Activate(id, false);
    }
  }, { signal });
  for (const type of ["keydown", "keyup"]) {
    input.addEventListener(type, event => { selectEditor(); dispatchKey(surface, event, type === "keydown"); }, { signal });
  }
  for (const [name, kind] of Object.entries({ copy: 0, cut: 1, paste: 2 })) {
    input.addEventListener(name, event => {
      consumeEditor(surface, api);
      selectEditor();
      dispatchClipboard(surface, event, kind);
    }, { signal });
  }
  function selectEditor() {
    if (surface.editorTimer) {
      if (input.selectionStart === surface.pendingStart && input.selectionEnd === surface.pendingEnd) return;
      const {selectionStart, selectionEnd, selectionDirection} = input;
      consumeEditor(surface, api);
      if (surface.input !== input) return;
      input.setSelectionRange(selectionStart, selectionEnd, selectionDirection);
    }
    const data = surface.semanticEditor?.semantic;
    if (!data?.editRevision || surface.session || input.value !== surface.editorValue) return;
    const raw = surface.editorDocumentValue ?? "";
    const caret = textOffset(raw,input.selectionDirection === "backward" ? input.selectionStart : input.selectionEnd,true);
    const anchor = textOffset(raw,input.selectionDirection === "backward" ? input.selectionEnd : input.selectionStart,true);
    const base = data.editOffset ?? 0;
    const local = index => Math.min(raw.length, Math.max(0, index - base));
    if (caret === local(data.editCaret) && anchor === local(data.editAnchor)) return;
    // An unchanged clipped anchor continues to refer to the real selection endpoint.
    const absoluteAnchor = anchor === local(data.editAnchor) && anchor !== caret ? data.editAnchor : base + anchor;
    api.SelectText(id, data.id, data.editRevision, absoluteAnchor, base + caret);
  }
  input.addEventListener("select", selectEditor, {signal});
  input.addEventListener("compositionstart", () => {
    consumeEditor(surface, api);
    selectEditor();
    surface.session = api.BeginComposition(id);
    const data = surface.semanticEditor?.semantic, before = input.value;
    surface.composing = { before, start: input.selectionStart, end: input.selectionEnd, removed: 0,
      // Only a field that mirrors an addressable document lets the keyboard compose over text it already holds.
      document: data && surface.editorRevision && !data.password && before === surface.editorValue ?
        { raw: surface.editorDocumentValue ?? before, base: data.editOffset ?? 0 } : null };
  }, { signal });
  // A phone keyboard composes over the word at the caret, and any input method may replace text around it, so the
  // composition is what the field's text shows changed since it began, never the event's own text.
  function compose(end) {
    const session = surface.session, c = surface.composing, text = input.value;
    if (!session) return;
    const changed = changedRange(c.before, text);
    if (changed.start < changed.end || changed.start < changed.nextEnd) {
      c.start = Math.min(c.start, changed.start);
      c.end = Math.max(c.end, changed.end);
    }
    const composed = text.slice(c.start, text.length - (c.before.length - c.end));
    const caret = Math.min(composed.length, Math.max(0, input.selectionEnd - c.start));
    let at = -1, length = 0;
    if (c.document) {
      const first = textOffset(c.document.raw, c.start, true), span = textOffset(c.document.raw, c.end, true) - first;
      at = c.document.base + first;
      length = span - c.removed;
      c.removed = span;
    }
    if (end) {
      surface.session = 0;
      if (!c.document) input.value = "";
    }
    api.Composition(id, session, composed, end, caret, at, length);
  }
  surface.endComposition = () => compose(true);
  input.addEventListener("compositionend", surface.endComposition, { signal });
  input.addEventListener("input", e => {
    if (surface.session) { compose(false); return; }
    if (e.isComposing) return;
    const text = input.value;
    const deferred = /composition|insertFromPaste|deleteByCut/i.test(e.inputType);
    if (surface.semanticEditor && surface.textEnabled && !surface.editorRevision && !surface.semanticEditor.semantic.password) {
      if (!deferred && e.data) api.Text(id,e.data);
      if (!surface.editorTimer) surface.semantics?.refreshEditor();
      return;
    }
    if (surface.semanticEditor && surface.editorRevision && !surface.semanticEditor.semantic.password &&
        !deferred) {
      const before = surface.editorValue ?? "";
      let {start, end, nextEnd} = changedRange(before, text);
      const raw = surface.editorDocumentValue ?? before;
      const first = textOffset(raw,start,true), last = textOffset(raw,end,true);
      const data = surface.semanticEditor.semantic, base = data.editOffset ?? 0;
      let from = base + first, to = base + last;
      const low = Math.min(data.editAnchor,data.editCaret), high = Math.max(data.editAnchor,data.editCaret);
      const clipped = low < base || high > base + raw.length;
      if (clipped && !surface.editorTimer) {
        // A replacement of the projected selection replaces its entire document range.
        // Use the projected edges, since a diff can consume matching replacement characters.
        const a = textOffset(raw, Math.max(0,low-base), false);
        const b = textOffset(raw, Math.min(raw.length,high-base), false);
        if (text.startsWith(before.slice(0,a)) && text.endsWith(before.slice(b))) {
          start = a;
          nextEnd = text.length - (before.length - b);
          from = low;
          to = high;
        }
      }
      api.ReplaceText(id, surface.editorRevision, from, to-from, text.slice(start, nextEnd));
      if ((clipped || text.length > 2048) && surface.editorTimer) consumeEditor(surface, api);
      if (surface.editorTimer) {
        surface.pendingStart = input.selectionStart;
        surface.pendingEnd = input.selectionEnd;
        surface.editorValue = text;
        surface.editorDocumentValue = raw.slice(0, first) + text.slice(start, nextEnd) + raw.slice(last);
      }
      if (!surface.editorTimer) surface.semantics.refreshEditor();
      return;
    }
    if (surface.semanticEditor && !surface.semanticEditor.semantic.password && !deferred) {
      void api.SemanticAction(id, surface.semanticEditor.semantic.id, 8, text, false)
        .finally(() => surface.semantics?.refreshEditor());
      return;
    }
    if (surface.semanticEditor && !surface.semanticEditor.semantic.password) {
      surface.semantics?.refreshEditor();
      return;
    }
    input.value = "";
    if (text && !deferred) api.Text(id, text);
  }, { signal });
  input.addEventListener("beforeinput", e => {
    selectEditor();
    if (/^(historyUndo|historyRedo|insertFromPaste|deleteByCut)/.test(e.inputType)) e.preventDefault();
  }, { signal });
}

// The smallest range of the old text, and its end in the new one, outside which the two agree.
function changedRange(before, text) {
  let start = 0, end = before.length, nextEnd = text.length;
  while (start < end && start < nextEnd && before[start] === text[start]) start++;
  while (end > start && nextEnd > start && before[end-1] === text[nextEnd-1]) { end--; nextEnd--; }
  if (splitsPair(before,start) || splitsPair(text,start)) start--;
  if (splitsPair(before,end) || splitsPair(text,nextEnd)) { end++; nextEnd++; }
  return {start, end, nextEnd};
}

function splitsPair(text, index) {
  return index > 0 && index < text.length && text.charCodeAt(index-1) >= 0xd800 && text.charCodeAt(index-1) <= 0xdbff &&
    text.charCodeAt(index) >= 0xdc00 && text.charCodeAt(index) <= 0xdfff;
}
