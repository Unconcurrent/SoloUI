namespace QuickJS.Aot;

public sealed partial class JsEngine
{
    internal Func<Type, HostClass?>? BindingResolver { get; set; }
    private HashSet<object>? _bindingResources;

    /// <summary>Tracks disposable objects constructed by a generated binding.</summary>
    public T OwnBinding<T>(T value) where T : class
    {
        VerifyManagedAccess();
        if (value is IDisposable or IAsyncDisposable)
            (_bindingResources ??= new(ReferenceEqualityComparer.Instance)).Add(value);
        return value;
    }

    /// <summary>Wraps a typed native return through its lazily registered constructor.</summary>
    public JsValue FromBound(object? value, Type type)
    {
        VerifyManagedAccess();
        if (value is null) return Retain(Null);
        var binding = ClassFor(type) ?? BindingResolver?.Invoke(type) ?? throw new JsTypeError($"No binding for '{type.Name}'.");
        return Wrap(OwnBinding(value), binding);
    }

    /// <summary>Disposes an owned binding synchronously.</summary>
    public void DisposeBinding(IDisposable value)
    {
        VerifyManagedAccess();
        if (_bindingResources?.Remove(value) == true) value.Dispose();
    }

    /// <summary>Disposes an owned binding asynchronously.</summary>
    public ValueTask DisposeBindingAsync(IAsyncDisposable value)
    {
        VerifyManagedAccess();
        return _bindingResources?.Remove(value) == true ? value.DisposeAsync() : default;
    }

    /// <summary>Uses the native dispose methods for language-level using and await using.</summary>
    public void InstallBindingDisposal(HostClass binding)
    {
        using var scope = OpenScope();
        var install = Eval("""
            proto => {
              if (typeof proto.Dispose === "function") Object.defineProperty(proto, Symbol.dispose, { value: proto.Dispose });
              if (typeof proto.DisposeAsync === "function") Object.defineProperty(proto, Symbol.asyncDispose, { value: proto.DisposeAsync });
            }
            """);
        _ = Call(install, null, binding.Prototype);
    }

    private void RetireBindingResources()
    {
        if (_bindingResources is not { } resources) return;
        _bindingResources = null;
        foreach (var resource in resources)
        {
            try
            {
                if (resource is IDisposable sync) sync.Dispose();
                else if (resource is IAsyncDisposable async) _ = ObserveAsyncDisposal(async.DisposeAsync());
            }
            catch (Exception error) { System.Diagnostics.Trace.TraceError(error.ToString()); }
        }
    }

    private static async Task ObserveAsyncDisposal(ValueTask disposal)
    {
        try { await disposal.ConfigureAwait(false); }
        catch (Exception error) { System.Diagnostics.Trace.TraceError(error.ToString()); }
    }
}
