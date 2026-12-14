import {
  Button, ColorPicker, ComboBox, DatePicker, GroupBox, Label, Menu, MenuBar, MenuItem, SplitView, StackPanel, TabPage, TabView,
} from "dotnet:SoloUI.Controls";
import { TerminalSlot } from "dotnet:SoloUI.Terminal";
import type { ExtensionContext, Result, TerminalService } from "soloterm";
import { deliver, serviceName, summary } from "./contract";
import { showRoster } from "./roster";
import { inspectSession } from "./inspect";

export function addWorkspace(ctx: ExtensionContext): void {
  ctx.ui.addSettingsPage({
    id: "session-workspace",
    title: "Session Workspace",
    openInTab: true,
    async create(_draft, view) {
      if (view.surface === "settings") return new Label({ wrapping: "wrap",
        text: "Open Session Workspace from New tab → Extension views to use the split and attached terminal." });
      const choices = ctx.storage.open<string>(serviceName);
      const selectionKey = "workspace-selection-" + view.windowId;
      const saved = await choices.get(selectionKey);
      const chooser = new ComboBox();
      const service = new Label({ wrapping: "wrap" });
      const status = new Label({ wrapping: "wrap" });
      const slot = new TerminalSlot({ minimumSize: { width: 220, height: 240 } });
      const owner = (await ctx.windows()).find(window => window.id === view.windowId);
      const workspace = owner?.tabs.find(tab => tab.id === view.tabId);
      const previousMark = await workspace?.data.get<{ text: string }>("workspaceMark");
      const trace = new Label({ wrapping: "wrap", text: previousMark?.ok && previousMark.value.found
        ? `Last workspace mark: ${previousMark.value.data.text}` : "" });
      const inspect = inspectSession(ctx, workspace, trace);
      let sessions: readonly TerminalService[] = [];
      let selected = saved.ok && saved.value.found ? saved.value.data : undefined;

      async function displayService() {
        const state = await ctx.services.invoke(serviceName, summary, null);
        await service.set({ text: state.ok ? `Deliveries: ${state.value.deliveries} · Scheduled runs: ${state.value.runs}`
          : "Start the dashboard service from the Session menu." });
      }
      async function refresh() {
        const available = await ctx.terminals.list();
        if (!available.ok) { await status.set({ text: available.message }); return; }
        sessions = available.value;
        const current = sessions.find(session => session.id === selected) ?? sessions[0];
        selected = current?.id;
        await chooser.set({ items: sessions.map(session => session.name), selectedIndex: current ? sessions.indexOf(current) : -1 });
      }
      chooser.onSelectionChanged(async ({ control, selectedIndex, selectedItem }) => {
        const session = sessions[selectedIndex];
        if (!session || session.name !== selectedItem) return;
        const current = await control.get();
        if (current.ok && current.value.selectedIndex === selectedIndex && current.value.selectedItem === selectedItem) {
          selected = session.id;
          await choices.set(selectionKey, selected);
        }
      });

      async function message(result: Result<unknown>, success: string) {
        await status.set({ text: result.ok ? success : result.message });
      }
      async function attach(id = selected) {
        if (!id) { await status.set({ text: "Choose a retained terminal first." }); return; }
        const result = await slot.attach(id);
        await message(result, "Terminal attached to workspace.");
        if (result.ok) {
          await choices.set(selectionKey, result.value);
          await slot.focusTerminal();
        }
      }
      async function createSession() {
        let index = 1;
        while (sessions.some(session => session.name === `Workspace shell ${index}`)) index++;
        const created = await ctx.terminals.start(`Workspace shell ${index}`, view.windowId);
        if (!created.ok) { await message(created, ""); return; }
        selected = created.value.id;
        await refresh();
        await attach(created.value.id);
      }
      async function sendSample() {
        const asset = await ctx.package.readAttachment("attachment.txt", "text/plain");
        if (!asset.ok) { await message(asset, ""); return; }
        const result = await ctx.services.invoke(serviceName, deliver, {
          id: `workspace-${Date.now()}`, body: "Hello from the session workspace.", attachments: [asset.value],
        });
        await message(result, "Sample delivered.");
        await displayService();
      }
      function item(text: string, run: () => Promise<void>): MenuItem {
        const control = new MenuItem({ text });
        control.onClick(run);
        return control;
      }
      const menu = new Menu({ children: [
        item("Open Session Roster", async () => { await message(await showRoster(ctx, view.windowId), "Session roster opened."); }),
        item("New retained shell", createSession),
        item("Refresh sessions", refresh),
        item("Attach selected terminal", async () => {
          const requested = selected;
          await refresh();
          await attach(requested ?? selected);
        }),
        item("Detach terminal", async () => { await message(await slot.detach(), "Terminal detached. The shell is still running."); }),
        item("Start service", async () => { await message(await ctx.services.start(serviceName), "Service ready."); await displayService(); }),
        item("Send sample", sendSample),
        item("Watch terminal output", async () => { const current = await slot.get();
          if (current.ok) await inspect.watch(current.value.sessionId); }),
        item("Mark TRACE-ready", async () => { const current = await slot.get();
          if (current.ok) await inspect.mark(current.value.sessionId); }),
      ] });
      const menuBar = new MenuBar({ children: [new MenuItem({ text: "Session", children: [menu] })] });

      const accent = new ColorPicker({ value: "#FF4769B2" });
      const date = new DatePicker({ value: { dayNumber: "739600" } });
      const values = new Label({ wrapping: "wrap" });
      const read = new Button({ text: "Read review settings" });
      read.onClick(async () => {
        const color = await accent.get();
        const review = await date.get();
        if (!color.ok) { await values.set({ text: color.message }); return; }
        if (!review.ok) { await values.set({ text: review.message }); return; }
        await values.set({ text: `${color.value.value ?? "No color"} · Day ${review.value.value.dayNumber}` });
      });
      const terminals = new TabPage({ text: "Terminals", children: [
        new StackPanel({ spacing: 8, children: [chooser, service, status, trace] }),
      ] });
      const review = new TabPage({ text: "Review", canClose: true, children: [
        new GroupBox({ text: "Review settings", children: [
          new StackPanel({ spacing: 8, children: [accent, date, read, values] }),
        ] }),
      ] });
      const pages = new TabView({ selectedIndex: 0, children: [terminals, review] });
      pages.onTabClosed(async () => { await status.set({ text: "Review closed." }); });
      const work = new SplitView({ orientation: "horizontal", splitterPosition: 290, showFocusedPaneIndicator: true,
        size: { width: 0, height: 380 }, children: [pages, slot] });
      await refresh();
      await displayService();
      return new StackPanel({ spacing: 6, children: [menuBar, work] });
    },
  });
}
