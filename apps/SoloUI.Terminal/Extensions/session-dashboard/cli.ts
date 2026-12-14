import { defineCommand } from "soloterm";
import type { DataValue, HeadlessContext } from "soloterm";
import { dashboardStore, deliver, readDelivery, readObject, readString, schedule, serviceName, summary } from "./contract";

interface Target { instance: string }
const instance = { kind: "string", description: "Exact host ID from soloterm js --list", required: true } as const;

function target(value: DataValue): Target {
  return { instance: readString(readObject(value).instance, "instance") };
}

export function activate(ctx: HeadlessContext): void {
  ctx.commands.register(defineCommand({
    id: "status", title: "Read the live dashboard service", cli: { instance }, decodeArgs: target,
    run: args => ctx.services.invoke(serviceName, summary, null, { instanceId: args.instance }),
  }));
  ctx.commands.register(defineCommand({
    id: "deliver", title: "Deliver a message with an optional attachment", cli: {
      instance, id: { kind: "string", required: true, description: "Receipt ID" },
      text: { kind: "string", required: true, description: "Message body" },
      asset: { kind: "string", description: "Attachment from this extension package" },
      contentType: { kind: "string", description: "Attachment media type" },
    },
    decodeArgs(value) {
      const data = readObject(value);
      return { ...target(value), id: readString(data.id, "id"), text: readString(data.text, "text"),
        asset: data.asset === undefined ? "" : readString(data.asset, "asset"),
        contentType: data.contentType === undefined ? "text/plain" : readString(data.contentType, "contentType") };
    },
    async run(args) {
      const attachments = [];
      if (args.asset) {
        const attachment = await ctx.package.readAttachment(args.asset, args.contentType);
        if (!attachment.ok) return attachment;
        attachments.push(attachment.value);
      }
      const message = readDelivery({ id: args.id, body: args.text, attachments });
      return await ctx.services.invoke(serviceName, deliver, message, { instanceId: args.instance });
    },
  }));
  ctx.commands.register(defineCommand({
    id: "schedule", title: "Schedule one action in the live service", cli: {
      instance, delayMs: { kind: "number", required: true, description: "Delay in milliseconds" },
    },
    decodeArgs(value) {
      const { delayMs } = readObject(value);
      if (typeof delayMs !== "number") throw new TypeError("Supply a delay in milliseconds.");
      return { ...target(value), delayMs };
    },
    run: args => ctx.services.invoke(serviceName, schedule, { delayMs: args.delayMs }, { instanceId: args.instance }),
  }));
  ctx.commands.register(defineCommand({
    id: "receipt", title: "Read a saved receipt without a running host",
    cli: { id: { kind: "string", position: 0, required: true, description: "Receipt ID" } },
    decodeArgs: value => ({ id: readString(readObject(value).id, "id") }),
    run: args => dashboardStore(ctx.storage).get("delivery-" + args.id),
  }));
}
