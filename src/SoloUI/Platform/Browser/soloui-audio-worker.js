import { openAudioFramePort } from "./soloui-audio.js";

const boot = await new Promise(resolve => addEventListener("message", event => resolve(event.data), { once: true }));
const { dotnet } = await import(boot.runtimeUrl);
if (boot.image) {
  dotnet.withResourceLoader(type => type === "dotnetwasm" ? Promise.resolve(new Response(boot.image)) : null);
}
const runtime = await dotnet.create();
const exports = await runtime.getAssemblyExports("SoloUI.dll");
const audio = exports.SoloUI.Platform.Browser.BrowserAudioWorker;
const routes = new Map();
const opening = new Map();
let stopped = false;
let lastClosed;

function close(id, notify = true) {
  const pending = opening.get(id);
  opening.delete(id);
  pending?.(0);
  const route = routes.get(id);
  routes.delete(id);
  if (route) {
    lastClosed = { id, frames: route.confirmed };
    route.close();
  }
  if (notify && (pending || route)) postMessage({ closeRoute: id });
}

async function open(id) {
  if (stopped) return 0;
  return new Promise(resolve => {
    opening.set(id, resolve);
    postMessage({ openRoute: id });
  });
}

function receiveRoute({ route, port, result }) {
  const pending = opening.get(route);
  opening.delete(route);
  if (!pending) {
    port?.close();
    return;
  }
  if (port) routes.set(route, openAudioFramePort(port, () => close(route)));
  pending(result);
}

runtime.setModuleImports("soloui-audio-worker", {
  post: callback => queueMicrotask(callback),
  reportError: error => postMessage({ error }),
  reportClip: (clip, played, error) => postMessage({ clip, played, error }),
  reportPlayer: (player, snapshot) => postMessage({ playerStatus: player, snapshot }),
  requestInput: (input, request, frames, seek) => postMessage({ inputRead: input, readRequest: request, frames, seek }),
  cancelInput: (input, request) => postMessage({ inputCancel: input, readRequest: request }),
});
runtime.setModuleImports("soloui-audio", {
  hasOutput: () => !stopped,
  hasMedia: () => false,
  hasWorker: () => false,
  open,
  start: id => routes.get(id)?.start() ?? false,
  wait: (id, request, minimum, watermark) => routes.get(id)?.wait(request, minimum, watermark) ?? Promise.resolve(-1),
  cancelWait: (id, request) => routes.get(id)?.cancelWait(request),
  writable: id => routes.get(id)?.writable() ?? -1,
  lastConfirmed: id => routes.get(id)?.confirmed ?? (lastClosed?.id === id ? lastClosed.frames : 0),
  write: (id, samples, frames) => routes.get(id)?.write(samples, frames) ?? false,
  close,
});

audio.Start();
audio.SetGain(boot.gain ?? 1);
addEventListener("message", async ({ data }) => {
  if (data.route) {
    receiveRoute(data);
    return;
  }
  if (data.closedRoute) {
    close(data.closedRoute, false);
    return;
  }
  if (data.inputReply) {
    if (!stopped) audio.ReceiveInput(data.inputReply, data.samples, data.value, data.error, data.message);
    return;
  }
  try {
    const response = { request: data.request };
    switch (data.command) {
      case "clip":
        response.error = await audio.PlayClip(data.clip, data.bytes, data.rate, data.channels, data.gain);
        break;
      case "stopClip":
        audio.StopClip(data.clip);
        break;
      case "gain":
        audio.SetGain(data.gain);
        break;
      case "playerOpen":
        response.opened = audio.OpenPlayer(data.player);
        break;
      case "playerLoadStream":
        response.reply = await audio.LoadStreamPlayer(data.player, data.operation, data.address);
        break;
      case "playerLoadEncoded":
        response.reply = await audio.LoadEncodedPlayer(data.player, data.operation, data.data, data.repeat);
        break;
      case "playerLoadPcm":
        response.reply = await audio.LoadPcmPlayer(data.player, data.operation, data.input, data.rate, data.channels,
          data.duration, data.canSeek);
        break;
      case "playerRun":
        response.reply = await audio.RunPlayer(data.player, data.operation, data.action, data.value);
        break;
      case "playerChange":
        audio.ChangePlayer(data.player, data.action, data.value);
        break;
      case "playerCancel":
        audio.CancelPlayer(data.player, data.operation);
        break;
      case "playerClose":
        await audio.ClosePlayer(data.player);
        break;
      case "stop":
        stopped = true;
        audio.Stop();
        for (const id of opening.keys()) close(id);
        for (const id of routes.keys()) close(id);
        break;
      default:
        response.error = "Unknown audio worker command.";
        break;
    }
    postMessage(response);
  } catch (error) {
    postMessage({ request: data.request, error: String(error) });
  }
});
postMessage({ ready: true });
