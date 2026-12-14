namespace QuickJS.Aot;

/// <summary>Arguments of a host function call. Argument values are borrowed: retain them to keep them.</summary>
public readonly ref struct JsCall
{
    internal JsCall(JsEngine engine, JsValue thisValue, ReadOnlySpan<JsValue> args, int magic)
    {
        Engine = engine;
        This = thisValue;
        Args = args;
        Magic = magic;
    }

    public JsEngine Engine { get; }

    /// <summary>The receiver, or <c>new.target</c> for constructor calls.</summary>
    public JsValue This { get; }

    public ReadOnlySpan<JsValue> Args { get; }

    public int Count => Args.Length;

    internal int Magic { get; }

    /// <summary>The argument at <paramref name="index"/>, or an undefined value when absent.</summary>
    public JsValue Arg(int index) => index < Args.Length ? Args[index] : Engine.Undefined;

    public bool Has(int index) => index < Args.Length && !Engine.IsUndefined(Args[index]);

    /// <summary>The .NET object wrapped by <see cref="This"/>, or throws a TypeError-style exception.</summary>
    public T ThisAs<T>() where T : class =>
        Engine.ToHostObject<T>(This) ?? throw new JsTypeError($"'this' is not a {typeof(T).Name}");
}

/// <summary>A host function: returns an owned or borrowed value (borrowed values are retained), or null for undefined.</summary>
public delegate JsValue? JsFunction(JsCall call);

/// <summary>A host class constructor that returns the .NET object to wrap.</summary>
public delegate object? JsConstructor(JsCall call);

/// <summary>Thrown by host code to produce a JS TypeError instead of a plain Error.</summary>
public sealed class JsTypeError(string message) : Exception(message);

/// <summary>
/// A JS class backed by .NET objects: a constructor function, a prototype with methods and accessors,
/// and static members on the constructor. Instances carry their .NET object in the QuickJS opaque slot.
/// </summary>
public sealed class HostClass
{
    internal HostClass(JsEngine engine, string name, uint classId, JsValue constructor, JsValue prototype, HostClass? parent)
    {
        Engine = engine;
        Name = name;
        ClassId = classId;
        Constructor = constructor;
        Prototype = prototype;
        Parent = parent;
    }

    public JsEngine Engine { get; }
    public string Name { get; }
    public uint ClassId { get; }

    /// <summary>The constructor function; expose it to scripts by placing it on the global object or a namespace.</summary>
    public JsValue Constructor { get; }

    public JsValue Prototype { get; }

    public HostClass? Parent { get; }

    /// <summary>Instance method on the prototype.</summary>
    public HostClass Method(string name, JsFunction fn, int length = 0)
    {
        var f = Engine.NewFunction(name, fn, length);
        try { Engine.DefineConstant(Prototype, name, f, enumerable: false); }
        finally { Engine.Release(f); }
        return this;
    }

    /// <summary>Instance accessor on the prototype.</summary>
    public HostClass Property(string name, JsFunction getter, JsFunction? setter = null)
    {
        var g = Engine.NewFunction("get " + name, getter);
        JsValue? s = setter is null ? null : Engine.NewFunction("set " + name, setter, 1);
        try { Engine.DefineAccessor(Prototype, name, g, s, enumerable: true); }
        finally
        {
            if (s is { } setterValue) Engine.Release(setterValue);
            Engine.Release(g);
        }
        return this;
    }

    /// <summary>Static method on the constructor.</summary>
    public HostClass StaticMethod(string name, JsFunction fn, int length = 0)
    {
        var f = Engine.NewFunction(name, fn, length);
        try { Engine.DefineConstant(Constructor, name, f, enumerable: false); }
        finally { Engine.Release(f); }
        return this;
    }

    /// <summary>Static accessor on the constructor.</summary>
    public HostClass StaticProperty(string name, JsFunction getter, JsFunction? setter = null)
    {
        var g = Engine.NewFunction("get " + name, getter);
        JsValue? s = setter is null ? null : Engine.NewFunction("set " + name, setter, 1);
        try { Engine.DefineAccessor(Constructor, name, g, s, enumerable: true); }
        finally
        {
            if (s is { } setterValue) Engine.Release(setterValue);
            Engine.Release(g);
        }
        return this;
    }

    /// <summary>Constant on the constructor (enum members, static readonly fields).</summary>
    public HostClass Constant(string name, object? value)
    {
        var v = Engine.From(value);
        try { Engine.DefineConstant(Constructor, name, v, enumerable: true); }
        finally { Engine.Release(v); }
        return this;
    }

    /// <summary>Wraps a .NET object as an instance of this class (same object, same JS object while it lives).</summary>
    public JsValue Wrap(object target) => Engine.Wrap(target, this);

    public bool IsInstance(JsValue value) => Engine.TryGetHostObject(value, out _, this);
}
