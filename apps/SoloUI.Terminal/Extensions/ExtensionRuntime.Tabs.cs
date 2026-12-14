using System.Text.Json;
using QuickJS.Aot;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionRuntime
{
    private readonly List<TerminalView> _createdPanes = [];
    private Task _createdTabRetirement = Task.CompletedTask;

    private void BindTabs(JsEngine engine) => engine.SetGlobalFunction("__scriptTab", call => call.Engine.FromValueTask(
        ChangeTabAsync(call.Engine.ToString(call.Arg(0)))), 1);

    private ValueTask<string> ChangeTabAsync(string json)
    {
        ScriptTabRequest? request;
        try { request = JsonSerializer.Deserialize(json, ScriptJson.Default.ScriptTabRequest); }
        catch (JsonException) { request = null; }
        if (request is null) return new(ScriptFailure("invalid", "Supply a tab action and window."));
        return OnScriptUiAsync(async () =>
        {
            var window = Windows().FirstOrDefault(candidate => candidate.ScriptWindowId == request.Window);
            if (window is null) return ScriptFailure("retired", "This window has closed.");
            if (request.Action == "create")
            {
                if (request.Launch is { Executable: not { Length: > 0 } } ||
                    request.Launch?.Arguments?.Any(argument => argument is null) == true ||
                    request.Launch?.Directory is { } directory && (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory)))
                    return ScriptFailure("invalid", "Supply an executable and an available absolute working directory.");
                _createdPanes.RemoveAll(pane => pane.IsDisposed);
                var page = window.CreateAutomationTab(request.Title, request.Launch, request.Hidden, _createdPanes.Add);
                var pane = page.Content as TerminalView ?? throw new InvalidOperationException("A new terminal tab requires a pane.");
                if (await pane.LaunchResult.Task.WaitAsync(OperationCancellation) is { } failure)
                {
                    await window.RetireAutomationTabAsync(page);
                    return ScriptFailure("unavailable", failure);
                }
                var state = window.ReadScriptState().Tabs.FirstOrDefault(tab => tab.Id == window.ReadTabId(page));
                return state is null ? ScriptFailure("retired", "This tab has closed.")
                    : "{\"ok\":true,\"value\":" + JsonSerializer.Serialize(state, ScriptJson.Default.ScriptTab) + "}";
            }
            if (window.FindScriptTab(request.Tab) is not { } target)
                return ScriptFailure("retired", "This tab has closed.");
            bool changed = request.Action switch
            {
                "hide" => window.HideTab(target),
                "show" => window.ShowTab(target, request.Select),
                "close" => window.CloseAutomationTab(target),
                _ => false,
            };
            return changed ? "{\"ok\":true}" : ScriptFailure("invalid", "This tab cannot perform that action.");
        }, OperationCancellation);
    }

    private async Task RetireCreatedTabsAsync()
    {
        if (_application is null) return;
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_application.Dispatcher.CheckAccess()) await Retire();
        else
        {
            try { _application.Dispatcher.Post(Retire); }
            catch (InvalidOperationException) { return; }
        }
        await completed.Task.ConfigureAwait(false);

        async ValueTask Retire()
        {
            var failures = default(CleanupFailures);
            var panes = _createdPanes.ToArray();
            _createdPanes.Clear();
            var retired = new List<Task>(panes.Length + 1) { _createdTabRetirement };
            foreach (var pane in panes)
                failures.Capture((pane, retired), static state =>
                {
                    if (state.pane.IsDisposed) return;
                    state.pane.AutomationOwner = null;
                    if (state.pane.Window is TerminalWindow window) window.RetirePane(state.pane);
                    state.retired.Add(state.pane.Stop());
                    state.pane.Dispose();
                });
            var retirement = Task.WhenAll(retired);
            _createdTabRetirement = retirement;
            await retirement.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            failures.AddSettled(retirement);
            failures.Settle(completed);
        }
    }
}

internal sealed record ScriptTabRequest(string Action, Guid Window, Guid Tab, string? Title, bool Hidden,
    bool Select, ScriptServiceLaunch? Launch);
