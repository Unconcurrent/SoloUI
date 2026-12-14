import { File, Path } from "dotnet:System.IO";
import { defineCommand } from "soloterm";
import type { HeadlessContext } from "soloterm";
import { notificationTitle } from "./text";

interface ReadArguments {
  path: string;
  heading?: boolean;
}

export function activate(ctx: HeadlessContext): void {
  ctx.commands.register(defineCommand<ReadArguments, string>({
    id: "read",
    title: "Read a local text file",
    cli: {
      path: { kind: "string", description: "File relative to your working directory", position: 0, required: true },
      heading: { kind: "boolean", description: "Include the example heading" },
    },
    decodeArgs(value): ReadArguments {
      if (!value || typeof value !== "object" || !("path" in value) || typeof value.path !== "string")
        throw new TypeError("Supply a file path.");
      const heading = "heading" in value ? value.heading : undefined;
      if (heading !== undefined && typeof heading !== "boolean") throw new TypeError("Use a boolean for heading.");
      return { path: value.path, heading };
    },
    run(args, invocation) {
      const path = invocation.callerDirectory === null
        ? Path.GetFullPath(args.path) : Path.GetFullPath(args.path, invocation.callerDirectory);
      if (!File.Exists(path)) return { ok: false, code: "missing-file", message: `No file at '${path}'.` };
      const text = File.ReadAllText(path);
      return { ok: true, value: args.heading ? `${notificationTitle}\n${text}` : text };
    },
  }));
}
