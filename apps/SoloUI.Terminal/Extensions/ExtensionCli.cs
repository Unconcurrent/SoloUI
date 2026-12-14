using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace SoloUI.Terminal.Extensions;

internal static class ExtensionCli
{
    internal const string Usage = """
        types --path             Find installed extension documentation and types.
        types --out DIRECTORY    Write current TypeScript declarations.
        commands PACKAGE [--json]
        run PACKAGE COMMAND [--json] [ARGUMENTS]
        js [--headless] [--json] CODE | --file FILE | --stdin | --repl | --list | --unload
        js --instance ID [--window ID] [--pane ID] CODE
        Hidden automation: window.createTab({hidden:true}), tab.hide(), tab.show(), tab.close().
        Created tabs close when the script finishes or the extension unloads, even after Show.
        """;

    [SuppressMessage("Usage", "VSTHRD002", Justification = "CLI entry owns the worker and runs before UI startup.")]
    internal static int? TryRun(string[] args)
    {
        if (args is ["js", ..]) return ExtensionScriptCli.Run(args[1..]);
        if (args.Length == 0 || args[0] is not ("types" or "commands" or "run" or "--prepare-bundled-extensions")) return null;
        var output = System.Console.Out;
        var error = System.Console.Error;
        try
        {
            switch (args)
            {
                case ["--prepare-bundled-extensions", var extensions, var destination]:
                    if (ExtensionRuntime.IsSupported) PreparedExtensionModules.Write(extensions, destination);
                    return 0;
                case ["types", "--path"]:
                    output.WriteLine(ExtensionBindings.AuthoringDirectory);
                    return 0;
                case ["types", "--out", var path]:
                    ExtensionBindings.WriteDeclarations(path);
                    return 0;
                case ["types", "--help"] or ["commands", "--help"] or ["run", "--help"]:
                    output.WriteLine(Usage);
                    return 0;
                case ["commands", var package] when ExtensionRuntime.IsSupported:
                    return RunAsync(package, null, [], false, output, error).GetAwaiter().GetResult();
                case ["commands", var package, "--json"] when ExtensionRuntime.IsSupported:
                    return RunAsync(package, null, [], true, output, error).GetAwaiter().GetResult();
                case ["run", var package, var command, .. var arguments] when ExtensionRuntime.IsSupported:
                    bool json = arguments is ["--json", ..];
                    return RunAsync(package, command, json ? arguments[1..] : arguments, json, output, error).GetAwaiter().GetResult();
            }
            if (args[0] is "commands" or "run" && !ExtensionRuntime.IsSupported)
            {
                error.WriteLine("Extensions are unavailable for this platform and architecture.");
                return 1;
            }
            error.WriteLine(Usage);
            return 2;
        }
        catch (Exception failure) when (ExtensionRuntime.IsLoadError(failure))
        {
            error.WriteLine(ExtensionSettings.FormatFailure(failure));
            return 1;
        }
    }

    private static async Task<int> RunAsync(string package, string? command, string[] args, bool json,
        TextWriter output, TextWriter error)
    {
        await using var runtime = new ExtensionRuntime(null, package);
        await runtime.CallAsync("__extensionActivate").ConfigureAwait(false);
        if (command is null)
        {
            using var commands = JsonDocument.Parse(await runtime.CallAsync("__extensionCommands").ConfigureAwait(false));
            if (json) await output.WriteLineAsync(commands.RootElement.GetRawText()).ConfigureAwait(false);
            else foreach (var item in commands.RootElement.EnumerateArray()) WriteCommand(item, output);
            return 0;
        }

        if (args is ["--help"])
        {
            using var commands = JsonDocument.Parse(await runtime.CallAsync("__extensionCommands").ConfigureAwait(false));
            foreach (var item in commands.RootElement.EnumerateArray())
            {
                if (!item.GetProperty("id").ValueEquals(command)) continue;
                WriteCommand(item, output);
                return 0;
            }
            await error.WriteLineAsync($"Command '{command}' was not found.").ConfigureAwait(false);
            return 2;
        }

        string arguments = "[" + string.Join(',', args.Select(value => "\"" + JsonEncodedText.Encode(value) + "\"")) + "]";
        using var result = JsonDocument.Parse(await runtime.CallAsync("__extensionRunCommand", command, arguments,
            Environment.CurrentDirectory).ConfigureAwait(false));
        var body = result.RootElement;
        if (json) await output.WriteLineAsync(body.GetRawText()).ConfigureAwait(false);
        if (!body.GetProperty("ok").GetBoolean())
        {
            if (!json) await error.WriteLineAsync(body.GetProperty("message").GetString()).ConfigureAwait(false);
            return body.GetProperty("code").GetString() is "invalid" or "unavailable" ? 2 : 1;
        }
        if (!json && body.TryGetProperty("value", out var value) && value.ValueKind != JsonValueKind.Null)
            await output.WriteLineAsync(value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText())
                .ConfigureAwait(false);
        return 0;
    }

    private static void WriteCommand(JsonElement command, TextWriter output)
    {
        output.WriteLine($"{command.GetProperty("id").GetString()}  {command.GetProperty("title").GetString()}");
        foreach (var field in command.GetProperty("cli").EnumerateObject())
        {
            var info = field.Value;
            string flag = info.TryGetProperty("flag", out var name) ? name.GetString()! : field.Name;
            string positional = info.TryGetProperty("position", out var position) ? $" (position {position.GetInt32() + 1})" : "";
            string required = info.TryGetProperty("required", out var mustSupply) && mustSupply.GetBoolean() ? " [required]" : "";
            output.WriteLine($"  --{flag}{positional}{required}  {info.GetProperty("description").GetString()}");
        }
    }
}
