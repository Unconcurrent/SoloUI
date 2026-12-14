import { createAudioWorker } from "./soloui-audio-worker-host.js";
import { createAudioPlayers } from "./soloui-audio-players.js";

const framesPerBlock = 480;
const queueLimit = 4;

export function openAudioFramePort(port, onTimeout) {
  const available = Array.from({ length: queueLimit }, () => new Float32Array(framesPerBlock * 2));
  let inFlight = 0;
  let consumed = 0;
  let started = false;
  let wait;
  let progress = performance.now();

  const writable = () => available.length * framesPerBlock;
  const ready = (minimum, watermark) => minimum > 0 && writable() >= minimum ||
    consumed >= watermark || minimum === 0 && watermark === Infinity;
  const settle = result => {
    const pending = wait;
    wait = null;
    pending?.resolve(result);
  };

  port.onmessage = ({ data }) => {
    inFlight--;
    consumed += data.frames;
    available.push(data.buffer);
    progress = performance.now();
    if (wait && ready(wait.minimum, wait.watermark)) settle(consumed);
  };
  const watchdog = setInterval(() => {
    if (started && inFlight && performance.now() - progress >= 3000) onTimeout();
  }, 1000);

  return {
    writable,
    get confirmed() { return consumed; },
    start() {
      started = true;
      progress = performance.now();
      port.postMessage({ start: true });
      return true;
    },
    wait(request, minimum, watermark) {
      if (ready(minimum, watermark)) return Promise.resolve(consumed);
      return new Promise(resolve => { wait = { request, minimum, watermark, resolve }; });
    },
    cancelWait(request) {
      if (wait?.request === request) settle(consumed);
    },
    write(samples, frames) {
      const buffer = available.pop();
      if (!buffer) return false;
      samples.copyTo(new Uint8Array(buffer.buffer, 0, frames * 2 * Float32Array.BYTES_PER_ELEMENT));
      if (!inFlight) progress = performance.now();
      inFlight++;
      port.postMessage({ buffer, frames }, [buffer.buffer]);
      return true;
    },
    close() {
      clearInterval(watchdog);
      settle(-1);
      port.onmessage = null;
      port.close();
    },
  };
}

