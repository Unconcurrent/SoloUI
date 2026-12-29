using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using QuickJS.Aot.Native;

namespace QuickJS.Aot;

public sealed record JsEngineOptions
{
    /// <summary>Optional heap cap for the runtime; null leaves QuickJS unlimited.</summary>
    public long? MemoryLimitBytes { get; init; }

    /// <summary>Native stack budget for JS recursion; null keeps QuickJS's default.</summary>
    public long? MaxStackBytes { get; init; }

    /// <summary>Force strict mode for evaluated scripts.</summary>
    public bool Strict { get; init; }

    /// <summary>Cancellation supplied to generated native async operations.</summary>
    public CancellationToken BindingCancellation { get; init; }
}

/// <summary>
/// One QuickJS runtime and context. Not thread-safe: every call, including disposing values, must
/// happen on the thread that drives the engine.
/// Host functions and classes registered here call back into .NET through a single
/// <c>[UnmanagedCallersOnly]</c> trampoline, so nothing needs runtime code generation.
/// </summary>
public sealed unsafe partial class JsEngine : IDisposable
{
    private static readonly object CallbacksInstalled = new();
    private static bool _callbacksInstalled;

    private readonly GCHandle _self;
    private readonly Dictionary<int, JsFunction> _functions = [];
    private int _nextFunctionMagic;
    private readonly HandleTable _objects = new();
    private readonly Dictionary<uint, HostClass> _classes = [];
    private readonly Dictionary<Type, HostClass> _classesByType = [];
    private readonly Dictionary<object, QjsValue> _wrapped = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentQueue<QjsValue> _deferredFrees = new();
    private readonly ConcurrentQueue<Action> _posted = new();
    private readonly object _queueGate = new();
    private bool _acceptingWork = true;
    private readonly ManualResetEventSlim _workAvailable = new(initialState: false);
    private readonly List<JsValue> _unscopedValues = [];
    private readonly Dictionary<long, QjsValue> _roots = [];
    private long _nextRoot;
    private readonly HashSet<IPendingCompletion> _pendingCompletions = [];
    private readonly ConcurrentDictionary<JsPromise, byte> _ownedPromises = new();
    private readonly ConcurrentDictionary<long, IPendingCompletion> _postedCompletions = new();
    private long _nextPostedCompletion;
    private JsScope? _currentScope;
    private readonly HostClass _opaqueClass;
    private int _interruptRequested;
    private long _deadlineTimestamp;
    private bool _disposed;

    // Native-backed logical game data is captured only at its owning operation boundaries.
    // Inspection reads these fields without evaluating JavaScript or invoking accessors.
    private bool _gameStateExpected;
    private long _gameStateRevision;
    private long _capturedGameStateRevision = -1;
    private string? _capturedGameState;
    private string? _gameStateCaptureBoundary;
    private string? _gameStateCaptureFailure;

    public void RequireManagedStateCapture()
    {
        AssertOwnerThread();
        _gameStateExpected = true;
    }

    internal bool HasCurrentManagedState => _gameStateExpected
        && _capturedGameStateRevision == _gameStateRevision && _capturedGameState is not null
        && _gameStateCaptureBoundary is not null && _gameStateCaptureFailure is null;

    public void RecordManagedState(string encoded, string boundary)
    {
        AssertOwnerThread();
        ArgumentNullException.ThrowIfNull(encoded);
        _gameStateExpected = true;
        _capturedGameState = encoded;
        _gameStateCaptureBoundary = boundary;
        _gameStateCaptureFailure = null;
        _capturedGameStateRevision = _gameStateRevision;
    }

    public void RecordManagedStateFailure(string boundary, string failure)
    {
        AssertOwnerThread();
        _gameStateExpected = true;
        _gameStateCaptureBoundary = boundary;
        _gameStateCaptureFailure = failure;
        _capturedGameStateRevision = -1;
    }

    private void EnterJavaScript()
    {
        if (!_gameStateExpected) return;
        if (_gameStateRevision == long.MaxValue)
        {
            _gameStateRevision = 0;
            _capturedGameStateRevision = -1;
        }
        else _gameStateRevision++;
    }


    public JsEngine(JsEngineOptions? options = null)
    {
        Options = options ?? new JsEngineOptions();
        Post = Enqueue;
        Qjs.EnsureLoaded();
        InstallCallbacks();

        Runtime = Qjs.qjs_runtime_new();
        if (Runtime == IntPtr.Zero)
            throw new OutOfMemoryException("JS_NewRuntime failed");
        _self = GCHandle.Alloc(this, GCHandleType.Weak);
        Qjs.qjs_runtime_set_opaque(Runtime, GCHandle.ToIntPtr(_self));
        if (Options.MemoryLimitBytes is { } limit)
            Qjs.qjs_set_memory_limit(Runtime, (nuint)limit);
        if (Options.MaxStackBytes is { } stack)
            Qjs.qjs_set_max_stack_size(Runtime, (nuint)stack);
        Qjs.qjs_set_interrupt_handler(Runtime, IntPtr.Zero, 1);

        Context = Qjs.qjs_context_new(Runtime);
        if (Context == IntPtr.Zero)
        {
            Qjs.qjs_runtime_free(Runtime);
            _self.Free();
            throw new OutOfMemoryException("JS_NewContext failed");
        }
        Qjs.qjs_context_set_opaque(Context, GCHandle.ToIntPtr(_self));

        Undefined = new JsValue(UndefinedRaw());
        Null = new JsValue(NullRaw());
        QjsValue global;
        Qjs.qjs_get_global(Context, &global);
        Global = RegisterValue(global, owned: true);
        OwnerThread = Environment.CurrentManagedThreadId;

        _opaqueClass = DefineClass("DotNetObject", null);
        _opaqueClass.Method("toString", call => call.Engine.From(call.Engine.ToHostObject(call.This)?.ToString() ?? "[object DotNetObject]"));
    }

    public JsEngineOptions Options { get; }
    internal IntPtr Runtime { get; }
    internal IntPtr Context { get; }
    public int OwnerThread { get; private set; }
    internal int RegisteredCallbackCount => _functions.Count;
    internal int RootCount => _roots.Count;
    internal (int Values, int Roots, int Callbacks, int Objects, int Promises, int Pending) OwnershipCounts =>
        (_unscopedValues.Count, _roots.Count, _functions.Count, _wrapped.Count, _ownedPromises.Count, _pendingCompletions.Count);
    internal long NativeMemoryUsed
    {
        get { AssertOwnerThread(); return Qjs.qjs_memory_used(Runtime); }
    }
    internal bool IsDisposed => _disposed;

    /// <summary>The engine's global object.</summary>
    public JsValue Global { get; }

    public JsValue Undefined { get; }
    public JsValue Null { get; }

    public static string Version => Marshal.PtrToStringUTF8((IntPtr)Qjs.qjs_version()) ?? "";

    internal JsValue RegisterValue(QjsValue raw, bool owned, bool trackScope = true)
    {
        var value = new JsValue(raw);
        if (owned)
        {
            if (trackScope && _currentScope is not null)
                _currentScope.Track(value);
            else
                _unscopedValues.Add(value);
        }
        return value;
    }

