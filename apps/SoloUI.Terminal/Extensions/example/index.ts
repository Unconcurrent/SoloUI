import { Button, Label, StackPanel, defineCommand } from "soloterm";
import type { ExtensionContext } from "soloterm";
import { notificationTitle } from "./text";

export function activate(ctx: ExtensionContext): void {
  const show = defineCommand<string, string>({
    id: "show-package-message",
    title: "Show package message",
    decodeArgs(value): string {
      if (typeof value !== "string") throw new TypeError("Expected a message.");
      return value;
    },
    async run(body) {
      const result = await ctx.showNotification({ title: notificationTitle, body });
      return { ok: true, value: result.ok ? "Accepted by the desktop" : result.message };
    },
  });
  ctx.commands.register(show);
  ctx.ui.addSettingsPage({
    id: "extension-example",
    title: "My Tools",
    async create() {
      const message = await ctx.package.readText("message.txt");
      const status = new Label({ text: message.ok ? message.value.trim() : message.message });
      const button = new Button({ text: "Show notification" });
      button.onClick(async () => {
        if (!message.ok) return;
        const result = await ctx.commands.run(show, message.value.trim());
        await status.set({ text: result.ok ? result.value : result.message });
      });
      return new StackPanel({ children: [button, status] });
    },
  });
}