export async function attachBrowserAudio(runtime, image) {
  const exports = await runtime.getAssemblyExports("SoloUI.dll");
  const api = exports.SoloUI?.Platform?.Browser?.BrowserAudio;
  const lifetime = new AbortController();
  const hasOutput = () => !lifetime.signal.aborted && globalThis.isSecureContext === true &&
    typeof globalThis.AudioContext === "function" && typeof globalThis.AudioWorkletNode === "function" &&
    "audioWorklet" in AudioContext.prototype;
  const hasMedia = () => !lifetime.signal.aborted && typeof navigator.mediaSession?.setActionHandler === "function";

  async function bounded(operation) {
    let timer;
    try {
      return await Promise.race([
        operation,
        new Promise((_, reject) => { timer = setTimeout(() => reject(new Error("Web Audio did not advance.")), 3000); }),
      ]);
    } finally {
      clearTimeout(timer);
    }
  }

  let context;
  let ready;
  let resuming;
  let requested = false;
  const opening = new Map();
  const routes = new Map();
  let lastClosed;
  let mediaOpen = false;
  let mediaIdentity;
  let worker;
  let workerMode = typeof globalThis.Worker === "function" ? undefined : "page";
  let overallGain = 1;
  const admittingClips = new Map();
  const handlers = new Map();

  function activate(event) {
    if (!requested || !event.isTrusted || !navigator.userActivation?.isActive) return;
    resumeContext();
  }

  function resumeContext() {
    if (!hasOutput()) return;
    try {
      if (!context || context.state === "closed") {
        context = new AudioContext({ sampleRate: 48000 });
        ready = undefined;
      }
      if (context.state === "suspended") resuming = context.resume().catch(() => {});
    } catch {
      // Capability refusal is returned through open().
    }
  }

  const gestureOptions = { capture: true, signal: lifetime.signal };
  window.addEventListener("pointerup", activate, gestureOptions);
  window.addEventListener("pointerdown", activate, gestureOptions);
  window.addEventListener("keydown", activate, gestureOptions);

  function prepareContext() {
    requested = true;
    if (navigator.userActivation?.isActive && context?.state !== "running") resumeContext();
  }

  async function makeNode(signal) {
    await bounded(resuming);
    if (signal.aborted) return { result: 0 };
    if (!context || context.state !== "running") return { result: -1 };
    if (!context.audioWorklet || context.sampleRate !== 48000) return { result: 0 };
    const owner = context;
    ready ??= owner.audioWorklet.addModule(new URL("./soloui-audio-worklet.js", import.meta.url)).catch(error => {
      if (context === owner) ready = undefined;
      throw error;
    });
    // Loading the module depends on the network. Only an active audio stream has a progress deadline.
    let cancel;
    const canceled = new Promise(resolve => { cancel = () => resolve(); });
    signal.addEventListener("abort", cancel, { once: true });
    try { await Promise.race([ready, canceled]); }
    finally { signal.removeEventListener("abort", cancel); }
    if (signal.aborted || context !== owner) return { result: 0 };
    if (owner.state !== "running") return { result: -1 };
    const node = new AudioWorkletNode(owner, "soloui-output", {
      numberOfInputs: 0,
      numberOfOutputs: 1,
      outputChannelCount: [2],
    });
    node.connect(owner.destination);
    return { node, context: owner };
  }

  async function open(id) {
    if (!hasOutput()) return 0;
    prepareContext();
    const request = new AbortController();
    opening.set(id, request);
    try {
      const route = await makeNode(request.signal);
      const { node } = route;
      if (!node) return route.result;
      route.frames = openAudioFramePort(node.port, () => close(id));
      route.suspend = () => { if (route.context.state !== "running") close(id); };
      route.context.addEventListener("statechange", route.suspend);
      node.onprocessorerror = () => close(id);
      routes.set(id, route);
      return id;
    } catch {
      return 0;
    } finally {
      opening.delete(id);
    }
  }

  async function openWorkerRoute(token, lost) {
    try {
      const route = await makeNode(token);
      if (!route.node) return route;
      const { node, context: owner } = route;
      const pipe = new MessageChannel();
      const unavailable = () => { if (owner.state !== "running") lost(); };
      token.addEventListener("abort", () => {
        owner.removeEventListener("statechange", unavailable);
        node.onprocessorerror = null;
        node.port.close();
        node.disconnect();
      }, { once: true });
      owner.addEventListener("statechange", unavailable);
      node.onprocessorerror = lost;
      node.port.postMessage({ framePort: pipe.port1 }, [pipe.port1]);
      return { port: pipe.port2 };
    } catch {
      return { result: 0 };
    }
  }

  const hasWorker = () => hasOutput() && workerMode !== "page" &&
    (workerMode === "worker" || typeof globalThis.Worker === "function");
  const playerBridge = createAudioPlayers(ensureWorker, prepareWorkerPlayback, () => workerMode === "page", api);
  const workerEvents = {
    ...playerBridge.events,
    ready() { workerMode = "worker"; },
    stopped(owner) {
      if (worker === owner && !workerMode) workerMode = "page";
      playerBridge.events.stopped(owner);
    },
  };

  function ensureWorker() {
    if (!hasWorker()) {
      if (!workerMode) workerMode = "page";
      return null;
    }
    if (!worker || worker.retired) {
      try { worker = createAudioWorker(openWorkerRoute, api.ReceiveClip, overallGain, workerEvents, image); }
      catch {
        if (!workerMode) workerMode = "page";
        return null;
      }
    }
    return worker;
  }

  async function prepareWorkerPlayback() {
    prepareContext();
    await bounded(resuming);
    return !lifetime.signal.aborted && context?.state === "running";
  }

  async function workerClip(clip, bytes, rate, channels, gain) {
    if (!hasWorker()) return -2;
    prepareContext();
    const request = { cancelled: false, worker: null };
    admittingClips.set(clip, request);
    try {
      await bounded(resuming);
      if (request.cancelled || lifetime.signal.aborted) return 0;
      if (context?.state !== "running") return -1;
      const owner = ensureWorker();
      if (!owner) return workerMode === "page" ? -2 : 0;
      request.worker = owner;
      const pcm = new Uint8Array(bytes);
      const reply = await owner.send({ command: "clip", clip, bytes: pcm, rate, channels, gain }, [pcm.buffer]);
      return reply.unavailable ? (workerMode === "page" ? -2 : 0) : reply.error ? 0 : 1;
    } finally {
      admittingClips.delete(clip);
    }
  }

  function workerStop(clip) {
    const request = admittingClips.get(clip);
    if (request) request.cancelled = true;
    const owner = request ? request.worker : worker;
    owner?.send({ command: "stopClip", clip }).catch(() => {});
  }

  function workerGain(gain) {
    if (overallGain === gain) return;
    overallGain = gain;
    worker?.send({ command: "gain", gain }).catch(() => {});
  }

  function retireWorker() {
    worker?.dispose();
    worker = undefined;
  }

  const writable = id => routes.get(id)?.frames.writable() ?? -1;
  const lastConfirmed = id => routes.get(id)?.frames.confirmed ?? (lastClosed?.id === id ? lastClosed.frames : 0);

  function wait(id, request, minimum, watermark) {
    const route = routes.get(id);
    if (!route || route.context.state !== "running") return Promise.resolve(-1);
    return route.frames.wait(request, minimum, watermark);
  }

  function cancelWait(id, request) {
    routes.get(id)?.frames.cancelWait(request);
  }

  function start(id) {
    const route = routes.get(id);
    return route?.context.state === "running" && route.frames.start();
  }

  function write(id, samples, frames) {
    return routes.get(id)?.frames.write(samples, frames) ?? false;
  }

  function close(id) {
    opening.get(id)?.abort();
    opening.delete(id);
    const route = routes.get(id);
    if (!route) return;
    routes.delete(id);
    lastClosed = { id, frames: route.frames.confirmed };
    route.context.removeEventListener("statechange", route.suspend);
    route.frames.close();
    route.node.onprocessorerror = null;
    route.node.disconnect();
  }

  function action(name, actionId, position = () => 0) {
    try {
      navigator.mediaSession.setActionHandler(name, null);
      handlers.set(name, { actionId, position, handler: null });
      return actionId;
    } catch {
      return 0;
    }
  }

  function openMedia() {
    if (!hasMedia()) return -1;
    mediaOpen = true;
    return action("play", 1) | action("pause", 2) | action("stop", 4) |
      action("seekto", 8, details => details.seekTime ?? 0) |
      action("nexttrack", 16) | action("previoustrack", 32);
  }

  function metadataFields() {
    return mediaOpen && typeof globalThis.MediaMetadata === "function" ? 15 : 0;
  }

  function updateMedia(state, position, duration, canSeek, title, artist, album, artwork, item, actions) {
    if (!mediaOpen) return;
    const changedItem = mediaIdentity !== item;
    const active = state !== 0;
    for (const [name, entry] of handlers) {
      const enabled = active && (actions & entry.actionId) !== 0 && (entry.actionId !== 8 || canSeek);
      if (enabled === Boolean(entry.handler) && (!enabled || !changedItem)) continue;
      const handler = enabled ? details => {
        if (mediaOpen && entry.handler === handler) api.ReceiveMediaAction(entry.actionId, entry.position(details), item);
      } : null;
      navigator.mediaSession.setActionHandler(name, handler);
      entry.handler = handler;
    }
    if (changedItem) {
      mediaIdentity = item;
      if (globalThis.MediaMetadata) {
        navigator.mediaSession.metadata = active ? new MediaMetadata({
          title: title ?? "", artist: artist ?? "", album: album ?? "", artwork: artwork ? [{ src: artwork }] : [],
        }) : null;
      }
    }
    navigator.mediaSession.playbackState = !active ? "none" : state === 2 ? "playing" : "paused";
    if (typeof navigator.mediaSession.setPositionState === "function") {
      if (canSeek && duration > 0 && Number.isFinite(duration)) {
        navigator.mediaSession.setPositionState({ duration, position: Math.min(position, duration), playbackRate: 1 });
      } else {
        navigator.mediaSession.setPositionState();
      }
    }
  }

  function closeMedia() {
    if (!mediaOpen) return;
    mediaOpen = false;
    mediaIdentity = undefined;
    navigator.mediaSession.metadata = null;
    navigator.mediaSession.playbackState = "none";
    navigator.mediaSession.setPositionState?.();
    for (const [name, entry] of handlers) {
      entry.handler = null;
      navigator.mediaSession.setActionHandler(name, null);
    }
    handlers.clear();
  }

  runtime.setModuleImports("soloui-audio", { hasOutput, hasMedia, open, start, wait, cancelWait, writable, lastConfirmed, write, close,
    openMedia, metadataFields, updateMedia, closeMedia, hasWorker, workerClip, workerStop, workerGain, retireWorker,
    ...playerBridge.methods });

  return () => {
    if (lifetime.signal.aborted) return;
    lifetime.abort();
    retireWorker();
    for (const request of opening.values()) request.abort();
    opening.clear();
    for (const id of routes.keys()) close(id);
    try { closeMedia(); }
    finally { if (context?.state !== "closed") context?.close().catch(() => {}); }
  };
}
