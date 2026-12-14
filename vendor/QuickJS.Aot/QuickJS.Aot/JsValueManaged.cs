namespace QuickJS.Aot;

/// <summary>An engine-owned JavaScript value with a checked, deterministic lifetime.</summary>
public sealed class JsValueManaged : IDisposable
{
    private readonly JsEngine _engine;
    private readonly JsRoot _root;

    internal JsValueManaged(JsEngine engine, JsValue value)
    {
        _engine = engine;
        _root = engine.Root(value);
    }

    internal JsValue CheckedRaw(JsEngine engine)
    {
        if (!ReferenceEquals(_engine, engine)) throw new ArgumentException("The value belongs to another JavaScript engine.");
        _engine.VerifyManagedAccess();
        return _root.Value;
    }

    /// <summary>Duplicates this owner so either handle can be disposed independently.</summary>
    public JsValueManaged Retain() => new(_engine, CheckedRaw(_engine));

    /// <summary>Uses the raw value while this owner remains live on its engine thread.</summary>
    public JsValue DangerousGetRaw() => CheckedRaw(_engine);

    /// <summary>Converts this value on the owner thread.</summary>
    public T Read<T>(Func<JsEngine, JsValue, T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        using var scope = _engine.OpenScope();
        return read(_engine, CheckedRaw(_engine));
    }

    /// <summary>Retains the specified property independently of this object.</summary>
    public JsValueManaged GetProperty(string name) => Read((engine, value) => engine.Manage(engine.GetProperty(value, name)));

    /// <summary>Reads and converts a property in one operation.</summary>
    public T GetProperty<T>(string name, Func<JsEngine, JsValue, T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        using var scope = _engine.OpenScope();
        return read(_engine, _engine.GetProperty(CheckedRaw(_engine), name));
    }

    /// <summary>Sets a property to a live value from the same engine.</summary>
    public void SetProperty(string name, JsValueManaged value) =>
        _engine.SetProperty(CheckedRaw(_engine), name, value.CheckedRaw(_engine));

    /// <summary>Calls this function and converts its result on the engine thread, after any promise settles.</summary>
    public ValueTask<T> Call<T>(Func<JsEngine, JsValue, T> read, JsValueManaged? receiver = null,
        CancellationToken cancellationToken = default, params ReadOnlySpan<JsValueManaged> arguments)
    {
        ArgumentNullException.ThrowIfNull(read);
        cancellationToken.ThrowIfCancellationRequested();
        using var scope = _engine.OpenScope();
        var function = CheckedRaw(_engine);
        var target = receiver?.CheckedRaw(_engine);
        Span<JsValue> raw = arguments.Length <= 8 ? stackalloc JsValue[arguments.Length] : new JsValue[arguments.Length];
        for (int index = 0; index < raw.Length; index++) raw[index] = arguments[index].CheckedRaw(_engine);
        return _engine.Resolve(_engine.Call(function, target, raw), read, cancellationToken);
    }

    public void Dispose() => _root.Dispose();
}

/// <summary>A stack-only value kept alive by the scope that borrowed it.</summary>
public readonly ref struct JsValueBorrowed
{
    private readonly JsScope? _scope;
    private readonly JsValue _value;

    internal JsValueBorrowed(JsScope scope, JsValue value) { _scope = scope; _value = value; }

    private JsEngine Engine => (_scope ?? throw new InvalidOperationException("No scoped value is available.")).VerifyLive();

    public T Read<T>(Func<JsEngine, JsValue, T> read) => read(Engine, _value);

    public JsValueManaged Retain() => Engine.Manage(_value);
}
