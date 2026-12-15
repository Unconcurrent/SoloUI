using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using QuickJS.Aot;
using QuickJS.Aot.Binding;
using QuickJS.Aot.TypeScript;

namespace SoloUI.Terminal.Extensions;

internal sealed partial class ExtensionRuntime : IAsyncDisposable
{
    private readonly Application? _application;
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _lifetime;
    private readonly TaskCompletionSource<JsEngine> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _worker;
    private readonly SemaphoreSlim? _scripts;
    private CancellationToken? _requestCancellation;
    private int _retired;

    internal ExtensionRuntime(Application? application, string? path, bool service = false)
    {
        _application = application;
        _scripts = path is null ? new(1) : null;
        _lifetime = _stop.Token;
        _worker = Task.Factory.StartNew(() => Run(path, service), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    internal bool IsLive => Volatile.Read(ref _retired) == 0 && !_lifetime.IsCancellationRequested;
    private CancellationToken OperationCancellation => _requestCancellation ?? _lifetime;

    internal static bool IsSupported => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 => OperatingSystem.IsWindows() || OperatingSystem.IsLinux(),
        Architecture.Arm => OperatingSystem.IsLinux(),
        Architecture.Arm64 => OperatingSystem.IsMacOS(),
        _ => false,
    };

    internal Task<string> CallAsync(string name, params object?[] arguments) => UseEngineAsync(engine =>
        engine.Call(name, static (owner, javascript) => owner.ToString(javascript), arguments, _lifetime), _lifetime);

    internal async Task<string> EvaluateAsync(ExtensionScriptRequest request, CancellationToken cancellation = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_lifetime, cancellation);
        stop.CancelAfter(TimeSpan.FromSeconds(20));
        await _scripts!.WaitAsync(stop.Token).ConfigureAwait(false);
        try
        {
            var evaluation = EvaluateRequestAsync(request, stop.Token);
            await ((Task)evaluation).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            var retirement = RetireCreatedTabsAsync();
            await retirement.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            var failures = default(CleanupFailures);
            failures.AddSettled(evaluation);
            failures.AddSettled(retirement);
            failures.ThrowIfAny();
            return await evaluation.ConfigureAwait(false);
        }
        finally { _scripts.Release(); }
    }

