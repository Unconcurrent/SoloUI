using System.Text.Json;
using QuickJS.Aot;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionRuntime
{
    private void BindDocking(JsEngine engine)
    {
        engine.SetGlobalFunction("__scriptDockSubscribe", call => call.Engine.FromValueTask(
            SubscribeDockingAsync(call.Engine.ToString(call.Arg(0)), call.Engine.ToInt32(call.Arg(2)))), 3);
        engine.SetGlobalFunction("__scriptDock", call => call.Engine.FromValueTask(
            ChangeDockingAsync(call.Engine.ToString(call.Arg(0)))), 1);
    }

    private ValueTask<string> SubscribeDockingAsync(string id, int subscription) => OnScriptUiAsync(() =>
    {
        var window = Guid.TryParse(id, out var identity) ? Windows().FirstOrDefault(item => item.ScriptWindowId == identity) : null;
        if (window is null) return new(ScriptFailure("retired", "This window has closed."));
        if (_terminalSubscriptions.ContainsKey(subscription))
            return new(ScriptFailure("invalid", "This terminal subscription already exists."));

        window.TabDockingChanged += Changed;
        window.ShowingRetired += Retired;
        _terminalSubscriptions.Add(subscription, () => { window.TabDockingChanged -= Changed; window.ShowingRetired -= Retired; });
        return new("{\"ok\":true}");

        void Changed(ScriptDockChange change) =>
            QueueTerminalEvent(subscription, JsonSerializer.Serialize(change, ScriptJson.Default.ScriptDockChange));

        void Retired()
        {
            if (_terminalSubscriptions.Remove(subscription, out var detach)) detach();
            if (IsLive) _ = DispatchTerminalEventAsync(subscription, null, final: true);
        }
    }, OperationCancellation);

    private ValueTask<string> ChangeDockingAsync(string json)
    {
        ScriptDockRequest? request;
        try { request = JsonSerializer.Deserialize(json, ScriptJson.Default.ScriptDockRequest); }
        catch (JsonException) { request = null; }
        if (request is null) return new(ScriptFailure("invalid", "Supply a terminal tab and its destination."));
        return OnScriptUiAsync(() =>
        {
            var window = Windows().FirstOrDefault(candidate => request.SourcePane is { } sourceId
                ? candidate.FindScriptPane(sourceId) is not null : candidate.ScriptWindowId == request.Window);
            if (window is null) return new(ScriptFailure("retired", "This window has closed."));

            bool moved;
            if (request.Pane is Guid target)
            {
                var edge = request.Edge switch
                {
                    "left" => TerminalDockEdge.Left,
                    "right" => TerminalDockEdge.Right,
                    "top" => TerminalDockEdge.Top,
                    "bottom" => TerminalDockEdge.Bottom,
                    _ => (TerminalDockEdge?)null,
                };
                if (edge is null) return new(ScriptFailure("invalid", "Supply a left, right, top or bottom edge."));
                if (window.FindScriptPane(target) is not { } pane)
                    return new(ScriptFailure("retired", "The source tab or destination pane is unavailable in this window."));
                if (request.SourcePane is { } sourceId && window.FindScriptPane(sourceId) is { } movingPane)
                    moved = window.MovePaneBeside(movingPane, pane, edge.Value);
                else if (request.SourcePane is not null)
                    return new(ScriptFailure("retired", "The source pane is unavailable in this window."));
                else if (window.FindScriptTab(request.Tab) is { } source)
                    moved = window.DockTab(source, pane, edge.Value);
                else if (window.FindDockedGroup(request.Tab) is { } docked)
                    moved = window.MoveDockedTab(docked, pane, edge.Value);
                else
                    return new(ScriptFailure("retired", "The source tab or destination pane is unavailable in this window."));
            }
            else
            {
                if (request.SourcePane is { } sourceId && window.FindScriptPane(sourceId) is { } movingPane)
                    moved = window.MoveToTab(movingPane, request.Index ?? window.TabCount);
                else if (request.SourcePane is null && window.FindDockedGroup(request.Tab) is { } group)
                    moved = window.ReturnDockedTab(group, request.Index ?? window.TabCount);
                else return new(ScriptFailure("retired", "The source pane or docked tab is unavailable in this window."));
            }

            return new(moved ? "{\"ok\":true}" : ScriptFailure("invalid", "This tab cannot move to that destination."));
        }, OperationCancellation);
    }
}
