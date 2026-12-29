using System.Collections.Concurrent;
using System.Text.Json;
using QuickJS.Aot;
using QuickJS.Aot.TypeScript;
using SoloDatabase;

namespace SoloDB.Browser;

internal sealed record ConsoleLine(string Text, JsonElement Arguments = default, IReadOnlyDictionary<string, Model>? Models = null);
internal sealed record TriggerSnapshot(long Id, string Collection, string Event, string Source);
internal sealed record ActiveTriggerSnapshot(string Database, TriggerSnapshot Trigger);
internal sealed record SqlResult(string[] Columns, SqlRows Rows)
{
    internal int Count => Rows.Count;
}
internal sealed record SqlSnapshot(SqlResult[] Results, int RecordsAffected) : IDisposable
{
    public void Dispose()
    {
        foreach (var result in Results) result.Rows.Dispose();
    }
}

/// <summary>Keeps database handles and their script callbacks together on one worker thread.</summary>
internal sealed partial class BrowserSession : IDisposable
{
    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _thread;
    private readonly ConcurrentQueue<ConsoleLine> _output = new();
    private readonly Dictionary<string, Runtime> _live = new(OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private int _notification;
    private volatile Runtime? _runtime;
    private readonly Lazy<TypeScriptCompiler> _compiler = new(() => new TypeScriptCompiler());
    private bool _disposed;

    internal Action? OutputAvailable { get; set; }
    internal bool IsSQLite => _runtime?.IsSQLite == true;

    public BrowserSession()
    {
        _thread = new Thread(Worker) { IsBackground = true, Name = "SoloDB Browser database and script worker" };
        _thread.Start();
    }

    public IReadOnlyList<string> DrainConsole() => DrainOutput().Select(line => line.Text).ToArray();

    internal IReadOnlyList<ConsoleLine> DrainOutput(int limit = int.MaxValue)
    {
        var lines = new List<ConsoleLine>();
        Interlocked.Exchange(ref _notification, 0);
        while (lines.Count < limit && _output.TryDequeue(out var line)) lines.Add(line);
        if (!_output.IsEmpty && Interlocked.Exchange(ref _notification, 1) == 0) OutputAvailable?.Invoke();
        return lines;
    }

    internal void ClearOutput()
    {
        Interlocked.Exchange(ref _notification, 0);
        _output.Clear();
    }

    private void Print(ConsoleLine message)
    {
        _output.Enqueue(message);
        if (Interlocked.Exchange(ref _notification, 1) == 0) OutputAvailable?.Invoke();
    }

    internal static bool IsUserError(Exception error) => error is OperationCanceledException or
        ArgumentException or InvalidOperationException or
        IOException or UnauthorizedAccessException or KeyNotFoundException or FormatException or OverflowException or
        System.Text.Json.JsonException or
        System.Data.Common.DbException or NotSupportedException or JsException or DllNotFoundException or
        BadImageFormatException or EntryPointNotFoundException;

    public Task<IReadOnlyList<string>> Open(string path) => Invoke<IReadOnlyList<string>>(() =>
    {
        var file = Path.GetFullPath(path);
        if (!_live.TryGetValue(file, out var next))
        {
            next = new Runtime(Print, _compiler);
            try { next.Open(file); }
            catch { next.Dispose(); throw; }
            _live.Add(file, next);
        }
        IReadOnlyList<string> names;
        try { names = next.Collections(); }
        catch
        {
            if (next != _runtime && !next.HasHandlers) { _live.Remove(file); next.Dispose(); }
            throw;
        }
        if (_runtime != next) _runtime?.EndObservation();
        if (_runtime is { HasHandlers: false } old && old != next)
        {
            _live.Remove(old.PathName);
            old.Dispose();
        }
        _runtime = next;
        return names;
    });

    internal Task CloseDatabase() => Invoke(() =>
    {
        var runtime = Current;
        _live.Remove(runtime.PathName);
        _runtime = null;
        runtime.Dispose();
        return true;
    });

    internal static (string Sql, string Script) Examples(string? name, bool sqlite = false)
    {
        if (sqlite) return (name == null ? "SELECT name, type, sql FROM sqlite_schema ORDER BY name;" :
            $"SELECT * FROM main.{QuoteSqlIdentifier(name)} LIMIT 10;", "");
        if (name == null) return ("SELECT Name FROM SoloDBCollections ORDER BY Name;", "db.ListCollectionNames()");
        string source = Runtime.IsNamedGlobal(name) ? name : $"db.GetCollection({JsonOutput.Quote(name)})";
        return ($"SELECT Id, json(Value) AS Document FROM {QuoteSqlIdentifier(name)} ORDER BY Id LIMIT 10;",
            $"{source}.Take(10).ToArray()");
    }

    public Task<IReadOnlyList<string>> ListCollections() => Invoke<IReadOnlyList<string>>(() => Current.Collections());
    public Task<SqlSnapshot> ExecuteSql(string sql, string parameters = "", CancellationToken token = default) =>
        Invoke(() => Current.ExecuteSql(sql, parameters), token);
    internal Task<string> Declarations() => Invoke(() => Current.Declarations());
    public void StopScript() => _runtime?.StopScript();
    public Task RunTypeScript(string source, CancellationToken token = default) =>
        Invoke(() => { Current.Run(source); return true; }, token);
    public Task<IReadOnlyList<TriggerSnapshot>> ListTriggers() => Invoke<IReadOnlyList<TriggerSnapshot>>(() => Current.Triggers());
    internal Task<IReadOnlyList<ActiveTriggerSnapshot>> ListActiveTriggers() =>
        Invoke<IReadOnlyList<ActiveTriggerSnapshot>>(() => _live.Values
            .SelectMany(runtime => runtime.Triggers().Select(trigger => new ActiveTriggerSnapshot(runtime.PathName, trigger)))
            .ToArray());
    public Task RemoveTrigger(long id) => Invoke(() => { Current.RemoveTrigger(id); return true; });

    private Runtime Current => _runtime ?? throw new InvalidOperationException("Open a database first.");

    private Task<T> Invoke<T>(Func<T> action, CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Add(() =>
        {
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                completion.TrySetResult(_runtime == null ? action() : _runtime.Execute(action, token));
            }
            catch (Exception error) when (error is not StackOverflowException)
            {
                completion.TrySetException(error);
            }
        }, CancellationToken.None);
        return completion.Task;
    }

