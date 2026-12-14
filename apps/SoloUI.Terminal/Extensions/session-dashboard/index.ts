import { Button, ComboBox, GroupBox, Label, StackPanel, TextBox } from "dotnet:SoloUI.Controls";
import type { ExtensionContext, Result, TerminalService } from "soloterm";
import { dashboardStore, deliver, schedule, serviceName, summary } from "./contract";
import { addWorkspace } from "./workspace";

export function activate(ctx: ExtensionContext): void {
  addWorkspace(ctx);
  ctx.ui.addSettingsPage({
    id: "session-dashboard",
    title: "Sessions Dashboard",
    openInTab: true,
    async create(_draft, settings) {
      let sessions: readonly TerminalService[] = [];
      let selected: string | undefined;
      let sample = 0;
      let receiptKey: string | undefined;
      let receiptRevision = 0;
      const store = dashboardStore(ctx.storage);
      const choices = ctx.storage.open<string>(serviceName);
      const selectionKey = "session-selection-" + settings.windowId;
      const saved = await choices.get(selectionKey);
      if (saved.ok && saved.value.found) selected = saved.value.data;
      const picker = new ComboBox();
      const name = new TextBox({ placeholder: "New session name (optional)" });
      const current = new Label({ wrapping: "wrap" });
      const status = new Label({ wrapping: "wrap" });
      const serviceStatus = new Label({ wrapping: "wrap" });
      const serviceNotice = new Label({ wrapping: "wrap" });
      const scheduleStatus = new Label({ wrapping: "wrap" });
      const receiptStatus = new Label({ wrapping: "wrap" });
      const details = new Label({ wrapping: "wrap" });
      const deliveryDetails = new GroupBox({ text: "Delivery details", children: [details] });
      const shellSelected = settings.surface === "tab" ? "The shell tab is selected."
        : "Close Settings to use the attached tab.";
      let listedNames: readonly string[] = [];

      async function showSession(session: TerminalService | undefined) {
        const location = session?.windowId ? "attached" : "detached";
        const process = session?.running ? "running" : "exited (" + (session?.exitCode ?? "unknown status") + ")";
        await current.set({ text: session
          ? [session.name, location, process, sessions.length + " session(s)"].join(" · ") : "No named sessions" });
      }

      async function refresh() {
        const available = await ctx.terminals.list();
        if (!available.ok) { await status.set({ text: available.message }); return; }
        sessions = available.value;
        const session = sessions.find(item => item.id === selected) ?? sessions[0];
        selected = session?.id;
        const names = sessions.map(item => item.name);
        const selectedIndex = session ? sessions.indexOf(session) : -1;
        const sameItems = names.length === listedNames.length && names.every((item, index) => item === listedNames[index]);
        await picker.set(sameItems ? { selectedIndex } : { items: names, selectedIndex });
        listedNames = names;
        await showSession(session);
      }
      picker.onSelectionChanged(async ({ control, selectedItem, selectedIndex }) => {
        const session = sessions[selectedIndex];
        if (!session || session.name !== selectedItem) return;
        const live = await control.get();
        if (!live.ok || live.value.selectedIndex !== selectedIndex || live.value.selectedItem !== selectedItem) return;
        selected = session.id;
        const result = await choices.set(selectionKey, session.id);
        if (!result.ok) await status.set({ text: result.message });
        await showSession(session);
      });
      function button(text: string, run: () => Promise<void>): Button {
        const control = new Button({ text });
        control.onClick(run);
        return control;
      }
      async function refreshService() {
        const result = await ctx.services.invoke(serviceName, summary, null);
        const text = result.ok
          ? `Deliveries: ${result.value.deliveries} · Scheduled runs: ${result.value.runs}`
          : result.message;
        await serviceStatus.set({ text });
        await scheduleStatus.set({ text: result.ok ? result.value.scheduleStatus : "" });
      }
      async function showReceipt(next = false) {
        const revision = ++receiptRevision;
        const stored = await store.keys();
        if (revision !== receiptRevision) return;
        if (!stored.ok) {
          await publishReceipt(revision, stored.message, "Receipt details are unavailable.");
          return;
        }
        const keys = stored.value.filter(key => key.startsWith("delivery-"));
        if (keys.length === 0) {
          receiptKey = undefined;
          await publishReceipt(revision, "No delivery receipts", "Send a message to see its receipt here.");
          return;
        }
        const index = receiptKey === undefined ? -1 : keys.indexOf(receiptKey);
        receiptKey = keys[next || index < 0 ? (index + 1) % keys.length : index];
        const result = await store.get(receiptKey);
        if (revision !== receiptRevision) return;
        const receipt = result.ok && result.value.found && typeof result.value.data === "object" ? result.value.data : null;
        if (!receipt) {
          await publishReceipt(revision, result.ok ? "Receipt is unavailable." : result.message, "Receipt details are unavailable.");
          return;
        }
        const overview = `${receipt.id} · Message ${receipt.message} · ${receipt.accepted.length} accepted · ${receipt.refused.length} refused`;
        const body = [receipt.body || "Empty message.",
          ...receipt.accepted.map(attachment => attachment.name + " accepted"),
          ...receipt.refused.map(attachment => attachment.name + " refused. " + attachment.reason)].join("\n");
        await publishReceipt(revision, overview, body);
      }
      async function publishReceipt(revision: number, overview: string, body: string) {
        await receiptStatus.set({ text: overview });
        if (revision === receiptRevision) await details.set({ text: body });
      }
      const serviceControls = new StackPanel({ spacing: 8, children: [
        serviceStatus,
        new StackPanel({ orientation: "horizontal", spacing: 8, children: [
          button("Start service", async () => {
            const result = await ctx.services.start(serviceName);
            await serviceNotice.set({ text: result.ok ? "" : result.message });
            await refreshService();
          }),
          button("Send sample", async () => {
            const attachment = await ctx.package.readAttachment("attachment.txt", "text/plain");
            if (!attachment.ok) { await serviceNotice.set({ text: attachment.message }); return; }
            const id = `dashboard-${Date.now()}-${++sample}`;
            const result = await ctx.services.invoke(serviceName, deliver,
              { id, body: "Hello from the dashboard.", attachments: [attachment.value] });
            await serviceNotice.set({ text: result.ok
              ? `Message ${result.value.message} · ${result.value.accepted.length} attachment accepted`
              : result.message });
            if (result.ok) receiptKey = "delivery-" + id;
            await refreshService();
            await showReceipt();
          }),
        ] }),
        new StackPanel({ orientation: "horizontal", spacing: 8, children: [
          button("Schedule update", async () => {
            const result = await ctx.services.invoke(serviceName, schedule, { delayMs: 2000 });
            await serviceNotice.set({ text: result.ok ? result.value : result.message });
            await refreshService();
          }),
          button("Stop service", async () => {
            const result = await ctx.services.stop(serviceName);
            await serviceNotice.set({ text: result.ok ? "" : result.message });
            await refreshService();
          }),
          button("Next receipt", () => showReceipt(true)),
        ] }),
        serviceNotice,
        scheduleStatus,
        receiptStatus,
      ] });
      function action(text: string, run: (id: string) => Promise<Result<TerminalService | void>>, done: string): Button {
        return button(text, async () => {
          const result = selected ? await run(selected) : { ok: false, message: "Start a session first." } as const;
          await status.set({ text: result.ok ? done : result.message });
          await refresh();
        });
      }
      const start = button("Start shell", async () => {
        const draft = await name.get();
        if (!draft.ok) { await status.set({ text: draft.message }); return; }
        let number = 1;
        while (sessions.some(session => session.name === "Shell " + number)) number++;
        const created = await ctx.terminals.start(draft.value.text.trim() || "Shell " + number, settings.windowId);
        if (created.ok) {
          selected = created.value.id;
          const savedSelection = await choices.set(selectionKey, selected);
          await name.set({ text: "" });
          await refresh();
          const ready = settings.surface === "tab" ? shellSelected : "Close Settings to use the new shell tab.";
          await status.set({ text: savedSelection.ok ? ready
            : "Shell started. " + savedSelection.message });
        } else {
          await status.set({ text: created.message });
        }
      });
      await refresh();
      await refreshService();
      await showReceipt();
      return new StackPanel({ spacing: 8, children: [picker, current, name, start,
        action("Attach here", id => ctx.terminals.attach(id, settings.windowId), shellSelected),
        action("Attach in new window", id => ctx.terminals.attach(id), "The session is open in a new window."),
        action("Detach tab", id => ctx.terminals.detach(id), "The session stays available after its tab closes."),
        action("Stop session", id => ctx.terminals.stop(id), "Session stopped."),
        button("Refresh", async () => { await refresh(); await refreshService(); await showReceipt(); }), status, serviceControls, deliveryDetails,
      ] });
    },
  });
}