    internal void ReleaseValue(JsValue value)
    {
        if (Environment.CurrentManagedThreadId != OwnerThread)
        {
            try { Enqueue(() => ReleaseValue(value)); }
            catch (ObjectDisposedException) { }
            return;
        }
        if ((_currentScope?.Detach(value) ?? false) || DetachUnscoped(value))
            FreeRaw(value.Raw);
    }

    internal QjsValue TakeValue(JsValue value)
    {
        if ((_currentScope?.Detach(value) ?? false) || DetachUnscoped(value))
            return value.Raw;
        return Dup(value.Raw);
    }

    private bool DetachUnscoped(JsValue value)
    {
        for (var i = _unscopedValues.Count - 1; i >= 0; i--)
        {
            if (_unscopedValues[i].A != value.A || _unscopedValues[i].B != value.B)
                continue;
            _unscopedValues.RemoveAt(i);
            return true;
        }
        return false;
    }

    /// <summary>Opens a deterministic lifetime boundary for values created by this engine.</summary>
    public JsScope OpenScope()
    {
        VerifyManagedAccess();
        var scope = new JsScope(this, _currentScope);
        _currentScope = scope;
        return scope;
    }

    internal void TrackCallback(IDisposable callback)
    {
        if (_currentScope is null)
            throw new InvalidOperationException("Callback adapters require an active engine scope");
        _currentScope.TrackCallback(callback);
    }

    internal void CloseScope(JsScope scope, JsScope? parent, IReadOnlyList<JsValue> values)
    {
        AssertOwnerThread();
        if (!ReferenceEquals(_currentScope, scope))
            throw new InvalidOperationException("JavaScript scopes must be disposed in reverse creation order");
        _currentScope = parent;
        for (var i = values.Count - 1; i >= 0; i--)
            FreeRaw(values[i].Raw);
    }

    /// <summary>Creates an explicit persistent owner for a value.</summary>
    public JsRoot Root(JsValue value)
    {
        VerifyManagedAccess();
        var raw = Dup(value.Raw);
        var id = checked(++_nextRoot);
        _roots.Add(id, raw);
        return new JsRoot(this, id, new JsValue(raw));
    }

    /// <summary>Promotes a raw value from this engine to a checked persistent owner.</summary>
    public JsValueManaged Manage(JsValue value) => new(this, value);

    internal void VerifyManagedAccess()
    {
        AssertOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    internal void VerifyCurrentScope(JsScope scope)
    {
        if (!ReferenceEquals(scope, _currentScope)) throw new InvalidOperationException("Borrow into the current JavaScript scope.");
    }

    internal void ReleaseRoot(long id)
    {
        if (_disposed) return;
        if (Environment.CurrentManagedThreadId != OwnerThread)
        {
            try { Enqueue(() => ReleaseRoot(id)); }
            catch (ObjectDisposedException) { }
            return;
        }
        if (_roots.Remove(id, out var raw)) FreeRaw(raw);
    }

    /// <summary>
    /// Queues work for the engine thread and wakes a host waiting in <see cref="WaitForWork(CancellationToken)"/>.
    /// </summary>
    public Action<Action> Post { get; }

    private void Enqueue(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (_queueGate)
        {
            ObjectDisposedException.ThrowIf(!_acceptingWork, this);
            _posted.Enqueue(action);
            _workAvailable.Set();
        }
    }

    internal ValueTask<T> InvokeOnOwner<T>(Func<T> action)
    {
        if (Environment.CurrentManagedThreadId == OwnerThread)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return ValueTask.FromResult(action());
        }
        lock (_queueGate)
        {
            ObjectDisposedException.ThrowIf(!_acceptingWork, this);
            var id = checked(++_nextPostedCompletion);
            var completion = new PostedCompletion<T>(this, id, action);
            _postedCompletions.TryAdd(id, completion);
            Enqueue(completion.Execute);
            return new ValueTask<T>(completion.Task);
        }
    }

    private sealed class PostedCompletion<T>(JsEngine engine, long id, Func<T> action) : IPendingCompletion
    {
        private Func<T>? _action = action;
        private readonly TaskCompletionSource<T> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<T> Task => _completion.Task;

        public void Execute()
        {
            try
            {
                if (!_completion.Task.IsCompleted) _completion.TrySetResult(_action!());
            }
            catch (Exception error) { _completion.TrySetException(error); }
            finally
            {
                _action = null;
                engine._postedCompletions.TryRemove(id, out _);
            }
        }

        public void Reject(Exception error)
        {
            _action = null;
            _completion.TrySetException(error);
        }
    }

    // ---- evaluation ----

    public JsValue Eval(string code, string? fileName = null, bool module = false)
    {
        EnterJavaScript();
        var utf8 = System.Text.Encoding.UTF8.GetBytes(code);
        var file = Utf8.Z(fileName ?? "<eval>");
        var flags = (module ? Qjs.EvalTypeModule : Qjs.EvalTypeGlobal) | (Options.Strict ? Qjs.EvalFlagStrict : 0);
        fixed (byte* c = utf8)
        fixed (byte* f = file)
        {
            QjsValue r;
            if (Qjs.qjs_eval(Context, c, (nuint)utf8.Length, f, flags, &r) < 0)
                throw TakeException();
            return RegisterValue(r, owned: true);
        }
    }

    /// <summary>
    /// Evaluates code and converts its immediate value or fulfilled promise on the engine thread.
    /// The caller must continue driving <see cref="DoWork"/> while an incomplete result is pending.
    /// </summary>
    public ValueTask<T> Evaluate<T>(string code, Func<JsEngine, JsValue, T> convert,
        string? fileName = null, bool module = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(convert);
        var value = Eval(code, fileName, module);
        try { return AwaitAndConvert(value, convert, cancellationToken); }
        finally { Release(value); }
    }

    public ValueTask<object?> Evaluate(string code, string? fileName = null, bool module = false,
        CancellationToken cancellationToken = default) =>
        Evaluate(code, static (engine, value) => engine.ToObject(value), fileName, module, cancellationToken);

    /// <summary>Calls a global function and converts its immediate value or fulfilled promise on the engine thread.</summary>
    public ValueTask<T> Call<T>(string functionName, Func<JsEngine, JsValue, T> convert,
        object?[]? arguments = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(functionName);
        ArgumentNullException.ThrowIfNull(convert);
        using var scope = OpenScope();
        var function = GetProperty(Global, functionName);
        if (!IsFunction(function))
            throw new JsException($"{functionName} is not a function", "TypeError");
        var result = Call(function, null, arguments ?? []);
        return AwaitAndConvert(result, convert, cancellationToken);
    }

    public ValueTask<object?> Call(string functionName, object?[]? arguments = null,
        CancellationToken cancellationToken = default) =>
        Call(functionName, static (engine, value) => engine.ToObject(value), arguments, cancellationToken);

