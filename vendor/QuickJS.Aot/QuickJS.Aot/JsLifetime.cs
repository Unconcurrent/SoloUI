namespace QuickJS.Aot;

/// <summary>
/// Deterministic lifetime boundary for transient JavaScript values. Remaining values are released when
/// the scope closes. Raw values are deliberately unsafe; copies do not create new native references.
/// </summary>
public sealed class JsScope : IDisposable
{
    private readonly JsEngine _engine;
    private readonly JsScope? _parent;
    private readonly List<JsValue> _values = [];
    private List<IDisposable>? _callbacks;
    private bool _disposed;

    internal JsScope(JsEngine engine, JsScope? parent)
    {
        _engine = engine;
        _parent = parent;
    }

    internal void Track(JsValue value)
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(JsScope));
        _values.Add(value);
    }

    internal void TrackCallback(IDisposable callback) => (_callbacks ??= []).Add(callback);

    internal JsEngine VerifyLive()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _engine.VerifyManagedAccess();
        return _engine;
    }

    /// <summary>Keeps a checked value in this scope independently of the supplied owner.</summary>
    public JsValueBorrowed Borrow(JsValueManaged value)
    {
        VerifyLive();
        _engine.VerifyCurrentScope(this);
        return new(this, _engine.Retain(value.CheckedRaw(_engine)));
    }

    internal List<IDisposable>? TakeCallbacks()
    {
        var callbacks = _callbacks;
        _callbacks = null;
        return callbacks;
    }

    internal bool Detach(JsValue value)
    {
        for (var i = _values.Count - 1; i >= 0; i--)
        {
            if (_values[i].A != value.A || _values[i].B != value.B)
                continue;
            _values.RemoveAt(i);
            return true;
        }
        return _parent?.Detach(value) ?? false;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _engine.CloseScope(this, _parent, _values);
        _disposed = true;
        _values.Clear();
        if (_callbacks is { } callbacks)
        {
            foreach (var callback in callbacks) callback.Dispose();
            _callbacks = null;
        }
    }
}

/// <summary>An explicit persistent owner for a JavaScript value that must outlive a scope.</summary>
public sealed class JsRoot : IDisposable
{
    private JsEngine? _engine;
    private readonly long _id;
    private readonly JsValue _value;

    internal JsRoot(JsEngine engine, long id, JsValue value)
    {
        _engine = engine;
        _id = id;
        _value = value;
    }

    public JsValue Value
    {
        get
        {
            ObjectDisposedException.ThrowIf(_engine is null || _engine.IsDisposed, this);
            return _value;
        }
    }

    ~JsRoot() => Interlocked.Exchange(ref _engine, null)?.ReleaseRoot(_id);

    public void Dispose()
    {
        Interlocked.Exchange(ref _engine, null)?.ReleaseRoot(_id);
        GC.SuppressFinalize(this);
    }
}