    private void Worker()
    {
        foreach (var action in _work.GetConsumingEnumerable()) action();
        foreach (var runtime in _live.Values) runtime.Dispose();
        if (_compiler.IsValueCreated) _compiler.Value.Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopScript();
        _work.CompleteAdding();
        _thread.Join();
        _work.Dispose();
    }

    private static string QuoteSqlIdentifier(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private sealed partial class Runtime : IDisposable
    {
        private readonly Action<ConsoleLine> _write;
        private void Print(string message) => _write(new(message));
        internal bool HasHandlers => _triggers.Count > 0;
        internal string PathName { get; private set; } = "";
        private readonly Dictionary<long, TriggerRegistration> _triggers = [];
        private readonly Dictionary<long, ISoloDB> _contexts = [];
        private readonly JsEngine _engine;
        private readonly Lazy<TypeScriptCompiler> _compiler;
        private global::SoloDatabase.SoloDB? _database;
        private long _nextTrigger;
        private long _nextContext;
        private bool _disposed;

        internal Runtime(Action<ConsoleLine> print, Lazy<TypeScriptCompiler> compiler)
        {
            _write = print;
            _engine = new JsEngine();
            _compiler = compiler;
            _engine.SetGlobalFunction("__log", call =>
            {
                string text = call.Engine.ToString(call.Arg(0));
                string tree = call.Engine.ToString(call.Arg(1));
                if (tree.Length == 0) Print(text);
                else
                {
                    using var arguments = JsonDocument.Parse(tree, new() { MaxDepth = 512 });
                    var models = arguments.RootElement[0].EnumerateArray()
                        .ToDictionary(item => item.GetString()!, item => ModelFor(item.GetString()!), StringComparer.Ordinal);
                    _write(new(text, arguments.RootElement[1].Clone(), models));
                }
                return call.Engine.Undefined;
            });
            _engine.SetGlobalFunction("__names", call => call.Engine.From(JsonOutput.Strings(
                ResolveDatabase(call.Count > 0 ? call.Engine.ToInt64(call.Arg(0)) : 0).ListCollectionNames())));
            _engine.SetGlobalFunction("__connectionString", call => call.Engine.From(
                ResolveDatabase(call.Count > 0 ? call.Engine.ToInt64(call.Arg(0)) : 0).ConnectionString));
            _engine.SetGlobalFunction("__collection", call => call.Engine.From(CollectionCall(
                call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)), call.Engine.ToString(call.Arg(2)),
                call.Engine.ToInt64(call.Arg(3)), call.Engine.ToBoolean(call.Arg(4)))));
            _engine.SetGlobalFunction("__filesystem", call => call.Engine.From(FileSystemCall(
                call.Engine.ToString(call.Arg(0)), call.Engine.ToString(call.Arg(1)), call.Engine.ToInt64(call.Arg(2)))));
            _engine.SetGlobalFunction("__reference", ReferenceCall, 5);
            _engine.SetGlobalFunction("__visit", Visit, 7);
            _engine.SetGlobalFunction("__transaction", RunTransaction, 2);
            _engine.SetGlobalFunction("__mutation", call =>
            {
                long id = _engine.ToInt64(call.Arg(1));
                return IsEvent(ResolveDatabase(id))
                    ? _engine.Call(call.Arg(0), null, _engine.Eval($"__databaseProxy({id})")) : RunTransaction(call);
            }, 2);
            _engine.SetGlobalFunction("__transactionAsync", RunTransactionAsync, 2);
            _engine.SetGlobalFunction("__register", RegisterEvent, 5);
            _engine.SetGlobalFunction("__unregister", UnregisterEvent, 2);
            _engine.SetGlobalFunction("__database", DatabaseCall, 3);
            _engine.Eval(_runtimeSource, "solodb-browser-runtime.js");
        }

