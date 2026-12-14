using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace SoloUI.Terminal.Extensions;

internal static class ExtensionScriptCli
{
    internal const string WireArgument = "--extension-script";

    [SuppressMessage("Usage", "VSTHRD002", Justification = "CLI entry waits before any application dispatcher is started.")]
    internal static int Run(string[] args)
    {
        if (args is ["--help"] or [])
        {
            System.Console.Out.WriteLine(ExtensionCli.Usage);
            return 0;
        }
        if (!ExtensionRuntime.IsSupported)
        {
            System.Console.Error.WriteLine("QuickJS is unavailable for this build.");
            return 1;
        }
        bool headless = false, json = false;
        Guid? instance = null, window = null, pane = null;
        int separator = Array.IndexOf(args, "--");
        int end = separator == -1 ? args.Length : separator;
        var mode = new List<string>();
        for (int index = 0; index < end; index++)
        {
            string arg = args[index];
            if (arg == "--headless") headless = true;
            else if (arg == "--json") json = true;
            else if (arg is "--instance" or "--window" or "--pane")
            {
                ref Guid? target = ref (arg == "--instance" ? ref instance : ref (arg == "--window" ? ref window : ref pane));
                if (target.HasValue || ++index == end || !Guid.TryParse(args[index], out var identity) || identity == Guid.Empty)
                {
                    System.Console.Error.WriteLine($"Supply one valid ID for {arg}. Use js --list to find IDs.");
                    return 2;
                }
                target = identity;
            }
            else
            {
                mode.Add(arg);
                if (arg == "--file" && index + 1 < end) mode.Add(args[++index]);
            }
        }
        if (headless && (instance.HasValue || window.HasValue || pane.HasValue))
        {
            System.Console.Error.WriteLine("A headless script has no desktop target.");
            return 2;
        }
        string[] arguments = separator == -1 ? [] : args[(separator + 1)..];
        try { return RunAsync(mode.ToArray(), arguments, headless, json, new(instance, window, pane)).GetAwaiter().GetResult(); }
        catch (Exception failure) when (ExtensionRuntime.IsLoadError(failure) || failure is OperationCanceledException)
        {
            System.Console.Error.WriteLine(ExtensionSettings.FormatFailure(failure));
            return 1;
        }
    }

    private static async Task<int> RunAsync(string[] mode, string[] args, bool headless, bool json, DesktopTarget target)
    {
        string directory = Environment.CurrentDirectory;
        await using var realm = headless ? new ExtensionRuntime(null, path: null) : null;
        switch (mode)
        {
            case ["--repl"]:
                while (await System.Console.In.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    if (line.Length == 0) continue;
                    try { await PrintAsync(new(line, "<repl>", directory, args)).ConfigureAwait(false); }
                    catch (Exception failure) when (ExtensionRuntime.IsLoadError(failure))
                    {
                        await System.Console.Error.WriteLineAsync(ExtensionSettings.FormatFailure(failure)).ConfigureAwait(false);
                    }
                }
                return 0;
            case ["--unload"] when !headless:
                return await PrintAsync(new("", "<unload>", directory, [], Unload: true)).ConfigureAwait(false);
            case ["--list"]:
                var available = headless ? [] : await target.FindHostsAsync(directory, CancellationToken.None).ConfigureAwait(false);
                if (available.Length == 0 && target.IsExplicit)
                    throw new IOException("The requested SoloTerm target is unavailable.");
                await System.Console.Out.WriteLineAsync(JsonSerializer.Serialize(available, ScriptJson.Default.ScriptHostStateArray))
                    .ConfigureAwait(false);
                return 0;
            case ["--file", var file]:
                string path = Path.GetFullPath(file, directory);
                string source = await File.ReadAllTextAsync(path).ConfigureAwait(false);
                return await PrintAsync(new(source, path, directory, args)).ConfigureAwait(false);
            case ["--stdin"]:
                string stdin = await System.Console.In.ReadToEndAsync().ConfigureAwait(false);
                return await PrintAsync(new(stdin, "<stdin>", directory, args)).ConfigureAwait(false);
            case [var script] when !script.StartsWith("--", StringComparison.Ordinal):
                return await PrintAsync(new(script, "<command>", directory, args)).ConfigureAwait(false);
            default:
                await System.Console.Error.WriteLineAsync(ExtensionCli.Usage).ConfigureAwait(false);
                return 2;
        }

        async Task<int> PrintAsync(ExtensionScriptRequest script)
        {
            string result = realm is not null ? await realm.EvaluateAsync(script).ConfigureAwait(false)
                : await target.ExecuteAsync(script).ConfigureAwait(false);
            if (result == "undefined" && !json) return 0;
            using var document = JsonDocument.Parse(result == "undefined" ? "null" : result);
            var root = document.RootElement;
            string display = !json && root.ValueKind == JsonValueKind.String ? root.GetString()! : root.GetRawText();
            await System.Console.Out.WriteLineAsync(display).ConfigureAwait(false);
            return 0;
        }

    }

    private sealed class DesktopTarget(Guid? instance, Guid? window, Guid? pane)
    {
        private Guid? _selected = instance;
        internal bool IsExplicit { get; } = instance.HasValue || window.HasValue || pane.HasValue;

        internal async Task<ScriptHostState[]> FindHostsAsync(string directory, CancellationToken cancellation)
        {
            var hosts = await ExtensionHost.ListAsync(directory, cancellation).ConfigureAwait(false);
            return hosts.Where(Matches).ToArray();
        }

        private bool Matches(ScriptHostState host) => (!_selected.HasValue || host.Id == _selected) &&
            (!window.HasValue && !pane.HasValue || host.Windows.Any(candidate => (!window.HasValue || candidate.Id == window) &&
                (!pane.HasValue || candidate.Tabs.Any(tab => tab.Panes.Any(view => view.Id == pane)))));

        internal async Task<string> ExecuteAsync(ExtensionScriptRequest script)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            if (!_selected.HasValue)
            {
                var hosts = await FindHostsAsync(script.Directory, timeout.Token).ConfigureAwait(false);
                if (hosts.Length == 0)
                    throw new IOException(IsExplicit ? "The requested SoloTerm target is unavailable."
                        : "No live SoloTerm host was found. Use --headless for local JavaScript.");
                _selected = hosts[0].Id;
            }
            var reply = await ExtensionHost.SendAsync(_selected.Value, script with { Window = window, Pane = pane }, 3500, timeout.Token)
                .ConfigureAwait(false);
            if (!reply.Admitted) throw new IOException("The selected SoloTerm instance is unavailable.");
            if (reply.Error is { } error) throw new IOException(error);
            return reply.ScriptResult ?? throw new IOException("The running SoloTerm version did not return a script result.");
        }
    }
}
