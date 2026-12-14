namespace SoloUI;

/// <summary>A property declaration and the operations used to edit and write it.</summary>
/// <typeparam name="TOwner">The type that owns the property.</typeparam>
/// <typeparam name="TValue">The property type.</typeparam>
public sealed class DesignValue<TOwner, TValue> : DesignMember, IDesignValue where TOwner : class
{
    internal DesignValue(string name, Func<TOwner, TValue> get, Action<TOwner, TValue> set,
        TryReadDeclaration<TOwner, TValue> declared, Action<TOwner> reset, WriteDeclaration<TValue> write) : base(name)
    {
        Get = get;
        Set = set;
        TryGetDeclaredValue = declared;
        Reset = reset;
        Write = write;
    }

    /// <summary>Gets the value exposed by the ordinary property getter.</summary>
    public Func<TOwner, TValue> Get { get; }

    /// <summary>Assigns a value through the ordinary property setter.</summary>
    public Action<TOwner, TValue> Set { get; }

    /// <summary>Reads the exact declaration to persist, independent of the effective getter.</summary>
    public TryReadDeclaration<TOwner, TValue> TryGetDeclaredValue { get; }

    /// <summary>Restores the inherited or default declaration.</summary>
    public Action<TOwner> Reset { get; }

    /// <summary>Writes the actual declaration as source.</summary>
    public WriteDeclaration<TValue> Write { get; }

    object? IDesignValue.Read(object instance) => Get((TOwner)instance);

    Type IDesignValue.ValueType => typeof(TValue);

    void IDesignValue.SetValue(object instance, object? value) => Set((TOwner)instance, DesignValueType.Read<TValue>(value));

    void IDesignValue.Reset(object instance) => Reset((TOwner)instance);

    bool IDesignValue.TryReadDeclared(object instance, out object? value)
    {
        var found = TryGetDeclaredValue((TOwner)instance, out var declared);
        value = declared;
        return found;
    }

    string IDesignValue.Write(DesignWriteContext context, object? value) =>
        Write(context, DesignValueType.Read<TValue>(value));
}

/// <summary>Reads and writes a declared value selected through an untyped design table.</summary>
public interface IDesignValue
{
    /// <summary>Gets the declared CLR type, including nullable value types.</summary>
    Type ValueType { get; }

    /// <summary>Reads the property's current effective value.</summary>
    object? Read(object instance);

    /// <summary>Sets the property through the same setter used by handwritten code.</summary>
    void SetValue(object instance, object? value);

    /// <summary>Clears the property's declaration and restores its default or inheritance.</summary>
    void Reset(object instance);

    /// <summary>Reads a declared value, boxing value types for design inspection.</summary>
    bool TryReadDeclared(object instance, out object? value);

    /// <summary>Writes the expression for a previously captured declared value.</summary>
    string Write(DesignWriteContext context, object? value);
}

/// <summary>The public subscription operations for a named UI event.</summary>
/// <typeparam name="TOwner">The type declaring the event.</typeparam>
/// <typeparam name="TArgs">Its event argument type.</typeparam>
public sealed class DesignEvent<TOwner, TArgs> : DesignMember, IDesignEvent where TOwner : class
{
    internal DesignEvent(string name, Action<TOwner, UIHandler<TArgs>> add,
        Action<TOwner, UIHandler<TArgs>> remove, bool isDefault) : base(name)
    {
        Add = add;
        Remove = remove;
        IsDefault = isDefault;
    }

    /// <summary>Subscribes through the public event.</summary>
    public Action<TOwner, UIHandler<TArgs>> Add { get; }

    /// <summary>Unsubscribes through the public event.</summary>
    public Action<TOwner, UIHandler<TArgs>> Remove { get; }

    /// <summary>Gets whether this entry is the type's default event.</summary>
    public bool IsDefault { get; }
}

/// <summary>The public subscription operations for a synchronous paint event.</summary>
/// <typeparam name="TOwner">The type declaring the event.</typeparam>
public sealed class DesignPaintEvent<TOwner> : DesignMember, IDesignEvent where TOwner : class
{
    internal DesignPaintEvent(string name, Action<TOwner, UIPaintHandler> add,
        Action<TOwner, UIPaintHandler> remove, bool isDefault) : base(name)
    {
        Add = add;
        Remove = remove;
        IsDefault = isDefault;
    }

    /// <summary>Subscribes through the public event.</summary>
    public Action<TOwner, UIPaintHandler> Add { get; }

    /// <summary>Unsubscribes through the public event.</summary>
    public Action<TOwner, UIPaintHandler> Remove { get; }

    /// <summary>Gets whether this entry is the type's default event.</summary>
    public bool IsDefault { get; }
}

