import { Button, GroupBox, Label, ProgressBar, ScrollView, Slider, StackPanel, TextArea } from "dotnet:SoloUI.Controls";
import type { ControlSubscription, ExtensionContext, Result } from "soloterm";

export function activate(ctx: ExtensionContext): void {
  ctx.ui.addTab({
    id: "authoring-workbench",
    title: "Authoring Workbench",
    create() {
      const position = new Slider({ minimum: 0, maximum: 100, value: 25, smallChange: 5 });
      const bar = new ProgressBar({ value: 0.25 });
      const percentage = new Label({ text: "Progress: 25%" });
      position.onValueChanged(async ({ value }) => {
        await bar.set({ value: value / 100 });
        await percentage.set({ text: `Progress: ${value}%` });
      });
      const progress = new GroupBox({ text: "Progress preview",
        children: [new StackPanel({ spacing: 6, children: [position, bar, percentage] })] });

      const note = new GroupBox({ text: "Temporary note" });
      const count = new Label({ text: "No note open" });
      let editor: TextArea | undefined;
      let edits: ControlSubscription | undefined;

      function action(text: string, run: () => Promise<void>) {
        const button = new Button({ text });
        button.onClick(run);
        return button;
      }
      async function report(result: Result<unknown>): Promise<boolean> {
        if (result.ok) return true;
        await count.set({ text: result.message });
        return false;
      }
      const edit = action("Edit note", async () => {
        if (!editor) {
          const area = new TextArea({ placeholder: "Write a temporary note", visibleLines: 4 });
          if (!await report(await note.setChildren([area]))) {
            await area.dispose();
            return;
          }
          editor = area;
          edits = area.onTextChanged(async ({ text }) => {
            await count.set({ text: `${text.length} characters` });
          });
          if (!await report(await edits.ready)) return;
          await count.set({ text: "0 characters" });
        }
        await report(await editor.focus());
      });
      const remove = action("Close note", async () => {
        if (!editor) return;
        edits?.dispose();
        if (!await report(await editor.dispose())) return;
        editor = undefined;
        edits = undefined;
        await count.set({ text: "No note open" });
        await report(await edit.focus());
      });
      return new ScrollView({ children: [new StackPanel({ spacing: 10,
        padding: { left: 12, top: 12, right: 12, bottom: 12 }, children: [progress,
          new StackPanel({ orientation: "horizontal", spacing: 8, children: [edit, remove] }), note, count] })] });
    },
  });
}
