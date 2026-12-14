using System.Runtime.CompilerServices;
using System.Text.Json;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class TerminalExtensions(Application application) : IAsyncDisposable
{
    private static readonly ConditionalWeakTable<Application, TerminalExtensions> _owners = new();
    internal static StringComparer PackagePaths { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly Dictionary<string, LoadedExtension> _loaded = new(PackagePaths);
    private readonly Dictionary<string, ExtensionRuntime> _loading = new(PackagePaths);
    private ExtensionRuntime? _scriptRuntime;
    private long _activatedAt;
    private TerminalServiceHub? _services;
    private bool _disposed;

    internal static TerminalExtensions For(Application application) => _owners.GetValue(application, static owner => new(owner));

    internal static void Retire(Application application)
    {
        if (_owners.TryGetValue(application, out var owner))
        {
            _owners.Remove(application);
            _ = owner.DisposeAsync().AsTask();
        }
    }

    internal IEnumerable<LoadedExtension> Loaded => _loaded.Values;
    internal event Action? Changed;
    internal TerminalServiceHub Services => _services ??= new(application);
    internal static bool HasServices(Application application) =>
        _owners.TryGetValue(application, out var owner) &&
        (owner._services is { HasSessions: true } || owner.HasNamedServices);

    internal void RecordActivation() => _activatedAt = DateTime.UtcNow.Ticks;

    internal static async Task<TerminalLaunchReply> ReceiveScriptAsync(Application application, ExtensionScriptRequest script,
        CancellationToken stop, Guid? instance = null)
    {
        var reply = new TaskCompletionSource<TerminalLaunchReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        try { application.Dispatcher.Post(Deliver); }
        catch (InvalidOperationException) { return TerminalLaunchReply.Refused; }
        try { return await reply.Task.WaitAsync(stop).ConfigureAwait(false); }
        catch (OperationCanceledException) { return new(true, "The receiving SoloTerm window closed during script execution."); }

        async ValueTask Deliver()
        {
            if (stop.IsCancellationRequested) return;
            if (!ExtensionRuntime.IsSupported || instance.HasValue && script.Instance != instance)
            {
                reply.TrySetResult(new(true, "The requested SoloTerm instance is unavailable."));
                return;
            }
            try { reply.TrySetResult(new(true, null, ScriptResult: await For(application).RouteScriptAsync(script, instance))); }
            catch (Exception failure) when (ExtensionRuntime.IsLoadError(failure) || failure is OperationCanceledException)
            {
                reply.TrySetResult(new(true, ExtensionSettings.FormatFailure(failure)));
            }
        }
    }

    private Task<string> RouteScriptAsync(ExtensionScriptRequest script, Guid? instance)
    {
        if (script.Service is { } service)
            return InvokeNamedServiceAsync(service).AsTask();

        var windows = application.Hosts.Select(host => host.Window).OfType<TerminalWindow>()
            .Where(window => window.CanInspect).Select(window => window.ReadScriptState()).ToArray();
        if (script.Inventory && instance is Guid id)
        {
            var host = new ScriptHostState(id, Environment.ProcessId, _activatedAt, windows, Services.List());
            return Task.FromResult(JsonSerializer.Serialize(host, ScriptJson.Default.ScriptHostState));
        }

        var window = script.Window is Guid windowId ? windows.FirstOrDefault(candidate => candidate.Id == windowId)
            : script.Pane is Guid paneId ? windows.FirstOrDefault(candidate => HasPane(candidate, paneId))
            : windows.FirstOrDefault(candidate => candidate.Active) ?? windows.FirstOrDefault();
        if (script.Window.HasValue && window is null)
            throw new InvalidOperationException("The requested SoloTerm window has closed.");
        if (script.Pane is Guid exactPane && (window is null || !HasPane(window, exactPane)))
            throw new InvalidOperationException("The requested SoloTerm pane is unavailable in the selected window.");
        var tab = window?.Tabs.FirstOrDefault(candidate => candidate.Selected);
        Guid? pane = script.Pane ?? tab?.Panes.FirstOrDefault(candidate => candidate.Active)?.Id ?? tab?.Panes.FirstOrDefault()?.Id;
        return RunScriptAsync(script with { Route = new(instance, window, pane) });

        static bool HasPane(ScriptWindow candidate, Guid paneId) => candidate.Tabs.Any(tab => tab.Panes.Any(pane => pane.Id == paneId));
    }

    private async Task<string> RunScriptAsync(ExtensionScriptRequest script)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (script.Unload)
        {
            var previous = _scriptRuntime;
            _scriptRuntime = null;
            if (previous is not null) await previous.DisposeAsync();
            return "undefined";
        }
        if (script.Source is null || string.IsNullOrEmpty(script.FileName) || script.Arguments is null ||
            !Path.IsPathFullyQualified(script.Directory ?? string.Empty))
            throw new InvalidDataException("Invalid script invocation.");
        if (_scriptRuntime is { IsLive: false } retired)
        {
            _scriptRuntime = null;
            await retired.DisposeAsync();
        }
        return await (_scriptRuntime ??= new ExtensionRuntime(application, path: null)).EvaluateAsync(script);
    }

    internal async ValueTask<LoadedExtension> LoadAsync(string path, Action<LoadedExtension>? onEnable = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!ExtensionRuntime.IsSupported) throw new InvalidOperationException("QuickJS is unavailable for this build.");
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim()));
        if (_loading.ContainsKey(full)) throw new InvalidOperationException("This package is already loading.");
        var runtime = new ExtensionRuntime(application, full);
        _loading.Add(full, runtime);
        bool installed = false;
        try
        {
            using var contributions = JsonDocument.Parse(await runtime.CallAsync("__extensionActivate"));
            var settings = ReadContributions(contributions.RootElement.GetProperty("settings"));
            var tabs = contributions.RootElement.GetProperty("tabs").EnumerateArray().Select(tab =>
                new ExtensionTabContribution(tab.GetProperty("id").GetString()!, tab.GetProperty("title").GetString()!,
                    tab.GetProperty("openOnEnable").GetBoolean())).ToArray();
            using var commandData = JsonDocument.Parse(await runtime.CallAsync("__extensionCommands"));
            var commands = ReadContributions(commandData.RootElement);
            ObjectDisposedException.ThrowIf(_disposed, this);
            _loaded.TryGetValue(full, out var previous);
            var loaded = new LoadedExtension(full, runtime, settings, tabs, commands);
            _loaded[full] = loaded;
            installed = true;
            previous?.Runtime.RetireOwnedWindows();
            var retirement = previous is null ? default : previous.Runtime.DisposeAsync();
            Changed?.Invoke();
            if (previous is null) onEnable?.Invoke(loaded);
            await retirement;
            if (previous is not null) await previous.Runtime.AwaitViewRetirementAsync();
            return loaded;
        }
        finally
        {
            _loading.Remove(full);
            if (!installed)
            {
                runtime.RetireOwnedWindows();
                await runtime.DisposeAsync();
            }
        }
    }

    internal async ValueTask<bool> DisableAsync(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim()));
        if (_loading.ContainsKey(full)) throw new InvalidOperationException("Wait for the package load to finish.");
        if (!_loaded.Remove(full, out var loaded)) return false;
        loaded.Runtime.RetireOwnedWindows();
        var retirement = loaded.Runtime.DisposeAsync();
        Changed?.Invoke();
        await retirement;
        await loaded.Runtime.AwaitViewRetirementAsync();
        await RetirePackageServicesAsync(full);
        return true;
    }

    private static ExtensionContribution[] ReadContributions(JsonElement values) => values.EnumerateArray().Select(value =>
        new ExtensionContribution(value.GetProperty("id").GetString()!, value.GetProperty("title").GetString()!)).ToArray();

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        var script = _scriptRuntime;
        _scriptRuntime = null;
        var previous = _loaded.Values.Select(extension => extension.Runtime).Concat(_loading.Values).ToArray();
        foreach (var runtime in previous) runtime.RetireOwnedWindows();
        _loaded.Clear();
        _loading.Clear();
        await RetireNamedServicesAsync();
        if (_services is { } services) await services.DisposeAsync();
        if (script is not null) await script.DisposeAsync();
        foreach (var runtime in previous)
        {
            await runtime.DisposeAsync();
            await runtime.AwaitViewRetirementAsync();
        }
    }
}

internal record ExtensionContribution(string Id, string Title);
internal sealed record ExtensionTabContribution(string Id, string Title, bool OpenOnEnable) : ExtensionContribution(Id, Title);
internal sealed record LoadedExtension(string Path, ExtensionRuntime Runtime,
    IReadOnlyList<ExtensionContribution> Settings, IReadOnlyList<ExtensionTabContribution> Tabs,
    IReadOnlyList<ExtensionContribution> Commands);
