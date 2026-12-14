import { dotnet } from "./_framework/dotnet.js";
import { attachSoloUI } from "./soloui-browser.js";

const mount = document.getElementById("mount");
const unmount = document.getElementById("unmount");
const theme = document.getElementById("theme");
const status = document.getElementById("status");
const audioStatus = document.getElementById("audio-status");
const audioButtons = ["play-cue", "play-tone", "stop-tone"].map(id => document.getElementById(id));
const runtime = await dotnet.withMainAssembly("SoloUI.BrowserConsumer").create();
await attachSoloUI(runtime);
await runtime.runMain();
const exports = await runtime.getAssemblyExports("SoloUI.BrowserConsumer.dll");
const app = exports.BrowserConsumer.Program;
let audioAvailable = false;

async function open() {
  status.textContent = app.Mount("order");
  mount.disabled = !status.textContent;
  unmount.disabled = true;
  if (mount.disabled) {
    audioStatus.textContent = await app.PrepareAudio();
    audioAvailable = !audioStatus.textContent;
    for (const button of audioButtons) button.disabled = !audioAvailable;
    unmount.disabled = false;
  }
}

mount.addEventListener("click", open);
theme.addEventListener("change", () => app.SetTheme(theme.value));
unmount.addEventListener("click", async () => {
  for (const button of audioButtons) button.disabled = true;
  if (await app.Unmount()) {
    mount.disabled = false;
    unmount.disabled = true;
    audioAvailable = false;
    audioStatus.textContent = "";
  } else {
    for (const button of audioButtons) button.disabled = !audioAvailable;
  }
});
for (const [index, action] of ["PlayCue", "PlayTrack", "StopTrack"].entries()) {
  audioButtons[index].addEventListener("click", async () => { audioStatus.textContent = await app[action](); });
}
window.addEventListener("pagehide", e => { if (!e.persisted) app.Shutdown(); });
app.SetTheme(theme.value);
open();
