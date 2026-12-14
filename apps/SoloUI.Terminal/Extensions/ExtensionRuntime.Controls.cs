using QuickJS.Aot;
using QuickJS.Aot.Binding;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionRuntime
{
    private readonly Dictionary<string, ExtensionView> _controlViews = new(StringComparer.Ordinal);
    private readonly List<Task> _retiringViews = [];

    internal void TrackViewRetirement(Task retirement)
    {
        _retiringViews.RemoveAll(static task => task.IsCompletedSuccessfully);
        if (!retirement.IsCompletedSuccessfully) _retiringViews.Add(retirement);
    }

    internal async Task AwaitViewRetirementAsync()
    {
        if (_retiringViews.Count == 0) return;
        var pending = _retiringViews.ToArray();
        _retiringViews.Clear();
        await Task.WhenAll(pending);
    }

    internal void AddControlView(string view, ExtensionView page) => _controlViews.Add(view, page);
    internal void RemoveControlView(string view) => _controlViews.Remove(view);

    internal void RetireOwnedWindows()
    {
        foreach (var view in _controlViews.Values.Where(view => view.IsOwnedWindow).ToArray())
            _ = view.DisposeAsync().AsTask();
    }

    private void BindControlViews(JsEngine engine, ExtensionPackage? package = null)
    {
        engine.SetGlobalFunction("__extensionReportError", call =>
        {
            System.Console.Error.WriteLine(call.Engine.ToString(call.Arg(0)));
            return null;
        }, 1);
        engine.SetGlobalFunction("__controlRead", call => call.Engine.FromValueTask(
            UseControlAsync(call.Engine.ToString(call.Arg(0)), call.Engine.ToInt32(call.Arg(1)), null)), 2);
        engine.SetGlobalFunction("__controlWrite", call => call.Engine.FromValueTask(
            UseControlAsync(call.Engine.ToString(call.Arg(0)), call.Engine.ToInt32(call.Arg(1)),
                call.Engine.ToString(call.Arg(2)))), 3);
        engine.SetGlobalFunction("__controlChildren", call => call.Engine.FromValueTask(
            SetControlChildrenAsync(call.Engine.ToString(call.Arg(0)), call.Engine.ToInt32(call.Arg(1)),
                call.Engine.ToString(call.Arg(2)))), 3);
        engine.SetGlobalFunction("__controlCall", call => call.Engine.FromValueTask(
            CallControlAsync(call.Engine.ToString(call.Arg(0)), call.Engine.ToInt32(call.Arg(1)),
                call.Engine.ToString(call.Arg(2)), call.Engine.ToString(call.Arg(3)))), 4);
        engine.SetGlobalFunction("__controlListen", call => call.Engine.FromValueTask(
            ListenToControlAsync(call.Engine.ToString(call.Arg(0)), call.Engine.ToInt32(call.Arg(1)),
                call.Engine.ToString(call.Arg(2)), call.Engine.ToBoolean(call.Arg(3)))), 4);
        engine.SetGlobalFunction("__extensionShowWindow", call => call.Engine.FromValueTask(
            ShowControlWindowAsync(call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)))), 2);
        if (package is not null) BindViewResources(engine, package);
        engine.Eval(ReadResource("control-api.js"), "soloterm-control-api.js");
    }

    private ValueTask<string> ShowControlWindowAsync(string id, string descriptor) => OnScriptUiAsync(async () =>
    {
        if (_controlViews.ContainsKey(id)) return ScriptFailure("invalid", "The window is already shown.");
        var view = new ExtensionView(this, _application!.Dispatcher, id);
        AddControlView(id, view);
        try
        {
            string outcome = view.OpenWindow(descriptor);
            if (outcome != JsViewValues.Success) await view.DisposeAsync();
            return outcome;
        }
        catch (Exception failure) when (IsLoadError(failure) || failure is KeyNotFoundException or FormatException)
        {
            await view.DisposeAsync();
            return ScriptFailure("invalid", failure.Message);
        }
    });

    private ValueTask<string> UseControlAsync(string view, int id, string? values) => OnScriptUiAsync(() =>
        new(_controlViews.TryGetValue(view, out var page) ? page.UseControl(id, values) :
            ScriptFailure("retired", "This control's view has closed.")));

    private ValueTask<string> SetControlChildrenAsync(string view, int id, string children) => OnScriptUiAsync(() =>
        new(_controlViews.TryGetValue(view, out var page) ? page.SetChildren(id, children) :
            ScriptFailure("retired", "This control's view has closed.")));

    private ValueTask<string> CallControlAsync(string view, int id, string method, string args) => OnScriptUiAsync(() =>
        _controlViews.TryGetValue(view, out var page) ? page.CallControlAsync(id, method, args) :
            new(ScriptFailure("retired", "This control's view has closed.")));

    private ValueTask<string> ListenToControlAsync(string view, int id, string name, bool enabled) => OnScriptUiAsync(() =>
        new(_controlViews.TryGetValue(view, out var page) ? page.Listen(id, name, enabled) :
            ScriptFailure("retired", "This control's view has closed.")));
}
