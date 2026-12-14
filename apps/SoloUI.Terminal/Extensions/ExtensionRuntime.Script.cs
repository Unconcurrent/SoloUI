using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using QuickJS.Aot;
using QuickJS.Aot.Binding;
using SoloUI.Controls.Terminal;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionRuntime
{
    private void BindScript(JsEngine engine, JsBindingCatalog catalog)
    {
        using var scope = engine.OpenScope();
        engine.SetGlobal("__scriptDesktop", _application is not null);
        engine.SetGlobalFunction("require", call => catalog.Require(call.Engine.ToString(call.Arg(0))), 1);
        BindTerminal(engine);
        BindServices(engine, packagePath: null, canStart: _application is not null);
        BindControlViews(engine);
        engine.SetGlobalFunction("__notify", call => call.Engine.FromValueTask(NotifyAsync(call.Engine.ToString(call.Arg(0)))), 1);
        engine.Eval(ReadResource("script.js"), "soloterm-script-runtime.js");
    }

    private void BindTerminal(JsEngine engine)
    {
        engine.SetGlobalFunction("__scriptWindows", call => call.Engine.FromValueTask(ReadWindowsAsync()), 0);
        engine.SetGlobalFunction("__scriptScreen", call =>
            call.Engine.FromValueTask(ReadScreenAsync(call.Engine.ToString(call.Arg(0)))), 1);
        engine.SetGlobalFunction("__scriptWrite", call => call.Engine.FromValueTask(
            WriteInputAsync(call.Engine.ToString(call.Arg(0)), Encoding.UTF8.GetBytes(call.Engine.ToString(call.Arg(1))),
                OperationCancellation)), 2);
        engine.SetGlobalFunction("__scriptWriteBytes", call => call.Engine.FromValueTask(
            WriteInputAsync(call.Engine.ToString(call.Arg(0)), call.Engine.ToBytes(call.Arg(1)), OperationCancellation)), 2);
        engine.SetGlobalFunction("__terminalServices", call => call.Engine.FromValueTask(
            UseTerminalServicesAsync(call.Engine.ToString(call.Arg(0)), OperationCancellation)), 1);
        BindShortcutInspection(engine);
        BindTabNaming(engine);
        BindScreenObservation(engine);
        BindObjectData(engine);
        BindDocking(engine);
        BindTabs(engine);
        engine.Eval(ReadResource("terminal-api.js"), "soloterm-terminal-api.js");
    }

    private IEnumerable<TerminalWindow> Windows() => _application!.Hosts.Select(host => host.Window).OfType<TerminalWindow>()
        .Where(window => window.CanInspect);

    private ValueTask<string> ReadWindowsAsync() => _application is null ? new("[]") : OnScriptUiAsync(() =>
        new ValueTask<string>(JsonSerializer.Serialize(Windows().Select(window => window.ReadScriptState()).ToArray(),
            ScriptJson.Default.ScriptWindowArray)));

    private ValueTask<string> ReadScreenAsync(string id) => OnScriptUiAsync(() =>
    {
        if (FindObservedPane(id) is not { } pane) return new(ScriptFailure("retired", "This pane has closed."));
        return new(ReadPaneGrid(pane));
    }, OperationCancellation);

    private static string ReadPaneGrid(TerminalView pane, int? firstTimelineRow = null, int timelineRows = 0)
    {
        var screen = pane.Screen;
        int first = firstTimelineRow ?? screen.HistoryCount;
        if (first < 0 || first > screen.TimelineLength || timelineRows is < 0 or > 512)
            return ScriptFailure("invalid", "Request a valid starting row and up to 512 timeline rows.");
        var rows = new ScriptRow[firstTimelineRow is null ? screen.Rows : Math.Min(timelineRows, screen.TimelineLength - first)];
        for (int i = 0; i < rows.Length; i++)
        {
            var row = screen.TimelineRow(first + i);
            var graphemes = new List<ScriptGrapheme>();
            for (int column = 0; column < row.Used; column++)
            {
                var cell = row.Cells[column];
                if (cell.Continuation || cell.Text is not { } text) continue;
                var style = cell.Style;
                graphemes.Add(new(column, text, cell.Width, ReadColor(style.Foreground), ReadColor(style.Background),
                    (int)style.Effects, cell.Link, cell.OutputDirectory, screen.IsSelected(row, cell)));
            }
            rows[i] = new(row.PlainText(0, row.Used), row.Wrapped, graphemes.ToArray());
        }
        var capture = new ScriptScreen(pane.ScreenRevision, pane.OutputRevision, screen.Columns, screen.IsAlternate,
            screen.CursorRow, screen.CursorColumn, rows, first, screen.HistoryCount, screen.TimelineLength, pane.ViewportTop,
            pane.ViewportTopPadding);
        return "{\"ok\":true,\"value\":" + JsonSerializer.Serialize(capture, ScriptJson.Default.ScriptScreen) + "}";

        static ScriptTerminalColor ReadColor(TerminalColor color) => new(color.Kind switch
        {
            TerminalColorKind.Palette => "palette",
            TerminalColorKind.Rgb => "rgb",
            _ => "default",
        }, color.Value);
    }

    private ValueTask<string> UseTerminalServicesAsync(string json, CancellationToken cancellation)
    {
        var request = JsonSerializer.Deserialize(json, ScriptJson.Default.ScriptServiceRequest);
        if (request is null) return new(ScriptFailure("invalid", "Supply a terminal service action."));
        if (_application is null && request.Action == "list") return new("{\"ok\":true,\"value\":[]}");
        return OnScriptUiAsync(Act, cancellation);

        async ValueTask<string> Act()
        {
            var hub = TerminalExtensions.For(_application!).Services;
            if (request.Action == "list")
                return "{\"ok\":true,\"value\":" + JsonSerializer.Serialize(hub.List(), ScriptJson.Default.ScriptServiceStateArray) + "}";
            if (request.Action == "screen")
                return hub.Find(request.Id) is { } retained ? ReadPaneGrid(retained)
                    : ScriptFailure("stale", "The requested terminal session has retired.");
            if (request.Action == "pane")
            {
                if (hub.Find(request.Id) is not { } observed) return ScriptFailure("stale", "The requested terminal session has retired.");
                var state = new ScriptPane(observed.ScriptId, observed.SavedDirectory ?? observed.Profile.WorkingDirectory,
                    observed.IsFocused, observed.HasRunningCommand, observed.IsElevated,
                    observed.Transport is TerminalSession { CanAcceptInput: true });
                return "{\"ok\":true,\"value\":" + JsonSerializer.Serialize(state, ScriptJson.Default.ScriptPane) + "}";
            }
            ServiceResult result;
            switch (request.Action)
            {
                case "start" when request.Window is Guid window && request.Name is { } name:
                    result = await hub.StartAsync(name, window, request.Launch);
                    break;
                case "attach": result = hub.Attach(request.Id, request.Window); break;
                case "detach": result = hub.Detach(request.Id); break;
                case "stop": result = await hub.StopAsync(request.Id); break;
                default: return ScriptFailure("invalid", "Supply a window or session ID for this action.");
            }
            return JsonSerializer.Serialize(result, ScriptJson.Default.ServiceResult);
        }
    }

    private async ValueTask<string> WriteInputAsync(string id, byte[] bytes, CancellationToken request)
    {
        using var linked = request == _lifetime ? null : CancellationTokenSource.CreateLinkedTokenSource(request, _lifetime);
        var cancellation = linked?.Token ?? _lifetime;
        return await OnScriptUiAsync(Send, cancellation).ConfigureAwait(false);

        async ValueTask<string> Send()
        {
            if (FindObservedPane(id) is not { } pane) return ScriptFailure("retired", "This pane has closed.");
            if (pane.Transport is not TerminalSession session ||
                !await session.TrySendInputAsync(bytes, cancellation))
                return ScriptFailure("unavailable", "This pane no longer accepts input.");
            if (bytes.Length != 0 && ReferenceEquals(pane.Transport, session)) pane.OnTerminalInput();
            return "{\"ok\":true}";
        }
    }

    private TerminalView? FindPane(string id)
    {
        if (!Guid.TryParse(id, out var paneId)) return null;
        foreach (var window in Windows())
            if (window.FindScriptPane(paneId) is { } pane) return pane;
        return null;
    }

    private TerminalView? FindObservedPane(string id) => FindPane(id) ??
        (Guid.TryParse(id, out var key) ? TerminalExtensions.For(_application!).Services.FindByPane(key) : null);

    private async ValueTask<string> OnScriptUiAsync(Func<ValueTask<string>> operation, CancellationToken? request = null)
    {
        if (_application is null) return ScriptFailure("unavailable", "No desktop window is attached.");
        var cancellation = request ?? _lifetime;
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try { _application.Dispatcher.Post(Deliver); }
        catch (InvalidOperationException) { return ScriptFailure("retired", "The desktop session has closed."); }
        return await result.Task.WaitAsync(cancellation).ConfigureAwait(false);

        async ValueTask Deliver()
        {
            if (!IsLive || cancellation.IsCancellationRequested) { result.TrySetCanceled(cancellation); return; }
            try { result.TrySetResult(await operation()); }
            catch (OperationCanceledException failure) { result.TrySetCanceled(failure.CancellationToken); }
            catch (Exception failure) when (IsLoadError(failure)) { result.TrySetException(failure); }
        }
    }

    internal static string ScriptFailure(string code, string message) =>
        $"{{\"ok\":false,\"code\":\"{code}\",\"message\":\"{JsonEncodedText.Encode(message)}\"}}";
}

