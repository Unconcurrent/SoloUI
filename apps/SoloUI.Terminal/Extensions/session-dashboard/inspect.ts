import { Convert } from "dotnet:System";
import { MemoryStream } from "dotnet:System.IO";
import { StringBuilder } from "dotnet:System.Text";
import type { Label } from "dotnet:SoloUI.Controls";
import type { ExtensionContext, GraphemeChange, ScriptPane, ScriptTab, Subscription, TerminalGridPaint } from "soloterm";

export function inspectSession(ctx: ExtensionContext, tab: ScriptTab | undefined, status: Label) {
  let pane: ScriptPane | undefined;
  let paint: TerminalGridPaint | undefined;
  let output: { revision: number; length: number } | undefined;
  let subscriptions: Subscription[] = [];
  let observation = 0;

  async function watch(id: string | null): Promise<void> {
    const run = ++observation;
    for (const subscription of subscriptions) subscription.dispose();
    subscriptions = [];
    pane = paint = output = undefined;
    if (!id) { await status.set({ text: "Attach a session before watching its output." }); return; }
    const found = await ctx.terminals.pane(id);
    if (run !== observation) return;
    if (!found.ok) { await status.set({ text: found.message }); return; }
    const target = found.value;
    const [bytes, painted] = await Promise.all([
      target.onOutput(event => {
        if (run === observation)
          output = { revision: event.outputRevision, length: Convert.FromBase64String(event.base64).byteLength };
      }),
      target.screen.onAfterPaint(event => { if (run === observation) paint = event; }),
    ]);
    for (const result of [bytes, painted]) {
      if (!result.ok) continue;
      if (run !== observation) result.value.dispose();
      else subscriptions.push(result.value);
    }
    if (run !== observation) return;
    if (!bytes.ok || !painted.ok) {
      await status.set({ text: !bytes.ok ? bytes.message : !painted.ok ? painted.message : "Observation stopped." });
      return;
    }
    pane = target;
    await status.set({ text: "Watching terminal. Type echo TRACE-ready in the attached shell." });
  }

  async function mark(id: string | null): Promise<void> {
    const target = pane;
    const frame = paint;
    const chunk = output;
    if (!target || !frame || !chunk || !id) { await status.set({ text: "Wait for terminal output to paint first." }); return; }
    const exact = await ctx.terminals.pane(id);
    if (!exact.ok || exact.value.id !== target.id) { await status.set({ text: "Start watching the attached session first." }); return; }
    const capture = await target.screen.read();
    if (!capture.ok) { await status.set({ text: capture.message }); return; }
    const grid = capture.value;
    if (grid.revision !== frame.revision || chunk.revision > frame.outputRevision) {
      await status.set({ text: "The terminal changed. Try again after the next paint." });
      return;
    }
    let row = grid.rows.length - 1;
    while (row >= 0 && !grid.rows[row].text.startsWith("TRACE-ready")) row--;
    if (row < 0) { await status.set({ text: "The visible grid has no TRACE-ready output row." }); return; }
    const changes: GraphemeChange[] = grid.rows[row].graphemes.slice(0, 5).map((cell, index) => ({
      row, column: cell.column, expected: cell.text, replacement: "CHECK"[index],
    }));
    const result = await target.screen.replaceGraphemes({ expectedRevision: grid.revision, alternate: grid.alternate,
      buffer: "screen", changes });
    if (!result.ok) { await status.set({ text: result.message }); return; }
    // A generated native ValueTask and deterministic asynchronous disposal are usable in the same authoring callback.
    await using buffer = new MemoryStream();
    await buffer.WriteAsync(Convert.FromHexString("434845434B"));
    const revision = result.value;
    const detail = new StringBuilder("Marked CHECK-ready · revision ").Append(String(revision))
      .Append(" · output chunk ").Append(chunk.length).Append(" bytes · ").Append(Convert.ToHexString(buffer.ToArray())).ToString();
    await target.data.set("workspaceMark", { text: "CHECK-ready", revision });
    await tab?.data.set("workspaceMark", { sessionId: id, text: "CHECK-ready", revision });
    await status.set({ text: detail });
  }

  status.own({ [Symbol.dispose]() {
    observation++;
    for (const subscription of subscriptions) subscription.dispose();
    subscriptions = [];
  } });
  return { watch, mark };
}