    private ValueTask<T> AwaitAndConvert<T>(JsValue value, Func<JsEngine, JsValue, T> convert,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsPromise(value))
            return ValueTask.FromResult(convert(this, value));

        var promiseRaw = value.Raw;
        var promiseState = Qjs.qjs_promise_state(Context, &promiseRaw);
        if (promiseState is 1 or 2)
        {
            using var resultScope = OpenScope();
            QjsValue resultRaw;
            Qjs.qjs_promise_result(Context, &promiseRaw, &resultRaw);
            var result = RegisterValue(resultRaw, owned: true);
            try
            {
                return promiseState == 1
                    ? ValueTask.FromResult(convert(this, result))
                    : ValueTask.FromException<T>(ExceptionFromValue(result));
            }
            catch (Exception error) { return ValueTask.FromException<T>(error); }
        }

        using var scope = OpenScope();
        var then = GetProperty(value, "then");
        var state = new PromiseCompletion<T>(this, convert, cancellationToken);
        var fulfilledMagic = 0;
        var rejectedMagic = 0;
        var onFulfilled = NewFunctionCore("onFulfilled", call =>
        {
            _functions.Remove(rejectedMagic);
            state.Fulfill(call.Arg(0));
            return null;
        }, 1, false, oneShot: true, out fulfilledMagic);
        var onRejected = NewFunctionCore("onRejected", call =>
        {
            _functions.Remove(fulfilledMagic);
            try { state.Reject(ExceptionFromValue(call.Arg(0))); }
            catch (Exception error) { state.Reject(error); }
            return null;
        }, 1, false, oneShot: true, out rejectedMagic);
        state.AttachHandlers(fulfilledMagic, rejectedMagic);
        try { Call(then, value, onFulfilled, onRejected); }
        catch (Exception error) { state.Reject(error); }
        return new ValueTask<T>(state.Task);
    }

    private JsException ExceptionFromValue(JsValue reason)
    {
        using var scope = OpenScope();
        string message = ToString(reason), name = "Error";
        string? stack = null;
        if (IsObject(reason))
        {
            var m = GetProperty(reason, "message");
            var n = GetProperty(reason, "name");
            var s = GetProperty(reason, "stack");
            if (!IsUndefined(m)) message = ToString(m);
            if (!IsUndefined(n)) name = ToString(n);
            if (!IsUndefined(s)) stack = ToString(s);
        }
        return new JsException(message, name, stack);
    }

    private interface IPendingCompletion
    {
        void Reject(Exception error);
    }

    private sealed class PromiseCompletion<T> : IPendingCompletion
    {
        private readonly JsEngine _engine;
        private readonly Func<JsEngine, JsValue, T> _convert;
        private readonly TaskCompletionSource<T> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenRegistration _cancellation;
        private int? _fulfilledMagic;
        private int? _rejectedMagic;

        public void AttachHandlers(int fulfilledMagic, int rejectedMagic)
        {
            _fulfilledMagic = fulfilledMagic;
            _rejectedMagic = rejectedMagic;
            if (_completion.Task.IsCompleted) Cleanup();
        }

        private void Cleanup()
        {
            _engine._pendingCompletions.Remove(this);
            if (_fulfilledMagic is { } fulfilled) _engine._functions.Remove(fulfilled);
            if (_rejectedMagic is { } rejected) _engine._functions.Remove(rejected);
            _cancellation.Unregister();
        }

        public PromiseCompletion(JsEngine engine, Func<JsEngine, JsValue, T> convert, CancellationToken cancellationToken)
        {
            _engine = engine;
            _convert = convert;
            engine._pendingCompletions.Add(this);
            if (cancellationToken.CanBeCanceled)
                _cancellation = cancellationToken.Register(static state => ((PromiseCompletion<T>)state!).Cancel(), this);
        }

        public Task<T> Task => _completion.Task;

        public void Fulfill(JsValue value)
        {
            if (_completion.Task.IsCompleted)
            {
                Cleanup();
                return;
            }
            try { _completion.TrySetResult(_convert(_engine, value)); }
            catch (Exception e) { _completion.TrySetException(e); }
            finally
            {
                Cleanup();
            }
        }

        public void Reject(Exception error)
        {
            _completion.TrySetException(error);
            Cleanup();
        }

        private void Cancel()
        {
            _completion.TrySetCanceled();
            if (Environment.CurrentManagedThreadId == _engine.OwnerThread)
                Cleanup();
            else
            {
                try { _engine.Enqueue(Cleanup); }
                catch (ObjectDisposedException) { }
            }
        }
    }

    /// <summary>Evaluates and converts an immediate result.</summary>
    public string EvalString(string code) { using var scope = OpenScope(); return ToString(Eval(code)); }
    public double EvalDouble(string code) { using var scope = OpenScope(); return ToDouble(Eval(code)); }
    public int EvalInt32(string code) { using var scope = OpenScope(); return ToInt32(Eval(code)); }
    public bool EvalBool(string code) { using var scope = OpenScope(); return ToBoolean(Eval(code)); }

    /// <summary>True when a posted continuation, deferred release, or QuickJS promise job is ready.</summary>
    public bool WorkExists => !_posted.IsEmpty || !_deferredFrees.IsEmpty || Qjs.qjs_is_job_pending(Runtime) != 0;

    /// <summary>
    /// Executes at most one managed work item or deferred release, followed by at most one promise job.
    /// Returns control to the host between jobs so other engines and cancellation can be serviced.
    /// </summary>
    public bool DoWork()
    {
        AssertOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);

        var worked = false;
        if (_posted.TryDequeue(out var action))
        {
            EnterJavaScript();
            action();
            worked = true;
        }
        else if (_deferredFrees.TryDequeue(out var raw))
        {
            EnterJavaScript();
            Qjs.qjs_free_value(Context, &raw);
            worked = true;
        }

        IntPtr ctx;
        if (Qjs.qjs_is_job_pending(Runtime) != 0) EnterJavaScript();
        var jobs = Qjs.qjs_execute_pending_job(Runtime, &ctx);
        if (jobs < 0)
        {
            var error = TakeException();
            if (UnhandledJobException is { } handler) handler(error);
            else throw error;
            worked = true;
        }
        else if (jobs > 0)
        {
            worked = true;
        }

        RefreshWorkSignal();
        return worked;
    }

    /// <summary>Runs immediately available work until the engine becomes idle.</summary>
    public int DoAllWork()
    {
        var total = 0;
        while (DoWork())
            total++;
        return total;
    }

    /// <summary>Compatibility alias for <see cref="DoAllWork"/>.</summary>
    public int Pump() => DoAllWork();

    /// <summary>Raised from <see cref="Pump"/> when a promise job throws and nothing catches it.</summary>
    public event Action<JsException>? UnhandledJobException;

    public bool HasPendingWork => WorkExists;

    /// <summary>Waits until work is ready. Waiting never executes JavaScript.</summary>
    public void WaitForWork(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!WorkExists)
            _workAvailable.Wait(cancellationToken);
    }

    /// <summary>Waits up to <paramref name="timeout"/> for work. Waiting never executes JavaScript.</summary>
    public bool WaitForWork(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return WorkExists || _workAvailable.Wait(timeout, cancellationToken);
    }

    /// <summary>Runs the engine work loop on the calling thread until cancellation is requested.</summary>
    public void DoWorkUntil(CancellationToken cancellationToken)
    {
        AssertOwnerThread();
        while (!cancellationToken.IsCancellationRequested)
        {
            if (!DoWork())
            {
                try { WaitForWork(cancellationToken); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            }
        }
    }

    /// <summary>Runs work until the duration elapses or cancellation is requested.</summary>
    public void DoWorkUntil(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        DoWorkUntil(deadline.Token);
    }

    private void RefreshWorkSignal()
    {
        _workAvailable.Reset();
        if (WorkExists)
            _workAvailable.Set();
    }

    /// <summary>Asks a running script to stop at the next interrupt check (throws in the script).</summary>
    public void Interrupt() => Volatile.Write(ref _interruptRequested, 1);

    /// <summary>Discards an undelivered request after the operation and its interrupt registration have ended.</summary>
    public void ClearInterrupt()
    {
        AssertOwnerThread();
        Volatile.Write(ref _interruptRequested, 0);
    }

    /// <summary>Keep interruption active until the owner clears the rehearsal deadline.</summary>
    public void SetDeadline(TimeSpan duration)
    {
        AssertOwnerThread();
        if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
        _deadlineTimestamp = System.Diagnostics.Stopwatch.GetTimestamp()
            + checked((long)(duration.TotalSeconds * System.Diagnostics.Stopwatch.Frequency));
    }
    public bool DeadlineExpired => _deadlineTimestamp != 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= _deadlineTimestamp;
    public void ClearDeadline() { AssertOwnerThread(); _deadlineTimestamp = 0; }

    public void RunGarbageCollector() => Qjs.qjs_run_gc(Runtime);

    // ---- value creation ----

    public JsValue NewObject()
    {
        QjsValue r;
        Qjs.qjs_new_object(Context, &r);
        return RegisterValue(r, owned: true);
    }

    public JsValue NewArray()
    {
        QjsValue r;
        Qjs.qjs_new_array(Context, &r);
        return RegisterValue(r, owned: true);
    }

    public JsValue From(string? value)
    {
        if (value is null)
            return Retain(Null);
        QjsValue r;
        fixed (char* p = value)
            Qjs.qjs_new_string_utf16(Context, p, (nuint)value.Length, &r);
        return RegisterValue(r, owned: true);
    }

    public JsValue From(bool value) { QjsValue r; Qjs.qjs_new_bool(value ? 1 : 0, &r); return RegisterValue(r, owned: true); }
    public JsValue From(int value) { QjsValue r; Qjs.qjs_new_int32(value, &r); return RegisterValue(r, owned: true); }
    public JsValue From(long value) { QjsValue r; Qjs.qjs_new_int64(Context, value, &r); return RegisterValue(r, owned: true); }
    public JsValue From(double value) { QjsValue r; Qjs.qjs_new_float64(value, &r); return RegisterValue(r, owned: true); }
    public JsValue FromBigInt(long value) { QjsValue r; Qjs.qjs_new_bigint64(Context, value, &r); return RegisterValue(r, owned: true); }
    public JsValue From(DateTimeOffset value) { QjsValue r; Qjs.qjs_new_date(Context, value.ToUnixTimeMilliseconds(), &r); return RegisterValue(r, owned: true); }
    public JsValue From(DateTime value) => From(new DateTimeOffset(value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value));

    public JsValue From(ReadOnlySpan<byte> bytes)
    {
        QjsValue r;
        fixed (byte* p = bytes)
            Qjs.qjs_new_uint8array_copy(Context, p, (nuint)bytes.Length, &r);
        return RegisterValue(r, owned: true);
    }

    public JsValue From(byte[]? bytes) => bytes is null ? Retain(Null) : From((ReadOnlySpan<byte>)bytes);

    /// <summary>A JS array from .NET items, each converted with <paramref name="convert"/>.</summary>
    public JsValue FromArray<T>(IEnumerable<T>? items, Func<T, JsValue> convert)
    {
        if (items is null)
            return Retain(Null);
        var array = NewArray();
        try
        {
            uint i = 0;
            foreach (var item in items)
            {
                var v = convert(item);
                try { SetIndex(array, i++, v); }
                finally { Release(v); }
            }
            return array;
        }
        catch
        {
            Release(array);
            throw;
        }
    }

    public JsValue FromArray<T>(IEnumerable<T>? items) => FromArray(items, item => From((object?)item));

    /// <summary>
    /// Converts a .NET value: primitives, strings, byte arrays, dates, arrays, JsValue (retained),
    /// delegates of the <see cref="JsFunction"/> shape, and objects (wrapped as their registered host
    /// class, or as an opaque DotNetObject when no class was registered for their type).
    /// </summary>
    public JsValue From(object? value)
    {
        switch (value)
        {
            case null: return Retain(Null);
            case JsValue js: return Retain(js);
            case JsValueManaged managed: return Retain(managed.CheckedRaw(this));
            case string s: return From(s);
            case bool b: return From(b);
            case int i: return From(i);
            case long l: return From(l);
            case double d: return From(d);
            case float f: return From((double)f);
            case short sh: return From((int)sh);
            case byte by: return From((int)by);
            case sbyte sb: return From((int)sb);
            case ushort us: return From((int)us);
            case uint ui: return From((long)ui);
            case ulong ul: return ul <= long.MaxValue ? From((long)ul) : From((double)ul);
            case decimal m: return From((double)m);
            case char c: return From(c.ToString());
            case byte[] bytes: return From(bytes);
            case DateTimeOffset dto: return From(dto);
            case DateTime dt: return From(dt);
            case TimeSpan ts: return From(ts.TotalMilliseconds);
            case Guid g: return From(g.ToString());
            case Enum e: return From(Convert.ToInt64(e));
            case JsFunction fn: return NewFunction("fn", fn);
            case Binding.IJsConvertible convertible: return convertible.ToJs(this);
            case Exception ex: return NewError(ex.Message, ex.GetType().Name);
            case object?[] array: return FromArray(array);
            case IEnumerable<string> strings: return FromArray(strings, From);
            case IEnumerable<int> ints: return FromArray(ints, From);
            case IEnumerable<double> doubles: return FromArray(doubles, From);
            case IEnumerable<object?> objects: return FromArray(objects);
            default: return Wrap(value, ClassFor(value.GetType()) ?? _opaqueClass);
        }
    }

    /// <summary>Converts JavaScript data to CLR values, preserving object cycles and shared references.
    /// Functions become explicit persistent roots owned by the caller.</summary>
    public object? ToObject(JsValue v) => ToObject(v, allowRoots: true);

    internal object? ToBindingObject(JsValue v) => ToObject(v, allowRoots: false);

    private object? ToObject(JsValue v, bool allowRoots)
    {
        ObjectConversion? conversion = null;
        var succeeded = false;
        try
        {
            var result = ToObject(v, ref conversion, 0, allowRoots);
            succeeded = true;
            return result;
        }
        finally
        {
            if (conversion is not null)
            {
                if (!succeeded)
                    foreach (var root in conversion.Roots) root.Dispose();
                conversion.Scope.Dispose();
            }
        }
    }

    private sealed class ObjectConversion(JsEngine engine)
    {
        internal readonly JsScope Scope = engine.OpenScope();
        internal readonly Dictionary<(ulong, ulong), object> Objects = [];
        internal readonly List<JsRoot> Roots = [];
    }

    private object? ToObject(JsValue v, ref ObjectConversion? conversion, int depth, bool allowRoots)
    {
        switch (TypeOf(v))
        {
            case JsType.Undefined:
            case JsType.Null:
                return null;
            case JsType.Bool:
                return ToBoolean(v);
            case JsType.Int:
                return ToInt32(v);
            case JsType.Float:
                var d = ToDouble(v);
                return d == Math.Floor(d) && Math.Abs(d) < 9.0e15 && !(d == 0 && double.IsNegative(d)) ? (object)(long)d : d;
            case JsType.BigInt:
                return ToInt64(v);
            case JsType.String:
                return ToString(v);
            case JsType.Function:
                if (!allowRoots)
                    throw new JsTypeError("JavaScript functions require a typed delegate parameter, not an object parameter");
                var function = Root(v);
                conversion?.Roots.Add(function);
                return function;
            case JsType.Object:
                if (TryGetHostObject(v, out var host))
                    return host;
                if (IsBytes(v))
                    return ToBytes(v);
                if (IsDate(v))
                    return ToDateTimeOffset(v);
                conversion ??= new ObjectConversion(this);
                var identity = (v.A, v.B);
                if (conversion.Objects.TryGetValue(identity, out var existing))
                    return existing;
                if (depth >= 256)
                    throw new InvalidOperationException("JavaScript object conversion exceeds the maximum nesting depth of 256");
                // Getters may mutate the source graph. Keep visited native objects alive so that
                // their addresses cannot be reused while identity is being tracked.
                Retain(v);
                if (IsArray(v))
                {
                    var length = checked((int)GetLength(v));
                    var items = new object?[length];
                    conversion.Objects.Add(identity, items);
                    for (var i = 0; i < length; i++)
                    {
                        var item = GetIndex(v, (uint)i);
                        try { items[i] = ToObject(item, ref conversion, depth + 1, allowRoots); }
                        finally { Release(item); }
                    }
                    return items;
                }
                var dict = new Dictionary<string, object?>();
                conversion.Objects.Add(identity, dict);
                foreach (var key in GetKeys(v))
                {
                    var item = GetProperty(v, key);
                    try { dict[key] = ToObject(item, ref conversion, depth + 1, allowRoots); }
                    finally { Release(item); }
                }
                return dict;
            default:
                if (!allowRoots)
                    throw new JsTypeError("This JavaScript value requires an explicit embedding conversion");
                var root = Root(v);
                conversion?.Roots.Add(root);
                return root;
        }
    }

    // ---- errors ----

    public JsValue NewError(string message, string? name = null)
    {
        var ctor = GetProperty(Global, name is "TypeError" or "RangeError" or "SyntaxError" or "ReferenceError" ? name : "Error");
        try
        {
            var text = From(message);
            try
            {
                var error = Construct(ctor, text);
                try
                {
                    if (name is not null && name is not ("Error" or "TypeError" or "RangeError" or "SyntaxError" or "ReferenceError"))
                        SetProperty(error, "name", (object)name);
                    return error;
                }
                catch { Release(error); throw; }
            }
            finally { Release(text); }
        }
        finally { Release(ctor); }
    }

    /// <summary>Takes the pending JS exception and turns it into a <see cref="JsException"/>.</summary>
    internal JsException TakeException()
    {
        using var scope = OpenScope();
        QjsValue raw;
        Qjs.qjs_get_exception(Context, &raw);
        var value = RegisterValue(raw, owned: true);
        string message, name = "Error";
        string? stack = null;
        try
        {
            if (IsError(value) || IsObject(value))
            {
                var m = GetProperty(value, "message");
                var n = GetProperty(value, "name");
                var s = GetProperty(value, "stack");
                message = IsUndefined(m) ? ToString(value) : ToString(m);
                if (!IsUndefined(n))
                    name = ToString(n);
                if (!IsUndefined(s))
                    stack = ToString(s).TrimEnd();
            }
            else
            {
                message = ToString(value);
            }
        }
        catch (JsException)
        {
            message = "<unprintable exception>";
        }
        return new JsException(message, name, stack);
    }

    // ---- host functions ----

    /// <summary>A JS function object calling <paramref name="fn"/>. Exceptions thrown by it become JS errors.</summary>
    public JsValue NewFunction(string name, JsFunction fn, int length = 0, bool isConstructor = false)
        => NewFunctionCore(name, fn, length, isConstructor, oneShot: false, out _);

    private JsValue NewFunctionCore(string name, JsFunction fn, int length, bool isConstructor, bool oneShot, out int magic)
    {
        ArgumentNullException.ThrowIfNull(fn);
        var utf8 = Utf8.Z(name);
        magic = checked(_nextFunctionMagic++);
        var callbackMagic = magic;
        _functions.Add(magic, oneShot
            ? call =>
            {
                _functions.Remove(callbackMagic);
                return fn(call);
            }
            : fn);
        fixed (byte* n = utf8)
        {
            QjsValue r;
            Qjs.qjs_new_function(Context, n, length, magic, isConstructor ? 1 : 0, &r);
            if (Qjs.qjs_is_exception(&r) != 0)
            {
                _functions.Remove(magic);
                throw TakeException();
            }
            return RegisterValue(r, owned: true);
        }
    }

    /// <summary>Puts a host function on the global object.</summary>
    public void SetGlobalFunction(string name, JsFunction fn, int length = 0)
    {
        var f = NewFunction(name, fn, length);
        try { SetProperty(Global, name, f); }
        finally { Release(f); }
    }

    public void SetGlobal(string name, object? value) => SetProperty(Global, name, value);

    /// <summary>Resolves a dotted namespace path on the global object, creating plain objects along the way.</summary>
    public JsValue Namespace(string dottedPath)
    {
        var current = Retain(Global);
        try
        {
            foreach (var part in dottedPath.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                var next = GetProperty(current, part);
                try
                {
                    if (IsUndefined(next))
                    {
                        Release(next);
                        next = NewObject();
                        DefineConstant(current, part, next);
                    }
                }
                catch { Release(next); throw; }
                Release(current);
                current = next;
            }
            return current;
        }
        catch { Release(current); throw; }
    }

    // ---- host classes ----

    /// <summary>
    /// Defines a JS class whose instances wrap .NET objects. <paramref name="constructor"/> returns
    /// the .NET object to wrap (or null to throw); a null constructor makes the class non-constructible.
    /// </summary>
    public HostClass DefineClass(string name, JsConstructor? constructor, HostClass? parent = null, Type? dotnetType = null)
    {
        var utf8 = Utf8.Z(name);
        uint classId;
        fixed (byte* n = utf8)
            classId = Qjs.qjs_new_class(Runtime, n);
        if (classId == 0)
            throw new InvalidOperationException($"JS_NewClass failed for {name}");

        var prototype = parent is null ? NewObject() : NewObjectWithPrototype(parent.Prototype);
        HostClass? created = null;
        var ctor = NewFunction(name, call =>
        {
            if (constructor is null)
                throw new JsTypeError($"{name} cannot be constructed from script");
            var target = constructor(call) ?? throw new JsTypeError($"{name} constructor returned nothing");
            // Types the engine converts (string, numbers, dates, ...) come back as JS primitives, not host objects.
            if (IsConvertedKind(target))
                return From(target);
            // new.target's prototype keeps subclassing from JS working.
            var proto = IsFunction(call.This) ? GetProperty(call.This, "prototype") : Retain(created!.Prototype);
            try { return WrapWithPrototype(target, created!, IsObject(proto) ? proto : created!.Prototype); }
            finally { Release(proto); }
        }, 0, isConstructor: true);

        var ctorRaw = ctor.Raw;
        var prototypeRaw = prototype.Raw;
        Qjs.qjs_set_constructor(Context, &ctorRaw, &prototypeRaw);
        var protoForClass = Dup(prototype.Raw);
        Qjs.qjs_set_class_proto(Context, classId, &protoForClass);

        created = new HostClass(this, name, classId, ctor, prototype, parent);
        _classes[classId] = created;
        if (dotnetType is not null)
            _classesByType[dotnetType] = created;
        return created;
    }

    private static bool IsConvertedKind(object value) => value is string or bool or char or sbyte or byte or short or ushort or int or uint
        or long or ulong or float or double or decimal or DateTime or DateTimeOffset or TimeSpan or Guid or Enum or byte[];

    /// <summary>The host class registered for a .NET type, walking up the base types.</summary>
    public HostClass? ClassFor(Type type)
    {
        for (var t = type; t is not null; t = t.BaseType)
        {
            if (_classesByType.TryGetValue(t, out var cls))
                return cls;
        }
        return null;
    }

    /// <summary>Registers an already defined class as the wrapper for a .NET type (and its subclasses).</summary>
    public void MapType(Type type, HostClass cls) => _classesByType[type] = cls;

    public JsValue NewObjectWithPrototype(JsValue prototype)
    {
        var objectCtor = GetProperty(Global, "Object");
        try
        {
            var create = GetProperty(objectCtor, "create");
            try { return Call(create, objectCtor, prototype); }
            finally { Release(create); }
        }
        finally { Release(objectCtor); }
    }

    /// <summary>Wraps <paramref name="target"/> as an instance of <paramref name="cls"/>; the same object always maps to the same JS object while that JS object is alive.</summary>
    public JsValue Wrap(object target, HostClass cls) => WrapWithPrototype(target, cls, cls.Prototype);

    private JsValue WrapWithPrototype(object target, HostClass cls, JsValue prototype)
    {
        if (_wrapped.TryGetValue(target, out var existing))
            return RegisterValue(Dup(existing), owned: true);

        var handle = _objects.Add(target);
        QjsValue r;
        var prototypeRaw = prototype.Raw;
        Qjs.qjs_new_object_proto_class(Context, &prototypeRaw, cls.ClassId, (IntPtr)(handle + 1), &r);
        if (Qjs.qjs_is_exception(&r) != 0)
        {
            _objects.Remove(handle);
            throw TakeException();
        }
        _wrapped[target] = r; // borrowed reference; removed by the finalizer callback
        return RegisterValue(r, owned: true);
    }

    /// <summary>The wrapped .NET object of a host object, optionally requiring a specific class (or subclass).</summary>
    public bool TryGetHostObject(JsValue value, out object target, HostClass? required = null)
    {
        target = null!;
        if (!IsObject(value))
            return false;
        var raw = value.Raw;
        var classId = Qjs.qjs_get_class_id(&raw);
        if (classId == 0 || !_classes.TryGetValue(classId, out var cls))
            return false;
        if (required is not null)
        {
            var ok = false;
            for (var c = cls; c is not null; c = c.Parent)
            {
                if (c == required)
                {
                    ok = true;
                    break;
                }
            }
            if (!ok)
                return false;
        }
        var opaque = Qjs.qjs_get_opaque(&raw, classId);
        if (opaque == IntPtr.Zero)
            return false;
        var found = _objects.Get((int)opaque - 1);
        if (found is null)
            return false;
        target = found;
        return true;
    }

    // ---- promises ----

    /// <summary>A new promise with its resolving functions.</summary>
    public JsPromise NewPromise()
    {
        AssertOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        QjsValue promise, resolve, reject;
        Qjs.qjs_new_promise(Context, &promise, &resolve, &reject);
        var owner = new JsPromise(this, RegisterValue(promise, owned: true, trackScope: false), RegisterValue(resolve, owned: true, trackScope: false), RegisterValue(reject, owned: true, trackScope: false));
        _ownedPromises.TryAdd(owner, 0);
        return owner;
    }

    internal void ForgetPromise(JsPromise promise) => _ownedPromises.TryRemove(promise, out _);

    internal void ReleasePromiseValue(JsValue value)
    {
        if (Environment.CurrentManagedThreadId != OwnerThread)
        {
            try { Enqueue(() => ReleasePromiseValue(value)); }
            catch (ObjectDisposedException) { }
            return;
        }
        // Promise owners are deliberately unscoped. A scoped retained copy may have identical
        // bits, but disposing that copy here would strand the promise owner's native reference.
        if (DetachUnscoped(value)) FreeRaw(value.Raw);
    }

    /// <summary>A promise that settles when the task does; the continuation is routed through <see cref="Post"/> onto the engine thread.</summary>
    public JsValue FromTask(Task task, Func<object?>? result = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        var promise = NewPromise();
        promise.Callbacks = _currentScope?.TakeCallbacks();
        var resultPromise = Retain(promise.Promise);
        if (task.IsCompleted)
        {
            CompleteTaskPromise(promise, task, result);
            return resultPromise;
        }
        task.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(() =>
            QueuePromiseCompletion(promise, () => CompleteTaskPromise(promise, task, result)));
        return resultPromise;
    }

    public JsValue FromTask<T>(Task<T> task) => FromTask(task, () => task.Result);

    /// <summary>A promise that settles with a value task without materializing a replacement <see cref="Task"/>.</summary>
    public JsValue FromValueTask(ValueTask task)
    {
        var awaiter = task.ConfigureAwait(false).GetAwaiter();
        if (awaiter.IsCompleted)
        {
            var callbacks = _currentScope?.TakeCallbacks();
            try { awaiter.GetResult(); return SettleImmediate(Undefined, reject: false); }
            catch (Exception error) { return RejectImmediate(error); }
            finally { DisposeCallbacks(callbacks); }
        }
        var promise = NewPromise();
        promise.Callbacks = _currentScope?.TakeCallbacks();
        var resultPromise = Retain(promise.Promise);
        awaiter.UnsafeOnCompleted(() => QueuePromiseCompletion(promise, () => CompleteValueTaskPromise(promise, awaiter)));
        return resultPromise;
    }

    /// <summary>A promise that settles with a value task result without materializing a replacement <see cref="Task{TResult}"/>.</summary>
    public JsValue FromValueTask<T>(ValueTask<T> task, Func<T, object?>? result = null) =>
        result is null ? FromValueTask(task, static (engine, value) => engine.From(value))
            : FromValueTask(task, (engine, value) => engine.From(result(value)));

    /// <summary>Writes a typed result directly and returns a genuine Promise for both immediate and pending results.</summary>
    public JsValue FromValueTask<T>(ValueTask<T> task, Func<JsEngine, T, JsValue> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        var awaiter = task.ConfigureAwait(false).GetAwaiter();
        if (awaiter.IsCompleted)
        {
            var callbacks = _currentScope?.TakeCallbacks();
            try
            {
                var value = write(this, awaiter.GetResult());
                try { return SettleImmediate(value, reject: false); }
                finally { Release(value); }
            }
            catch (Exception error) { return RejectImmediate(error); }
            finally { DisposeCallbacks(callbacks); }
        }
        var promise = NewPromise();
        promise.Callbacks = _currentScope?.TakeCallbacks();
        var resultPromise = Retain(promise.Promise);
        awaiter.UnsafeOnCompleted(() => QueuePromiseCompletion(promise, () => CompleteValueTaskPromise(promise, awaiter, write)));
        return resultPromise;
    }

    private JsValue RejectImmediate(Exception error)
    {
        var value = NewError(error.Message, error is JsException js ? js.Name : error.GetType().Name);
        try { return SettleImmediate(value, reject: true); }
        finally { Release(value); }
    }

    private JsValue SettleImmediate(JsValue value, bool reject)
    {
        VerifyManagedAccess();
        EnterJavaScript();
        QjsValue promise, resolve, fail;
        Qjs.qjs_new_promise(Context, &promise, &resolve, &fail);
        QjsValue target = reject ? fail : resolve;
        QjsValue receiver = UndefinedRaw();
        var argument = value.Raw;
        QjsValue result;
        try
        {
            if (Qjs.qjs_call(Context, &target, &receiver, 1, &argument, &result) < 0) throw TakeException();
            FreeRaw(result);
            return RegisterValue(promise, owned: true);
        }
        catch { FreeRaw(promise); throw; }
        finally { FreeRaw(resolve); FreeRaw(fail); }
    }

    private static void DisposeCallbacks(List<IDisposable>? callbacks)
    {
        if (callbacks is not null)
            foreach (var callback in callbacks) callback.Dispose();
    }

    private static void QueuePromiseCompletion(JsPromise promise, Action completion) => promise.QueueCompletion(completion);

    private static void CompleteTaskPromise(JsPromise promise, Task task, Func<object?>? result)
    {
        if (promise.IsDisposed)
        {
            _ = task.Exception;
            return;
        }
        try
        {
            if (task.IsFaulted)
                promise.Reject(task.Exception!.GetBaseException());
            else if (task.IsCanceled)
                promise.Reject(new TaskCanceledException(task));
            else
                promise.Resolve(result?.Invoke());
        }
        catch (Exception error)
        {
            promise.Reject(error);
        }
        finally
        {
            promise.Dispose();
        }
    }

    private static void CompleteValueTaskPromise(JsPromise promise, ConfiguredValueTaskAwaitable.ConfiguredValueTaskAwaiter awaiter)
    {
        try
        {
            awaiter.GetResult();
            if (!promise.IsDisposed) promise.ResolveTyped(0, static (engine, _) => engine.Undefined);
        }
        catch (Exception e)
        {
            if (!promise.IsDisposed) promise.Reject(e);
        }
        finally
        {
            promise.Dispose();
        }
    }

    private static void CompleteValueTaskPromise<T>(JsPromise promise,
        ConfiguredValueTaskAwaitable<T>.ConfiguredValueTaskAwaiter awaiter, Func<JsEngine, T, JsValue> write)
    {
        try
        {
            var value = awaiter.GetResult();
            if (!promise.IsDisposed) promise.ResolveTyped(value, write);
        }
        catch (Exception e)
        {
            if (!promise.IsDisposed) promise.Reject(e);
        }
        finally
        {
            promise.Dispose();
        }
    }

    /// <summary>Converts an immediate value or promise result on the engine thread.</summary>
    public ValueTask<T> Resolve<T>(JsValue value, Func<JsEngine, JsValue, T> convert,
        CancellationToken cancellationToken = default) => AwaitAndConvert(value, convert, cancellationToken);

    public ValueTask<object?> Resolve(JsValue value, CancellationToken cancellationToken = default) =>
        Resolve(value, static (engine, result) => engine.ToObject(result), cancellationToken);

    // ---- callbacks from native ----

    private static void InstallCallbacks()
    {
        lock (CallbacksInstalled)
        {
            if (_callbacksInstalled)
                return;
            Qjs.qjs_set_host_callbacks(&HostCall, &HostFinalize, &HostInterrupt);
            _callbacksInstalled = true;
        }
    }

    private static JsEngine? FromOpaque(IntPtr opaque)
    {
        if (opaque == IntPtr.Zero)
            return null;
        return GCHandle.FromIntPtr(opaque).Target as JsEngine;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void HostCall(IntPtr ctx, QjsValue* thisValue, int argc, QjsValue* argv, int magic, QjsValue* result)
    {
        var engine = FromOpaque(Qjs.qjs_context_get_opaque(ctx));
        if (engine is null)
        {
            Qjs.qjs_undefined(result);
            return;
        }
        engine.Dispatch(thisValue, argc, argv, magic, result);
    }

    private void Dispatch(QjsValue* thisValue, int argc, QjsValue* argv, int magic, QjsValue* result)
    {
        using var scope = OpenScope();
        Span<JsValue> args = argc <= 32 ? stackalloc JsValue[argc] : new JsValue[argc];
        for (var i = 0; i < argc; i++)
            args[i] = new JsValue(argv[i]);
        var receiver = new JsValue(*thisValue);
        var call = new JsCall(this, receiver, args, magic);
        try
        {
            if (!_functions.TryGetValue(magic, out var function))
            {
                // A cancelled promise can retain its native reaction after managed cleanup.
                *result = UndefinedRaw();
                return;
            }
            var r = function(call);
            *result = r is null ? UndefinedRaw() : Dup(r.Value.Raw);
        }
        catch (JsTypeError e)
        {
            fixed (char* m = e.Message)
                Qjs.qjs_throw_type_error(Context, m, (nuint)e.Message.Length, result);
        }
        catch (Exception e)
        {
            var text = e.GetType().Name + ": " + e.Message;
            fixed (char* m = text)
                Qjs.qjs_throw_error(Context, m, (nuint)text.Length, result);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void HostFinalize(IntPtr rt, uint classId, IntPtr opaque)
    {
        var engine = FromOpaque(Qjs.qjs_runtime_get_opaque(rt));
        if (engine is null || opaque == IntPtr.Zero)
            return;
        if (classId == 0)
        {
            engine._functions.Remove(checked((int)opaque - 1));
            return;
        }
        var index = (int)opaque - 1;
        var target = engine._objects.Get(index);
        if (target is not null)
            engine._wrapped.Remove(target);
        engine._objects.Remove(index);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int HostInterrupt(IntPtr rt, IntPtr opaque)
    {
        var engine = FromOpaque(Qjs.qjs_runtime_get_opaque(rt));
        if (engine is null)
            return 0;
        if (engine._deadlineTimestamp != 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= engine._deadlineTimestamp)
            return 1;
        return Interlocked.Exchange(ref engine._interruptRequested, 0);
    }

    // ---- raw helpers ----

    internal QjsValue UndefinedRaw() { QjsValue r; Qjs.qjs_undefined(&r); return r; }
    internal QjsValue NullRaw() { QjsValue r; Qjs.qjs_null(&r); return r; }

    private QjsValue Dup(QjsValue raw)
    {
        QjsValue r;
        Qjs.qjs_dup_value(Context, &raw, &r);
        return r;
    }

    internal void FreeRaw(QjsValue raw)
    {
        if (_disposed)
            return;
        if (Environment.CurrentManagedThreadId == OwnerThread)
            Qjs.qjs_free_value(Context, &raw);
        else
        {
            _deferredFrees.Enqueue(raw);
            _workAvailable.Set();
        }
    }

    internal void DeferFree(QjsValue raw)
    {
        if (!_disposed)
        {
            _deferredFrees.Enqueue(raw);
            _workAvailable.Set();
        }
    }

    private void DrainDeferredFrees()
    {
        while (_deferredFrees.TryDequeue(out var raw))
            Qjs.qjs_free_value(Context, &raw);
    }

    /// <summary>Declares the calling thread as the engine's thread after an explicit ownership transfer.</summary>
    public void AdoptCurrentThread()
    {
        OwnerThread = Environment.CurrentManagedThreadId;
        Qjs.qjs_update_stack_top(Runtime);
    }

    private void AssertOwnerThread()
    {
        if (Environment.CurrentManagedThreadId != OwnerThread)
            throw new InvalidOperationException($"QuickJS engine belongs to thread {OwnerThread}, not {Environment.CurrentManagedThreadId}");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        AssertOwnerThread();
        lock (_queueGate) _acceptingWork = false;
        foreach (var completion in _postedCompletions.Values)
            completion.Reject(new ObjectDisposedException(nameof(JsEngine)));
        _postedCompletions.Clear();
        DrainDeferredFrees();
        while (_pendingCompletions.Count > 0)
        {
            var pending = _pendingCompletions.First();
            pending.Reject(new ObjectDisposedException(nameof(JsEngine)));
        }
        foreach (var promise in _ownedPromises.Keys) promise.Dispose();
        _ownedPromises.Clear();
        RetireBindingResources();
        while (_currentScope is { } scope) scope.Dispose();
        _disposed = true;
        _workAvailable.Set();
        for (var i = _unscopedValues.Count - 1; i >= 0; i--)
        {
            var raw = _unscopedValues[i].Raw;
            Qjs.qjs_free_value(Context, &raw);
        }
        _unscopedValues.Clear();
        foreach (var entry in _roots)
        {
            var raw = entry.Value;
            Qjs.qjs_free_value(Context, &raw);
        }
        _roots.Clear();
        Qjs.qjs_context_free(Context);
        Qjs.qjs_runtime_free(Runtime);
        _self.Free();
        _functions.Clear();
        _wrapped.Clear();
        _classes.Clear();
        _classesByType.Clear();
        _objects.Clear();
        while (_posted.TryDequeue(out _)) { }
        _workAvailable.Dispose();
    }
}

/// <summary>A promise with its resolving functions, all owned.</summary>
public sealed class JsPromise : IDisposable
{
    private JsEngine? _engine;
    private Action? _completion;
    private int _disposed;
    internal List<IDisposable>? Callbacks;
    internal bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    internal JsPromise(JsEngine engine, JsValue promise, JsValue resolve, JsValue reject)
    {
        _engine = engine;
        Promise = promise;
        ResolveFunction = resolve;
        RejectFunction = reject;
    }

    public JsValue Promise { get; }
    public JsValue ResolveFunction { get; }
    public JsValue RejectFunction { get; }

    public void Resolve(object? value)
    {
        var engine = GetEngine();
        using var scope = engine.OpenScope();
        engine.Call(ResolveFunction, null, engine.From(value));
    }

    internal void ResolveTyped<T>(T value, Func<JsEngine, T, JsValue> write)
    {
        var engine = GetEngine();
        using var scope = engine.OpenScope();
        engine.Call(ResolveFunction, null, write(engine, value));
    }

    public void Reject(Exception error)
    {
        var engine = GetEngine();
        using var scope = engine.OpenScope();
        var e = engine.NewError(error.Message, error is JsException js ? js.Name : error.GetType().Name);
        engine.Call(RejectFunction, null, e);
    }

    private JsEngine GetEngine()
    {
        var engine = Volatile.Read(ref _engine);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0 || engine is null || engine.IsDisposed, this);
        return engine;
    }

    internal void QueueCompletion(Action completion)
    {
        Interlocked.Exchange(ref _completion, completion);
        var engine = Volatile.Read(ref _engine);
        if (engine is null || IsDisposed) { ConsumeCompletion(); return; }
        try { engine.Post(ConsumeCompletion); }
        catch (ObjectDisposedException) { Dispose(); ConsumeCompletion(); }
    }

    private void ConsumeCompletion() => Interlocked.Exchange(ref _completion, null)?.Invoke();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        var engine = Interlocked.Exchange(ref _engine, null)!;
        if (Callbacks is { } callbacks)
        {
            foreach (var callback in callbacks) callback.Dispose();
            Callbacks = null;
        }
        engine.ReleasePromiseValue(Promise);
        engine.ReleasePromiseValue(ResolveFunction);
        engine.ReleasePromiseValue(RejectFunction);
        engine.ForgetPromise(this);
        ConsumeCompletion();
    }
}

/// <summary>Slot table mapping QuickJS opaque pointers to .NET objects without pinning or GCHandles per object.</summary>
internal sealed class HandleTable
{
    private readonly List<object?> _items = [];
    private readonly Stack<int> _free = new();

    public void Clear()
    {
        _items.Clear();
        _free.Clear();
    }

    public int Add(object target)
    {
        if (_free.TryPop(out var slot))
        {
            _items[slot] = target;
            return slot;
        }
        _items.Add(target);
        return _items.Count - 1;
    }

    public object? Get(int slot) => (uint)slot < (uint)_items.Count ? _items[slot] : null;

    public void Remove(int slot)
    {
        if ((uint)slot >= (uint)_items.Count || _items[slot] is null)
            return;
        _items[slot] = null;
        _free.Push(slot);
    }
}