internal sealed record ExtensionScriptRequest(string Source, string FileName, string Directory, string[] Arguments, bool Unload = false,
    bool Inventory = false, Guid? Instance = null, Guid? Window = null, Guid? Pane = null, ScriptRoute? Route = null,
    NamedServiceCall? Service = null);
internal sealed record ScriptRoute(Guid? Instance, ScriptWindow? Window, Guid? Pane);
internal sealed record ScriptHostState(Guid Id, int ProcessId, long ActivatedAt, ScriptWindow[] Windows, ScriptServiceState[] Services);
internal sealed record ScriptServiceRequest(string Action, Guid Id, string? Name, Guid? Window, ScriptServiceLaunch? Launch);
internal sealed record ScriptWindow(Guid Id, string Title, bool Active, ScriptTab[] Tabs, ScriptDockedTab[] DockedTabs);
internal sealed record ScriptDockedTab(Guid Id, string Title, Guid ParentTabId, string Edge, ScriptPane[] Panes);
internal sealed record ScriptDockRequest(Guid Window, Guid Tab, Guid? Pane, string? Edge, int? Index, Guid? SourcePane = null);
internal sealed record ScriptDockChange(string Kind, Guid TabId, Guid ParentTabId, string Edge, Guid? TargetPaneId, int? Index);
internal sealed record ScriptTab(Guid Id, string Title, bool Selected, ScriptPane[] Panes, bool Hidden = false);
internal sealed record ScriptPane(Guid Id, string? Directory, bool Active, bool CommandRunning, bool Elevated, bool AcceptsInput);
internal readonly record struct ScriptTerminalColor(string Kind, int Value);
internal sealed record ScriptGrapheme(int Column, string Text, int Width, ScriptTerminalColor Foreground,
    ScriptTerminalColor Background, int Effects, string? Link, string? Directory, bool Selected);
