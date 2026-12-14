using System.Text.Json;
using QuickJS.Aot;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionRuntime
{
    private void BindShortcutInspection(JsEngine engine) =>
        engine.SetGlobalFunction("__scriptShortcuts", call =>
            call.Engine.FromValueTask(ReadShortcutsAsync(call.Engine.ToString(call.Arg(0)))), 1);

    private ValueTask<string> ReadShortcutsAsync(string id) => OnScriptUiAsync(() =>
    {
        if (FindObservedPane(id) is not { } pane)
            return new(ScriptFailure("retired", "This pane has closed."));
        var actions = pane.CurrentActions;
        if (_application is not { } app) return new(ScriptFailure("unavailable", "No desktop window is attached."));
        var commands = TerminalShortcutCatalog.Commands(actions, TerminalExtensions.For(app)).Select(command =>
            new ScriptShortcutCommand(command.Id, command.Title, command.Group, command.Scope, command.Available,
                actions.Candidates(command.Id).Select(binding => ReadBinding(actions, command, binding)).Distinct().ToArray()))
            .ToArray();
        return new("{\"ok\":true,\"value\":" + JsonSerializer.Serialize(commands, ScriptJson.Default.ScriptShortcutCommandArray) + "}");
    });

    private static ScriptShortcutBinding ReadBinding(TerminalActions actions, TerminalShortcutCommand command,
        TerminalShortcutBinding binding) => new(binding.Chord.ConfigText, binding.Chord.Shortcut.ToString(),
            binding.Origin, command.Available && actions.IsEffective(binding), actions.Resolve(binding.Chord)?.CommandId);
}

internal sealed record ScriptShortcutCommand(string Id, string Title, string Group, string Scope, bool Available,
    ScriptShortcutBinding[] Bindings);
internal sealed record ScriptShortcutBinding(string Chord, string Display, string Origin, bool Effective, string? AssignedTo);
