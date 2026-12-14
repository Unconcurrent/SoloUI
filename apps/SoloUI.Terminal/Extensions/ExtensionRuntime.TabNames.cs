using System.Text.Json;
using QuickJS.Aot;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionRuntime
{
    private void BindTabNaming(JsEngine engine)
    {
        engine.SetGlobalFunction("__tabNaming", call => call.Engine.FromValueTask(ReadTabNamingAsync(
            call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)))), 2);
        engine.SetGlobalFunction("__tabSetName", call => call.Engine.FromValueTask(SetTabNameAsync(
            call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)), call.Engine.ToString(call.Arg(2)))), 3);
        engine.SetGlobalFunction("__tabPromptName", call => call.Engine.FromValueTask(PromptTabNameAsync(
            call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)))), 2);
    }

    private TerminalWindow? NamingWindow(string id) =>
        Guid.TryParse(id, out var key) ? Windows().FirstOrDefault(window => window.ScriptWindowId == key) : null;

    private ValueTask<string> ReadTabNamingAsync(string windowId, string tabId) => OnScriptUiAsync(() =>
    {
        if (!Guid.TryParse(tabId, out var id) || NamingWindow(windowId) is not { } window ||
            window.FindScriptTab(id) is not { } tab || window.ReadScriptTabNaming(tab) is not { } state)
            return new(ScriptFailure("unavailable", "This tab cannot be renamed."));
        return new("{\"ok\":true,\"value\":" + JsonSerializer.Serialize(state, ScriptJson.Default.ScriptTabNaming) + "}");
    }, OperationCancellation);

    private ValueTask<string> SetTabNameAsync(string windowId, string tabId, string json) => OnScriptUiAsync(() =>
    {
        if (!Guid.TryParse(tabId, out var id) || NamingWindow(windowId) is not { } window ||
            window.FindScriptTab(id) is not { } tab)
            return new(ScriptFailure("retired", "This tab has closed."));
        var request = JsonSerializer.Deserialize(json, ScriptJson.Default.ScriptTabNameRequest);
        if (request is null) return new(ScriptFailure("invalid", "Supply a name or null to use the automatic name."));
        return new(window.SetTabName(tab, request.Name, request.ExpectedDirectory) is { } error
            ? ScriptFailure("name-refused", error) : "{\"ok\":true}");
    }, OperationCancellation);

    private ValueTask<string> PromptTabNameAsync(string windowId, string tabId) => OnScriptUiAsync(async () =>
    {
        if (!Guid.TryParse(tabId, out var id) || NamingWindow(windowId) is not { } window ||
            window.FindScriptTab(id) is not { } tab || window.ReadScriptTabNaming(tab) is null)
            return ScriptFailure("unavailable", "This tab cannot be renamed.");
        bool accepted = await window.PromptTabNameAsync(tab);
        return accepted ? "{\"ok\":true,\"value\":true}" : "{\"ok\":true,\"value\":false}";
    }, OperationCancellation);
}

internal sealed record ScriptTabNaming(string? Directory, bool ReportedDirectory, string AutomaticName, string? CustomName, bool Editable);
internal sealed record ScriptTabNameRequest(string? Name, string? ExpectedDirectory);
