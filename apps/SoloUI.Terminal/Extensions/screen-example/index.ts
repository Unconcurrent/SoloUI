import { Button, Label, StackPanel, defineCommand } from "soloterm";
import type { ExtensionContext, GraphemeEdit, TerminalGridPaint } from "soloterm";
export async function activate(ctx: ExtensionContext) {
  const windows = await ctx.windows();
  const window = windows.find(item => item.active) ?? windows[0];
  const tab = window?.tabs.find(item => item.selected);
  const pane = tab?.panes.find(item => item.active) ?? tab?.panes[0];
  if (!pane) throw new Error("Open a terminal pane before loading this example.");
  let parsedRevision = 0, controlEnd = 0, edited = false;
  let prepared: { edit: GraphemeEdit, paint: TerminalGridPaint, controlEnd: number } | undefined;
  let signal: () => void = () => {};
  const firstPaint = new Promise<void>(resolve => { signal = resolve; });
  await pane.onControlSequence(event => {
    if (event.family === "csi" && event.final === 109 && event.disposition === "handled" &&
        event.parameters?.split(";").includes("31")) controlEnd = event.end;
  });
  await pane.screen.onUpdated(event => {
    if (event.cause === "output") parsedRevision = event.revision;
  });
  await pane.screen.onAfterPaint(async paint => {
    if (edited || !paint.liveEnd || parsedRevision !== paint.revision || !controlEnd) return;
    const read = await pane.screen.read();
    if (!read.ok || read.value.revision !== paint.revision) return;
    const row = read.value.rows.findIndex(value => value.text === "SCREEN-e\u0301界-END");
    if (row === -1) return;
    const cell = read.value.rows[row].graphemes.find(value => value.text === "e\u0301");
    if (cell) {
      prepared = { paint, controlEnd, edit: { expectedRevision: paint.revision, alternate: paint.alternate,
        row, column: cell.column, expected: cell.text, replacement: "a\u0301" } };
      signal();
    }
  });
  ctx.commands.register(defineCommand<null, unknown>({
    id: "inspect", title: "Inspect the painted marker", decodeArgs: () => null,
    run() { return { ok: true, value: prepared ?? null }; }
  }));
  ctx.commands.register(defineCommand<null, unknown>({
    id: "await-paint", title: "Wait for the painted marker", decodeArgs: () => null,
    async run() { await firstPaint; return { ok: true, value: prepared! }; }
  }));
  const edit = defineCommand<null, number>({
    id: "edit", title: "Edit the painted marker", decodeArgs: () => null,
    async run() {
      if (!prepared) throw new Error("The marker has not painted.");
      const edit = edited ? { ...prepared.edit, expected: "a\u0301", replacement: "o\u0301" } : prepared.edit;
      const result = await pane.screen.replaceGrapheme(edit);
      if (result.ok) edited = true;
      return result;
    }
  });
  ctx.commands.register(edit);
  ctx.ui.addSettingsPage({
    id: "screen-example",
    title: "Screen Example",
    create() {
      const status = new Label({ text: "Replace the accented letter in the selected screen marker." });
      const apply = new Button({ text: "Replace marker" });
      apply.onClick(async () => {
        if (!prepared) {
          await status.set({ text: "Print and select the screen marker in the original pane first." });
          return;
        }
        const result = await ctx.commands.run(edit, null);
        await status.set({ text: result.ok ? "Marker replaced. Close Settings and Copy the selection." : result.message });
      });
      return new StackPanel({ children: [apply, status] });
    },
  });
}
