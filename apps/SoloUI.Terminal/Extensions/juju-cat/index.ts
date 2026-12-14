import type { ExtensionContext, Result } from "soloterm";
import { Image, Panel } from "dotnet:SoloUI.Controls";

const fill = 15;
const frames = Array.from({ length: 8 }, (_, index) => `frame-${index}.png`);

function requireSuccess<T>(result: Result<T>): T {
  if (!result.ok) throw new Error(result.message);
  return result.value;
}

export function activate(context: ExtensionContext): void {
  context.ui.addTab({
    id: "juju-cat",
    title: "Juju Cat",
    open: "onEnable",
    async create(view) {
      const cat = new Image({ dock: fill });
      const scene = new Panel({ backColor: "#101D43", children: [cat] });
      let frame = 0;

      view.onActivityChanged(async () => {
        requireSuccess(await view.setImage(cat, frames[frame]));
      });
      const animation = view.every(110, async () => {
        const next = (frame + 1) % frames.length;
        requireSuccess(await view.setImage(cat, frames[next]));
        frame = next;
      });
      requireSuccess(await animation.ready);
      requireSuccess(await view.playAudio("music.mp3", { loop: true, whileActive: true }));
      return scene;
    },
  });
}
