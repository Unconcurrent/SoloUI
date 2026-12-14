using System.Text.Json;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class TerminalExtensions
{
    internal static void PostCommandsChanged(Application app, string path, ExtensionRuntime runtime, string json)
    {
        try { app.Dispatcher.Post(() => UpdateCommands(app, path, runtime, json)); }
        catch (InvalidOperationException) when (!app.IsRunning) { }
    }

    private static void UpdateCommands(Application app, string path, ExtensionRuntime runtime, string json)
    {
        if (!_owners.TryGetValue(app, out var owner) || !owner._loaded.TryGetValue(path, out var extension) ||
            extension.Runtime != runtime || !runtime.IsLive) return;
        using var data = JsonDocument.Parse(json);
        var commands = ReadContributions(data.RootElement);
        if (extension.Commands.SequenceEqual(commands)) return;
        owner._loaded[path] = extension with { Commands = commands };
        owner.Changed?.Invoke();
    }

    internal bool TryInvokeShortcut(string id, TerminalView pane, bool repeated)
    {
        foreach (var extension in Loaded)
        {
            foreach (var command in extension.Commands)
            {
                if (!extension.Runtime.IsLive || TerminalShortcutCatalog.ExtensionId(extension.Path, command.Id) != id) continue;
                if (!repeated) application.Dispatcher.Post(() => InvokeShortcutAsync(extension, command, pane));
                return true;
            }
        }
        return false;
    }

    private async ValueTask InvokeShortcutAsync(LoadedExtension extension, ExtensionContribution command, TerminalView pane)
    {
        if (!_loaded.TryGetValue(extension.Path, out var active) || active.Runtime != extension.Runtime ||
            !active.Commands.Contains(command) || pane.IsDisposed || pane.Window is not TerminalWindow window) return;
        try
        {
            string json = await extension.Runtime.CallAsync("__extensionInvokeShortcut", command.Id, pane.Screen.OutputDirectory,
                window.ScriptWindowId.ToString(), pane.ScriptId.ToString());
            using var result = JsonDocument.Parse(json);
            if (!result.RootElement.GetProperty("ok").GetBoolean() && !pane.IsDisposed)
                pane.SetStatus(result.RootElement.GetProperty("message").GetString() ?? "Extension command failed.");
        }
        catch (Exception failure) when (ExtensionRuntime.IsLoadError(failure) || failure is OperationCanceledException)
        {
            if (!pane.IsDisposed && extension.Runtime.IsLive) pane.SetStatus(ExtensionSettings.FormatFailure(failure));
        }
    }
}
