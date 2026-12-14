namespace SoloUI.Terminal.Extensions;

internal sealed class TerminalServiceHub(Application application) : IAsyncDisposable
{
    private readonly Dictionary<Guid, Entry> _sessions = [];
    internal bool HasSessions => _sessions.Count != 0;

    internal ScriptServiceState[] List() => _sessions.Values.Select(Describe).ToArray();
    internal TerminalView? Find(Guid id) => _sessions.TryGetValue(id, out var entry) && !entry.Stopping ? entry.Pane : null;

    internal TerminalView? FindByPane(Guid id) =>
        _sessions.Values.FirstOrDefault(entry => !entry.Stopping && entry.Pane.ScriptId == id)?.Pane;

    internal async ValueTask<ServiceResult> StartAsync(string name, Guid windowId, ScriptServiceLaunch? request)
    {
        if (string.IsNullOrWhiteSpace(name) || request is { Executable: not { Length: > 0 } } ||
            request?.Arguments?.Any(argument => argument is null) == true)
            return Failed("invalid", "Supply a session name and a valid executable when launching a command.");
        if (_sessions.Values.Any(entry => string.Equals(entry.Name, name, StringComparison.Ordinal)))
            return Failed("exists", $"A terminal session named '{name}' already exists in this host.");
        if (FindWindow(windowId) is not { } window) return Failed("stale", "The selected window has closed.");
        if (request?.Directory is { } directory && (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory)))
            return Failed("invalid", "The requested working directory is unavailable.");
        var startup = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = request is null ? null : new TerminalCommand(request.Executable, request.Arguments ?? [], Hold: true);
        var pane = window.StartServicePane(name, command, request?.Directory, startup);
        var entry = new Entry(name, pane);
        _sessions.Add(pane.SessionId, entry);
        if (await startup.Task is not { } failure) return Success(entry);
        await StopAsync(pane.SessionId);
        return Failed("unavailable", failure);
    }

    internal ServiceResult Attach(Guid id, Guid? windowId)
    {
        if (!_sessions.TryGetValue(id, out var entry) || entry.Stopping)
            return Failed("stale", "The requested terminal session has retired.");
        var pane = entry.Pane;
        if (pane.Window is TerminalWindow current)
        {
            if (windowId != current.ScriptWindowId)
                return Failed("attached", "Detach the existing view before attaching the session to another window.");
            current.FocusNoticePane(pane);
            return Success(entry);
        }
        if (windowId is Guid window)
        {
            if (FindWindow(window) is not { } target) return Failed("stale", "The selected window has closed.");
            target.AttachServicePane(entry.Name, pane);
        }
        else
        {
            var created = new TerminalWindow(application, pane.Profile, servicePane: pane, serviceTitle: entry.Name);
            if (created.Show().Error is { } failure)
            {
                created.DetachServicePane(pane, closeEmptyWindow: false);
                created.Dispose();
                return Failed("unavailable", failure.Message);
            }
        }
        return Success(entry);
    }

    internal Result<string, Exception> AttachToSlot(Guid id, TerminalSlot target)
    {
        if (!_sessions.TryGetValue(id, out var entry) || entry.Stopping)
            return new(new InvalidOperationException("The requested terminal session has retired."));
        var pane = entry.Pane;
        if (target.Pane == pane) return new(pane.SessionId.ToString());
        if (target.Pane is not null)
            return new(new InvalidOperationException("Detach the current terminal before attaching another."));
        if (pane.Window is TerminalWindow current && !current.DetachServicePane(pane))
            return new(new InvalidOperationException("The terminal view is closing."));
        target.Present(pane);
        return new(pane.SessionId.ToString());
    }

    internal ServiceResult Detach(Guid id)
    {
        if (!_sessions.TryGetValue(id, out var entry) || entry.Stopping)
            return Failed("stale", "The requested terminal session has retired.");
        if (entry.Pane.Window is TerminalWindow window && !window.DetachServicePane(entry.Pane))
            return Failed("unavailable", "The terminal view is closing.");
        return Success(entry);
    }

    internal async ValueTask<ServiceResult> StopAsync(Guid id)
    {
        if (!_sessions.TryGetValue(id, out var entry) || entry.Stopping)
            return Failed("stale", "The requested terminal session has retired.");
        var detached = Detach(id);
        if (!detached.Ok) return detached;
        entry.Stopping = true;
        try { await entry.Pane.Stop(); }
        finally
        {
            entry.Pane.Dispose();
            _sessions.Remove(id);
        }
        return new(true, null, null, null);
    }

    private TerminalWindow? FindWindow(Guid id) => application.Hosts.Select(host => host.Window).OfType<TerminalWindow>()
        .FirstOrDefault(window => window.CanInspect && window.ScriptWindowId == id);

    private static ScriptServiceState Describe(Entry entry)
    {
        var pane = entry.Pane;
        return new(pane.SessionId, entry.Name, pane.ScriptId, (pane.Window as TerminalWindow)?.ScriptWindowId,
            pane.SavedDirectory ?? pane.Profile.WorkingDirectory, pane.Transport is TerminalSession { CanAcceptInput: true },
            pane.ExitCode);
    }

    private static ServiceResult Success(Entry entry) => new(true, Describe(entry), null, null);
    private static ServiceResult Failed(string code, string message) => new(false, null, code, message);

    public async ValueTask DisposeAsync()
    {
        var entries = _sessions.Values.ToArray();
        _sessions.Clear();
        var retirements = new Task[entries.Length];
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            if (entry.Pane.Window is TerminalWindow window) window.DetachServicePane(entry.Pane, closeEmptyWindow: false);
            retirements[i] = entry.Pane.Stop();
            entry.Pane.Dispose();
        }
        await Task.WhenAll(retirements).ConfigureAwait(false);
    }

    private sealed record Entry(string Name, TerminalView Pane)
    {
        internal bool Stopping { get; set; }
    }
}

internal sealed record ScriptServiceState(Guid Id, string Name, Guid PaneId, Guid? WindowId, string? Directory,
    bool Running, int? ExitCode);
internal sealed record ScriptServiceLaunch(string Executable, string[]? Arguments, string? Directory);
internal sealed record ServiceResult(bool Ok, ScriptServiceState? Value, string? Code, string? Message);