    private async Task<string> EvaluateRequestAsync(ExtensionScriptRequest request, CancellationToken cancellation)
    {
        try
        {
            return await UseEngineAsync(engine =>
            {
                using var scope = engine.OpenScope();
                _requestCancellation = cancellation;
                engine.SetGlobal("__scriptDirectory", request.Directory);
                engine.SetGlobal("__scriptArgs", engine.FromArray(request.Arguments, engine.From));
                engine.SetGlobal("__scriptRoute", System.Text.Json.JsonSerializer.Serialize(request.Route, ScriptJson.Default.ScriptRoute));
                engine.Eval("__scriptBegin(__scriptDirectory, __scriptArgs, JSON.parse(__scriptRoute));");
                try
                {
                    return engine.Evaluate(request.Source, static (owner, value) => owner.ToJson(value), request.FileName,
                        cancellationToken: cancellation);
                }
                catch (JsException failure) when (engine.DeadlineExpired)
                {
                    throw new OperationCanceledException("The script reached its execution deadline.", failure, cancellation);
                }
            }, cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
        {
            await _stop.CancelAsync().ConfigureAwait(false);
            RetireTerminalSubscriptions();
            throw new JsException("Script cancelled and its realm retired. Input already admitted may have reached the shell.");
        }
    }

    private async Task<string> UseEngineAsync(Func<JsEngine, ValueTask<string>> call, CancellationToken cancellation)
    {
        var engine = await _ready.Task.WaitAsync(cancellation).ConfigureAwait(false);
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.Post(() =>
        {
            if (cancellation.IsCancellationRequested) { result.TrySetCanceled(cancellation); return; }
            try
            {
                _ = CompleteAsync(call(engine), result);
            }
            catch (OperationCanceledException failure) { result.TrySetCanceled(failure.CancellationToken); }
            catch (Exception error) when (error is not StackOverflowException) { result.TrySetException(Reported(error)); }
        });
        return await result.Task.WaitAsync(cancellation).ConfigureAwait(false);
    }

    private static async Task CompleteAsync(ValueTask<string> value, TaskCompletionSource<string> result)
    {
        try { result.TrySetResult(await value.ConfigureAwait(false)); }
        catch (OperationCanceledException error) { result.TrySetCanceled(error.CancellationToken); }
        catch (Exception error) when (error is not StackOverflowException) { result.TrySetException(Reported(error)); }
    }

    private void Run(string? path, bool service)
    {
        try
        {
            _lifetime.ThrowIfCancellationRequested();
            using var engine = new JsEngine(new() { BindingCancellation = _lifetime });
            using var catalog = new JsBindingCatalog(engine, ExtensionBindings.Modules);
            if (path is null) BindScript(engine, catalog);
            else BindPackage(engine, catalog, path, service);
            _ready.TrySetResult(engine);
            while (!_lifetime.IsCancellationRequested)
            {
                engine.SetDeadline(TimeSpan.FromSeconds(2));
                bool worked;
                try { worked = engine.DoWork(); }
                finally { engine.ClearDeadline(); }
                if (!worked) engine.WaitForWork(_lifetime);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { _ready.TrySetCanceled(_lifetime); }
        catch (Exception error) when (error is not StackOverflowException)
        {
            if (!_ready.TrySetException(Reported(error))) _stop.Cancel();
        }
        finally { _ = RetireCreatedTabsAsync(); }
    }

    private static Exception Reported(Exception error)
    {
        if (IsLoadError(error)) { return error; }
        TerminalFaults.ReportWorker(error, "extension worker");
        return new InvalidOperationException("Extension worker failed.", error);
    }

    internal static bool IsLoadError(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or
        ArgumentException or
        InvalidOperationException or JsException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or
        System.Text.Json.JsonException or TypeInitializationException;

    private void BindPackage(JsEngine engine, JsBindingCatalog catalog, string path, bool service)
    {
        string entry = service ? "service.ts" : _application is null ? "cli.ts" : ExtensionCompilation.DesktopEntry;
        var package = ExtensionPackage.Read(path, entry);
        var compilation = new ExtensionCompilation(package, entry);
        var modules = PreparedExtensionModules.TryRead(ExtensionBindings.AuthoringDirectory, compilation);
        if (modules is null)
        {
            using var compiler = new TypeScriptCompiler();
            modules = compilation.Compile(compiler);
        }
        _lifetime.ThrowIfCancellationRequested();
        Bind(engine, package, modules, catalog, entry);
    }

    private void Bind(JsEngine engine, ExtensionPackage package, IReadOnlyDictionary<string, string> modules,
        JsBindingCatalog catalog, string entry)
    {
        using var scope = engine.OpenScope();
        engine.SetGlobalFunction("__readModule", call =>
        {
            string name = call.Engine.ToString(call.Arg(0));
            return modules.TryGetValue(name, out var source)
                ? call.Engine.From(source) : throw new JsTypeError($"Unknown module '{name}'.");
        }, 1);
        engine.SetGlobalFunction("__resolveModule", call =>
            call.Engine.From(ResolveModule(modules, call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)))), 2);
        engine.SetGlobalFunction("__readAsset", call => call.Engine.From(package.ReadText(call.Engine.ToString(call.Arg(0)))), 1);
        engine.SetGlobalFunction("__readAssetBytes", call =>
            call.Engine.From(package.ReadBase64(call.Engine.ToString(call.Arg(0)))), 1);
        engine.SetGlobalFunction("__notify", call => call.Engine.FromValueTask(NotifyAsync(call.Engine.ToString(call.Arg(0)))), 1);
        engine.SetGlobalFunction("__requireDotNet", call => catalog.Require(call.Engine.ToString(call.Arg(0))), 1);
        engine.SetGlobal("__entry", entry[..^3] + ".js");
        engine.SetGlobal("__hasDesktop", entry == "index.ts");
        engine.SetGlobalFunction("__extensionCommandsChanged", call =>
        {
            if (_application is { } app && IsLive)
                TerminalExtensions.PostCommandsChanged(app, package.Path, this, call.Engine.ToString(call.Arg(0)));
            return call.Engine.From(true);
        }, 1);
        BindTerminal(engine);
        BindServices(engine, package.Path, canStart: entry == "index.ts", canSchedule: entry == "service.ts");
        BindControlViews(engine, package);
        engine.Eval(ReadResource("runtime.js"), "soloterm-extension-runtime.js");
    }

    private static string ResolveModule(IReadOnlyDictionary<string, string> modules, string from, string request)
    {
        if (!request.StartsWith("./", StringComparison.Ordinal) && !request.StartsWith("../", StringComparison.Ordinal))
            throw new JsTypeError($"Unknown module '{request}'.");
        var parts = from.Split('/').SkipLast(1).ToList();
        foreach (var part in request.Split('/'))
        {
            if (part is ".") continue;
            if (part is ".." && parts.Count != 0) { parts.RemoveAt(parts.Count - 1); continue; }
            if (part is ".." or "") throw new JsTypeError($"Invalid module '{request}'.");
            parts.Add(part);
        }
        var path = string.Join('/', parts);
        if (modules.ContainsKey(path)) return path;
        if (modules.ContainsKey(path + ".js")) return path + ".js";
        if (modules.ContainsKey(path + "/index.js")) return path + "/index.js";
        throw new JsTypeError($"Module '{request}' was not found from '{from}'.");
    }

    internal static string ReadResource(string name)
    {
        using var stream = typeof(ExtensionRuntime).Assembly.GetManifestResourceStream($"SoloTerm.Extensions.{name}")
            ?? throw new InvalidOperationException($"The extension runtime resource '{name}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [SuppressMessage("Usage", "VSTHRD003", Justification = "The script worker exits after cancellation without dispatching to UI.")]
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _retired, 1) != 0) return;
        await _stop.CancelAsync().ConfigureAwait(false);
        RetireTerminalSubscriptions();
        await _worker.ConfigureAwait(false);
        await RetireCreatedTabsAsync().ConfigureAwait(false);
        _stop.Dispose();
    }
}
