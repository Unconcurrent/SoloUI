import type { DeliveryReceipt } from "./contract";
import { dashboardStore, readDelivery, readObject, deliver, schedule, summary } from "./contract";
import type { ScheduledAction, ServiceContext } from "soloterm";

export function activate(ctx: ServiceContext): void {
  const store = dashboardStore(ctx.storage);
  let scheduled: ScheduledAction | undefined;
  let scheduleStatus = "";

  ctx.handle(deliver, readDelivery, async ({ id, body, attachments }) => {
    const message = body.trim() ? "accepted" : "refused";
    const accepted = [];
    const refused = [];
    for (const attachment of attachments) {
      if (message === "refused")
        refused.push({ name: attachment.name, reason: "Message body is required." });
      else if (attachment.contentType !== "text/plain")
        refused.push({ name: attachment.name, reason: "This dashboard accepts plain text attachments." });
      else if (!attachment.base64 || attachment.base64.length % 4 !== 0 || !/^[A-Za-z0-9+/]+={0,2}$/.test(attachment.base64))
        refused.push({ name: attachment.name, reason: "Attachment data must be nonempty base64." });
      else accepted.push(attachment);
    }
    const receipt: DeliveryReceipt = { id, message, body, accepted, refused };
    const saved = await store.set("delivery-" + id, receipt);
    return saved.ok ? { ok: true, value: receipt } : saved;
  });

  ctx.handle(summary, value => {
    if (value !== null) throw new TypeError("Summary takes no arguments.");
    return null;
  }, async () => {
    const keys = await store.keys();
    if (!keys.ok) return keys;
    const run = await store.get("scheduled-runs");
    if (!run.ok) return run;
    const count = run.value.found && typeof run.value.data === "number" ? run.value.data : 0;
    return { ok: true, value: { deliveries: keys.value.filter(key => key.startsWith("delivery-")).length, runs: count,
      scheduleStatus } };
  });

  ctx.handle(schedule, value => {
    const { delayMs } = readObject(value);
    if (typeof delayMs !== "number" || !Number.isInteger(delayMs) || delayMs < 1 || delayMs > 60000)
      throw new TypeError("Use a delay from 1 to 60000 milliseconds.");
    return { delayMs };
  }, ({ delayMs }) => {
    if (scheduled) return { ok: false, code: "busy", message: "The dashboard already has a scheduled action." };
    const action = ctx.scheduleOnce(delayMs, async () => {
      const run = await store.get("scheduled-runs");
      if (!run.ok) throw new Error(run.message);
      const count = run.value.found && typeof run.value.data === "number" ? run.value.data : 0;
      const saved = await store.set("scheduled-runs", count + 1);
      if (!saved.ok) throw new Error(saved.message);
    });
    scheduled = action;
    scheduleStatus = "Scheduled once.";
    void action.completion.then(result => {
      scheduled = undefined;
      scheduleStatus = result.ok ? "Scheduled update complete." : result.message;
    });
    return { ok: true, value: "Scheduled once." };
  });
}