        internal void Open(string path)
        {
            PathName = path;
            if (OpenSQLite(path)) return;
            _database = new global::SoloDatabase.SoloDB(path);
            LoadModels();
        }

        internal System.Collections.ObjectModel.ReadOnlyCollection<string> Collections() => Array.AsReadOnly(
            IsSQLite ? TableNames() : Database.ListCollectionNames().Order(StringComparer.Ordinal).ToArray());

        internal void Run(string source)
        {
            var declarations = CurrentDeclarations();
            using var scope = _engine.OpenScope();
            var globals = Collections().Where(IsNamedGlobal).ToArray();
            var parameters = string.Join(",", globals);
            var values = string.Join(",", globals.Select(name => $"__collectionProxy({JsonOutput.Quote(name)})"));
            var javascript = _compiler.Value.Compile(source, declarations, "workspace.ts", returnLastExpression: true);
            _active?.Token.ThrowIfCancellationRequested();
            var run = "((" + parameters + ")=>{const exports={};const module={exports};\n" +
                javascript + "\n})(" + values + ")";
            _engine.Eval("((value) => { if (value !== undefined) log(value); })(" + run + ")", "workspace.js");
        }

        // A document edit, SQL or a script can all execute registered JavaScript on this worker.
        internal T Execute<T>(Func<T> action, CancellationToken token)
        {
            using var running = token.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(token) : new();
            lock (_scriptLock) _active = running;
            try
            {
                using var interrupt = running.Token.Register(_engine.Interrupt);
                running.Token.ThrowIfCancellationRequested();
                try { return action(); }
                catch (JsException error) when (running.IsCancellationRequested)
                {
                    throw new OperationCanceledException("TypeScript interrupted.", error, running.Token);
                }
                finally { Pump(); }
            }
            finally
            {
                lock (_scriptLock) _active = null;
                if (!_disposed) _engine.ClearInterrupt();
            }
        }

        internal System.Collections.ObjectModel.ReadOnlyCollection<TriggerSnapshot> Triggers() => Array.AsReadOnly(_triggers.Values
            .Select(trigger => new TriggerSnapshot(trigger.Id, trigger.Collection, trigger.Event, trigger.Source)).ToArray());

        internal void Pump()
        {
            if (_disposed) return;
            while (true)
            {
                _engine.DoAllWork();
                if (_pendingTransactions == 0) break;
                _engine.WaitForWork();
            }
        }

        internal global::SoloDatabase.SoloDB Database => _database ??
            throw new InvalidOperationException("Open a SoloDB file first.");

        private ISoloDB ResolveDatabase(long contextId)
        {
            if (contextId == 0) return Database;
            if (_contexts.TryGetValue(contextId, out var context)) return context;
            throw new ObjectDisposedException("SoloDB context", "This borrowed context is valid only during its callback.");
        }

        private long AddContext(ISoloDB context)
        {
            var id = checked(++_nextContext);
            _contexts.Add(id, context);
            return id;
        }

        private JsValue? RunTransaction(JsCall call)
        {
            var callback = call.Arg(0);
            var parentContextId = call.Engine.ToInt64(call.Arg(1));
            var parent = ResolveDatabase(parentContextId);
            return Transaction(parentContextId != 0, operation =>
                parent.WithTransaction(new Func<ISoloDB, JsValue>(operation)), (ISoloDB transaction) =>
                {
                    var contextId = AddContext(transaction);
                    try
                    {
                        return _engine.Call(callback, null, _engine.Eval($"__databaseProxy({contextId})"));
                    }
                    finally { _contexts.Remove(contextId); }
                });
        }

        private TResult Transaction<TContext, TResult>(bool nested, Func<Func<TContext, TResult>, TResult> run,
            Func<TContext, TResult> callback)
        {
            var entered = false;
            var returned = false;
            try
            {
                var result = run(context =>
                {
                    entered = true;
                    var value = callback(context);
                    returned = true;
                    return value;
                });
                Print(nested ? "Nested operation completed. Outer transaction pending." : "Transaction committed.");
                return result;
            }
            catch (Exception error)
            {
                // SoloDB preserves the callback exception and attaches errors from ROLLBACK or disposal.
                Print(!entered ? "Transaction did not start." :
                    error.Data.Contains("SoloDB.CleanupException") || error.Data.Contains("SoloDB.PrimaryException")
                        ? "Transaction cleanup failed. Outcome unconfirmed." :
                    returned ? "Transaction completion failed. Commit unconfirmed." :
                    nested ? "Nested operation failed. Outer transaction pending." : "Transaction rolled back.");
                throw;
            }
        }

        private static long ReadInt64(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Number) return element.GetInt64();
            if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty("$__bigint", out var value))
                return long.Parse(value.GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            throw new ArgumentException("SoloDB Int64 identifiers must be numbers or bigint values.");
        }


        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ClearTriggers();
            EndObservation();
            _database?.Dispose();
            _sqlite?.Dispose();
            _engine.Dispose();
        }

        private sealed record TriggerRegistration(long Id, string Collection, string Event, string Source,
            JsRoot Root, Action Unregister);
    }
}