internal sealed record ScriptRow(string Text, bool Wrapped, ScriptGrapheme[] Graphemes);
internal sealed record ScriptScreen(ulong Revision, ulong OutputRevision, int Columns, bool Alternate, int CursorRow,
    int CursorColumn, ScriptRow[] Rows, int FirstRow, int HistoryRows, int TimelineRows, int ViewportTop, int ViewportTopPadding);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ScriptWindow[]))]
[JsonSerializable(typeof(ScriptTab))]
[JsonSerializable(typeof(ScriptTabRequest))]
[JsonSerializable(typeof(ScriptShortcutCommand[]))]
[JsonSerializable(typeof(ScriptTabNaming))]
[JsonSerializable(typeof(ScriptTabNameRequest))]
[JsonSerializable(typeof(ScriptDockRequest))]
[JsonSerializable(typeof(ScriptDockChange))]
[JsonSerializable(typeof(ScriptPane))]
[JsonSerializable(typeof(ScriptHostState))]
[JsonSerializable(typeof(ScriptHostState[]))]
[JsonSerializable(typeof(ScriptRoute))]
[JsonSerializable(typeof(ScriptServiceRequest))]
[JsonSerializable(typeof(ScriptServiceState[]))]
[JsonSerializable(typeof(ServiceResult))]
[JsonSerializable(typeof(ScriptScreen))]
[JsonSerializable(typeof(ScriptScreenEdit))]
[JsonSerializable(typeof(ScriptScreenEditBatch))]
[JsonSerializable(typeof(TerminalModelUpdate))]
[JsonSerializable(typeof(ScriptGridPaint))]
[JsonSerializable(typeof(ScriptTerminalOutput))]
[JsonSerializable(typeof(TerminalControlCode))]
[JsonSerializable(typeof(NamedServiceCall))]
[JsonSerializable(typeof(string[]))]
internal sealed partial class ScriptJson : JsonSerializerContext;
