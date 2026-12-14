import { Popup, Window } from "dotnet:SoloUI";
import { Button, Label, ListView, PopupButton, ScrollView, StackPanel, TextBox } from "dotnet:SoloUI.Controls";
import type { ListRecord } from "dotnet:SoloUI.Controls";
import type { ExtensionContext, Result, TerminalService } from "soloterm";
import { serviceName, summary } from "./contract";

export async function showRoster(ctx: ExtensionContext, origin: string): Promise<Result<void>> {
  const status = new Label({ wrapping: "wrap" });
  const service = new Label({ wrapping: "wrap" });
  const list = new ListView({ name: "SessionRoster", size: { width: 0, height: 188 } });
  const current = new Label({ wrapping: "wrap", text: "No session selected." });
  const selectedSession = new ScrollView({ size: { width: 0, height: 96 }, children: [current] });
  const note = new TextBox({ placeholder: "Temporary note" });
  const dismiss = new Button({ text: "Dismiss" });
  const useShell = new Button({ text: "Return to selected shell", enabled: false });
  const popup = new Popup({ padding: { left: 12, right: 12, top: 12, bottom: 12 }, children: [
    new StackPanel({ size: { width: 310, height: 0 }, spacing: 8,
      children: [note, dismiss] }),
  ] });
  const editNote = new PopupButton({ text: "Temporary note", children: [popup] });
  const refreshButton = new Button({ text: "Refresh" });
  const sort = new Button({ text: "Sort by name" });
  const close = new Button({ text: "Close roster", style: "secondary" });
  const footer = new StackPanel({ orientation: "horizontal", spacing: 8, children: [useShell, editNote, refreshButton, sort, close] });
  const window = new Window({ title: "Session Roster", size: { width: 590, height: 436 },
    padding: { left: 16, right: 16, top: 16, bottom: 16 },
    children: [new StackPanel({ dock: 15, spacing: 8, children: [list, selectedSession, footer, service, status] })] });
  let sortByName = false;
  let refreshRevision = 0;
  let selectionRevision = 0;
  let sessions: ReadonlyMap<string, TerminalService> = new Map();

  function row(session: TerminalService): ListRecord {
    const state = session.running ? (session.windowId ? "Running" : "Detached") : `Exited (${session.exitCode ?? "unknown"})`;
    return { key: session.id, text: `${session.name} · ${state}` };
  }

  async function refresh(): Promise<void> {
    const revision = ++refreshRevision;
    const [available, overview] = await Promise.all([
      ctx.terminals.list(), ctx.services.invoke(serviceName, summary, null),
    ]);
    if (revision !== refreshRevision) return;
    if (!available.ok) { await status.set({ text: available.message }); return; }
    const ordered = [...available.value];
    if (sortByName) ordered.sort((first, second) => first.name.localeCompare(second.name));
    const result = await list.set({ records: ordered.map(row) });
    if (revision !== refreshRevision) return;
    if (!result.ok) { await status.set({ text: result.message }); return; }
    sessions = new Map(ordered.map(session => [session.id, session]));
    await service.set({ text: overview.ok ? `Deliveries: ${overview.value.deliveries} · Scheduled runs: ${overview.value.runs}`
      : "Start the dashboard service from Session Workspace." });
    await status.set({ text: `${ordered.length} retained ${ordered.length === 1 ? "session" : "sessions"}` });
    if (revision === refreshRevision) await showSelection();
  }

  async function showSelection() {
    const revision = ++selectionRevision;
    const record = await list.getSelectedRecord();
    if (!record.ok || revision !== selectionRevision) return;
    const session = record.value ? sessions.get(record.value.key) : undefined;
    const target = session ? await ctx.terminals.pane(session.id) : undefined;
    const mark = target?.ok ? await target.value.data.get<{ text: string }>("workspaceMark") : undefined;
    if (revision !== selectionRevision) return;
    const annotation = mark?.ok && mark.value.found ? `\nLast mark: ${mark.value.data.text}` : "";
    await current.set({ text: session ? `${session.name}\n${session.directory ?? "Unknown working directory"}${annotation}`
      : "No session selected." });
    if (revision === selectionRevision) await useShell.set({ enabled: session !== undefined });
  }
  list.onSelectionChanged(showSelection);
  popup.onClosed(async ({ args }) => {
    if (args.reason === "escape") await status.set({ text: "Temporary note dismissed." });
  });
  dismiss.onClick(async () => { await popup.close(); });
  useShell.onClick(async () => {
    const record = await list.getSelectedRecord();
    if (!record.ok || !record.value) return;
    const result = await ctx.terminals.attach(record.value.key, origin);
    if (result.ok) await window.closeAsync();
    else await status.set({ text: result.message });
  });
  refreshButton.onClick(async () => { await refresh(); await list.focus(); });
  sort.onClick(async () => {
    sortByName = !sortByName;
    await sort.set({ text: sortByName ? "Use session order" : "Sort by name" });
    await refresh();
    await list.focus();
  });
  close.onClick(async () => { await window.closeAsync(); });
  window.onActivationChanged(async ({ isActive }) => { if (isActive) await refresh(); });
  await refresh();
  return await ctx.ui.showWindow(window);
}