/// <summary>Identifies the default event without knowing its compiled argument type.</summary>
public interface IDesignEvent
{
    /// <summary>Gets whether this entry is the type's default event.</summary>
    bool IsDefault { get; }
}

/// <summary>Identifies how a property relates to other objects.</summary>
public enum DesignContentKind
{
    /// <summary>A single owned object.</summary>
    Slot,
    /// <summary>An ordered collection of owned objects.</summary>
    Collection,
    /// <summary>A reference to an object owned elsewhere.</summary>
    Reference,
}

/// <summary>Describes a typed slot, collection or reference in the public object model.</summary>
/// <typeparam name="TOwner">The described type.</typeparam>
/// <typeparam name="TValue">The property's type.</typeparam>
public sealed class DesignContent<TOwner, TValue> : DesignMember, IDesignContent where TOwner : class
{
    internal DesignContent(string name, DesignContentKind kind, Func<TOwner, TValue> get, Action<TOwner, TValue>? set)
        : base(name)
    {
        Kind = kind;
        Get = get;
        Set = set;
    }

    /// <summary>Gets the relationship between owner and value.</summary>
    public DesignContentKind Kind { get; }

    /// <summary>Reads the existing public value.</summary>
    public Func<TOwner, TValue> Get { get; }

    /// <summary>Sets the public value, when the member has a setter.</summary>
    public Action<TOwner, TValue>? Set { get; }

    Type IDesignContent.ValueType => typeof(TValue);

    object? IDesignContent.Read(object owner) => Get((TOwner)owner);

    void IDesignContent.Assign(object owner, object? value)
    {
        var set = Set ?? throw new InvalidOperationException("Edit a collection through its ordered operations.");
        set((TOwner)owner, DesignValueType.Read<TValue>(value));
    }
}

/// <summary>Reads live content through the declared public relationship.</summary>
public interface IDesignContent
{
    /// <summary>Gets whether this entry owns or references the content.</summary>
    DesignContentKind Kind { get; }

    /// <summary>Gets the declared type accepted by assignment, or the item type accepted by ordered insertion.</summary>
    /// <remarks>For ordered content, <see cref="Read"/> still returns the collection.</remarks>
    Type ValueType { get; }

    /// <summary>Reads the actual content or reference on the owner.</summary>
    object? Read(object owner);

    /// <summary>Assigns a slot or reference through its public setter.</summary>
    void Assign(object owner, object? value);
}

/// <summary>An editable collection in the registered design model.</summary>
public interface IDesignItems : IDesignContent
{
    /// <summary>Reads the current number of objects.</summary>
    int Count(object owner);

    /// <summary>Reads an object in collection order.</summary>
    object? ReadAt(object owner, int index);

    /// <summary>Inserts an object through the collection's normal ownership operation.</summary>
    void Insert(object owner, int index, object? value);

    /// <summary>Removes the object at the given position.</summary>
    void RemoveAt(object owner, int index);
}

internal sealed class DesignCollection<TOwner, TItem>(string name, Func<TOwner, IReadOnlyList<TItem>> get,
    Action<TOwner, int, TItem> insert, Action<TOwner, int> removeAt) : DesignMember(name), IDesignItems where TOwner : class
{
    public DesignContentKind Kind => DesignContentKind.Collection;
    public Type ValueType => typeof(TItem);
    public object Read(object owner) => get((TOwner)owner);
    public int Count(object owner) => get((TOwner)owner).Count;
    public object? ReadAt(object owner, int index) => get((TOwner)owner)[index];
    public void Insert(object owner, int index, object? value) => insert((TOwner)owner, index, DesignValueType.Read<TItem>(value));
    public void RemoveAt(object owner, int index) => removeAt((TOwner)owner, index);

    public void Assign(object owner, object? value) =>
        throw new InvalidOperationException("Edit a collection through its ordered operations.");
}

internal static class DesignValueType
{
    internal static T Read<T>(object? value)
    {
        if (value is T typed)
        {
            return typed;
        }

        if (value is null && default(T) is null)
        {
            return new DefaultValue<T>(default).Value;
        }

        throw new ArgumentException("The value does not have the member's declared type.", nameof(value));
    }

    // Only used for nullable types and reference types whose actual public setter decides whether null is valid.
    private readonly struct DefaultValue<T>
    {
        [System.Diagnostics.CodeAnalysis.AllowNull]
        internal readonly T Value;

        internal DefaultValue(T? value) => Value = value;
    }
}

/// <summary>Documents a member that belongs to handwritten application code.</summary>
public sealed class DesignCodeOnly : DesignMember
{
    internal DesignCodeOnly(string name, string reason) : base(name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    /// <summary>Gets why the designer cannot author this member.</summary>
    public string Reason { get; }
}
