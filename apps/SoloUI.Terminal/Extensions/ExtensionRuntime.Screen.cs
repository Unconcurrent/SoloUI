using System.Text.Json;
using QuickJS.Aot;
using SoloUI.Controls.Terminal;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionRuntime
{
    private readonly Dictionary<int, Action> _terminalSubscriptions = [];
    internal int TerminalSubscriptionCount => _terminalSubscriptions.Count;

    private void BindScreenObservation(JsEngine engine)
    {
        engine.SetGlobalFunction("__screenEdit", call => call.Engine.FromValueTask(ReplaceGraphemeAsync(
            call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)), OperationCancellation)), 2);
        engine.SetGlobalFunction("__screenEditBatch", call => call.Engine.FromValueTask(ReplaceGraphemesAsync(
            call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)))), 2);
        engine.SetGlobalFunction("__screenRows", call => call.Engine.FromValueTask(ReadRowsAsync(
            call.Engine.ToString(call.Arg(0)), call.Engine.ToInt32(call.Arg(1)), call.Engine.ToInt32(call.Arg(2)))), 3);
        engine.SetGlobalFunction("__screenSubscribe", call => call.Engine.FromValueTask(SubscribeTerminalAsync(
            call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)), call.Engine.ToInt32(call.Arg(2)))), 3);
        engine.SetGlobalFunction("__screenUnsubscribe", call => call.Engine.FromValueTask(UnsubscribeTerminalAsync(
            call.Engine.ToInt32(call.Arg(0)))), 1);
    }

    private ValueTask<string> ReplaceGraphemeAsync(string id, string json, CancellationToken cancellation) => OnScriptUiAsync(() =>
    {
        if (FindObservedPane(id) is not { } pane) return new(ScriptFailure("retired", "This pane has closed."));
        ScriptScreenEdit? edit;
        try { edit = JsonSerializer.Deserialize(json, ScriptJson.Default.ScriptScreenEdit); }
        catch (JsonException) { return new(ScriptFailure("invalid", "Use a screen revision and one grapheme replacement.")); }
        if (edit is not { Expected: not null, Replacement: not null })
            return new(ScriptFailure("invalid", "Use a screen revision and one grapheme replacement."));
        var result = pane.ReplaceGrapheme(edit.ExpectedRevision, edit.Alternate, edit.Row, edit.Column, edit.Expected, edit.Replacement);
        return new(EditResult(result, pane));
    }, cancellation);

    private ValueTask<string> ReadRowsAsync(string id, int first, int count) => OnScriptUiAsync(() =>
        new(FindObservedPane(id) is { } pane ? ReadPaneGrid(pane, first, count) : ScriptFailure("retired", "This pane has closed.")),
        OperationCancellation);

    private ValueTask<string> ReplaceGraphemesAsync(string id, string json) => OnScriptUiAsync(() =>
    {
        if (FindObservedPane(id) is not { } pane) return new(ScriptFailure("retired", "This pane has closed."));
        ScriptScreenEditBatch? edit;
        try { edit = JsonSerializer.Deserialize(json, ScriptJson.Default.ScriptScreenEditBatch); }
        catch (JsonException) { edit = null; }
        if (edit is not { Buffer: "screen" or "timeline", Changes.Length: > 0 })
            return new(ScriptFailure("invalid", "Supply a screen revision, buffer and at least one replacement."));
        var result = pane.ReplaceGraphemes(edit.ExpectedRevision, edit.Alternate, edit.Buffer == "timeline", edit.Changes);
        return new(EditResult(result, pane));
    }, OperationCancellation);

    private static string EditResult(TerminalEditResult result, TerminalView pane) => result switch
    {
        TerminalEditResult.Applied => FormattableString.Invariant($"{{\"ok\":true,\"value\":{pane.ScreenRevision}}}"),
        TerminalEditResult.Stale => ScriptFailure("stale", "The terminal model has changed. Read the screen again."),
        TerminalEditResult.Held => ScriptFailure("busy", "The terminal is holding synchronized output."),
        _ => ScriptFailure("invalid", "Replace distinct leading graphemes with text of the same cell width."),
    };

    private ValueTask<string> SubscribeTerminalAsync(string id, string eventName, int subscription) => OnScriptUiAsync(() =>
    {
        if (FindObservedPane(id) is not { } pane) return new(ScriptFailure("retired", "This pane has closed."));
        if (_terminalSubscriptions.ContainsKey(subscription))
            return new(ScriptFailure("invalid", "This terminal subscription already exists."));
        Action remove;
        switch (eventName)
        {
            case "updated":
                pane.ModelUpdated += Updated;
                remove = () => pane.ModelUpdated -= Updated;
                break;
            case "paint":
                pane.GridPresented += Painted;
                remove = () => pane.GridPresented -= Painted;
                break;
            case "code":
                pane.ControlCode += Code;
                remove = () => pane.ControlCode -= Code;
                break;
            case "output":
                pane.BytesAppended += Output;
                remove = () => pane.BytesAppended -= Output;
                break;
            case "retired": remove = static () => { }; break;
            default:
                return new(ScriptFailure("invalid", "Unknown terminal event."));
        }
        pane.ObservationRetired += Retired;
        _terminalSubscriptions.Add(subscription, () => { remove(); pane.ObservationRetired -= Retired; });
        return new("{\"ok\":true}");

        void Updated(TerminalModelUpdate value) =>
            QueueTerminalEvent(subscription, JsonSerializer.Serialize(value, ScriptJson.Default.TerminalModelUpdate));
        void Painted(TerminalPaint value) =>
            QueueTerminalEvent(subscription, JsonSerializer.Serialize(new ScriptGridPaint(value.Paint, value.Revision,
                value.OutputRevision, value.Alternate, value.LiveEnd, value.ViewportTop, value.ViewportTopPadding,
                value.Rows, value.Columns),
                ScriptJson.Default.ScriptGridPaint));
        void Code(TerminalControlCode value) =>
            QueueTerminalEvent(subscription, JsonSerializer.Serialize(value, ScriptJson.Default.TerminalControlCode));
        void Output(TerminalOutput value) => QueueTerminalEvent(subscription, JsonSerializer.Serialize(
            new ScriptTerminalOutput(value.Offset, value.OutputRevision, value.Bytes), ScriptJson.Default.ScriptTerminalOutput));
        void Retired()
        {
            if (_terminalSubscriptions.Remove(subscription, out var detach)) detach();
            if (IsLive) _ = DispatchTerminalEventAsync(subscription, eventName == "retired" ? "{}" : null, final: true);
        }
    }, OperationCancellation);

    private ValueTask<string> UnsubscribeTerminalAsync(int subscription) => OnScriptUiAsync(() =>
    {
        if (_terminalSubscriptions.Remove(subscription, out var remove)) remove();
        return new("{\"ok\":true}");
    });

    private void QueueTerminalEvent(int subscription, string json)
    {
        if (IsLive) _ = DispatchTerminalEventAsync(subscription, json);
    }

    private async Task DispatchTerminalEventAsync(int subscription, string? json, bool final = false)
    {
        try { await CallAsync("__terminalDeliver", subscription, json, final).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!IsLive) { }
        catch (Exception failure) when (IsLoadError(failure))
        {
            await System.Console.Error.WriteLineAsync(ExtensionSettings.FormatFailure(failure)).ConfigureAwait(false);
        }
    }

    private void RetireTerminalSubscriptions()
    {
        if (_application is null) return;
        var dispatcher = _application.Dispatcher;
        if (dispatcher.CheckAccess()) { Detach(); return; }
        try { dispatcher.Post(Detach); }
        catch (InvalidOperationException) { }

        void Detach()
        {
            foreach (var remove in _terminalSubscriptions.Values) remove();
            _terminalSubscriptions.Clear();
        }
    }
}

internal sealed record ScriptScreenEdit(ulong ExpectedRevision, bool Alternate, int Row, int Column, string Expected, string Replacement);
internal sealed record ScriptScreenEditBatch(ulong ExpectedRevision, bool Alternate, string Buffer, TerminalGraphemeReplacement[] Changes);
internal sealed record ScriptGridPaint(ulong Paint, ulong Revision, ulong OutputRevision, bool Alternate, bool LiveEnd,
    int ViewportTop, int ViewportTopPadding, int Rows, int Columns);
internal sealed record ScriptTerminalOutput(long Offset, ulong OutputRevision, byte[] Base64);
