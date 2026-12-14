import { serviceCommand } from "soloterm";
import type { DataValue, ExtensionStorage, MessageAttachment, ServiceMessage } from "soloterm";

export const serviceName = "session-dashboard";
export type Delivery = ServiceMessage<string>;
export type DeliveryReceipt = Readonly<{
  id: string;
  message: "accepted" | "refused";
  body: string;
  accepted: readonly MessageAttachment[];
  refused: readonly Readonly<{ name: string; reason: string }>[];
}>;
export const deliver = serviceCommand<Delivery, DeliveryReceipt>("deliver");
export const summary = serviceCommand<null, Readonly<{ deliveries: number; runs: number; scheduleStatus: string }>>("summary");
export const schedule = serviceCommand<{ delayMs: number }, string>("schedule");

export function dashboardStore(storage: ExtensionStorage) {
  return storage.open<DeliveryReceipt | number>(serviceName);
}

export function readObject(value: DataValue): Readonly<Record<string, DataValue>> {
  if (value === null || typeof value !== "object" || Array.isArray(value))
    throw new TypeError("Expected an object.");
  return value as Readonly<Record<string, DataValue>>;
}

export function readString(value: DataValue, field: string): string {
  if (typeof value !== "string") throw new TypeError("Expected text for " + field + ".");
  return value;
}

export function readDelivery(value: DataValue): Delivery {
  const data = readObject(value);
  const id = readString(data.id, "id");
  if (!/^[a-zA-Z0-9_-]{1,64}$/.test(id)) throw new TypeError("Use a receipt ID of 1–64 letters, digits, underscores or hyphens.");
  if (!Array.isArray(data.attachments)) throw new TypeError("Supply an attachment array.");
  const attachments = (data.attachments as readonly DataValue[]).map(item => {
    const attachment = readObject(item);
    return { name: readString(attachment.name, "name"), contentType: readString(attachment.contentType, "contentType"),
      base64: readString(attachment.base64, "base64") };
  });
  return { id, body: readString(data.body, "body"), attachments };
}
