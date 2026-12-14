namespace SoloUI;

/// <summary>Collects typed declarations before publishing an immutable table.</summary>
/// <typeparam name="TOwner">The described type.</typeparam>
public sealed class DesignTableBuilder<TOwner> where TOwner : class
{
    private readonly List<DesignMember> _members = [];
    private readonly List<(DesignMember Member, Func<object?, bool> Predicate)> _initializationPriorities = [];
    private readonly DesignTable? _baseTable;
    private readonly Func<TOwner>? _factory;
    private bool _hasDefaultEvent;

    internal DesignTableBuilder(DesignTable? baseTable, Func<TOwner>? factory)
    {
        _baseTable = baseTable;
        _factory = factory;
    }

    /// <summary>Describes a value, its actual declaration, reset operation and writer.</summary>
    public DesignTableBuilder<TOwner> Value<TValue>(string name, Func<TOwner, TValue> get, Action<TOwner, TValue> set,
        TryReadDeclaration<TOwner, TValue> declared, Action<TOwner> reset, WriteDeclaration<TValue> write) =>
        Value(name, get, set, declared, reset, write, initializeFirstWhen: null);

    /// <summary>Describes a value that can precede the table's ordinary order for specific recorded declarations.</summary>
    public DesignTableBuilder<TOwner> Value<TValue>(string name, Func<TOwner, TValue> get, Action<TOwner, TValue> set,
        TryReadDeclaration<TOwner, TValue> declared, Action<TOwner> reset, WriteDeclaration<TValue> write,
        Func<TValue, bool>? initializeFirstWhen) =>
        AddValue(name, get, set, declared, reset, write, initializeFirstWhen, editRevision: null);

    internal DesignTableBuilder<TOwner> RevisionedValue<TValue>(string name, Func<TOwner, TValue> get, Action<TOwner, TValue> set,
        TryReadDeclaration<TOwner, TValue> declared, Action<TOwner> reset, WriteDeclaration<TValue> write,
        Func<TOwner, long> editRevision)
    {
        ArgumentNullException.ThrowIfNull(editRevision);
        return AddValue(name, get, set, declared, reset, write, initializeFirstWhen: null, editRevision);
    }

    private DesignTableBuilder<TOwner> AddValue<TValue>(string name, Func<TOwner, TValue> get, Action<TOwner, TValue> set,
        TryReadDeclaration<TOwner, TValue> declared, Action<TOwner> reset, WriteDeclaration<TValue> write,
        Func<TValue, bool>? initializeFirstWhen, Func<TOwner, long>? editRevision)
    {
        ArgumentNullException.ThrowIfNull(get);
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(reset);
        ArgumentNullException.ThrowIfNull(write);
        var member = new DesignValue<TOwner, TValue>(name, get, set, declared, reset, write)
        {
            EditRevision = editRevision is null ? null : owner => editRevision((TOwner)owner),
        };
        Add(member);
        if (initializeFirstWhen is not null)
        {
            _initializationPriorities.Add((member, value => initializeFirstWhen(DesignValueType.Read<TValue>(value))));
        }
        return this;
    }

    /// <summary>Describes an ordinary event and its add/remove operations.</summary>
    public DesignTableBuilder<TOwner> Event<TArgs>(string name, Action<TOwner, UIHandler<TArgs>> add,
        Action<TOwner, UIHandler<TArgs>> remove, bool isDefault)
    {
        ArgumentNullException.ThrowIfNull(add);
        ArgumentNullException.ThrowIfNull(remove);
        return AddEvent(new DesignEvent<TOwner, TArgs>(name, add, remove, isDefault), isDefault);
    }

    /// <summary>Describes a synchronous paint event and its add/remove operations.</summary>
    public DesignTableBuilder<TOwner> PaintEvent(string name, Action<TOwner, UIPaintHandler> add,
        Action<TOwner, UIPaintHandler> remove, bool isDefault)
    {
        ArgumentNullException.ThrowIfNull(add);
        ArgumentNullException.ThrowIfNull(remove);
        return AddEvent(new DesignPaintEvent<TOwner>(name, add, remove, isDefault), isDefault);
    }

    private DesignTableBuilder<TOwner> AddEvent(DesignMember member, bool isDefault)
    {
        if (isDefault && _hasDefaultEvent)
        {
            throw new InvalidOperationException("A type can declare one default event.");
        }

        Add(member);
        _hasDefaultEvent |= isDefault;
        return this;
    }

    /// <summary>Describes a named owned slot.</summary>
    public DesignTableBuilder<TOwner> Slot<TValue>(string name, Func<TOwner, TValue> get, Action<TOwner, TValue> set) =>
        Content(name, DesignContentKind.Slot, get, set);

    /// <summary>Describes a named collection of owned objects.</summary>
    public DesignTableBuilder<TOwner> Collection<TItem>(string name, Func<TOwner, IReadOnlyList<TItem>> get,
        Action<TOwner, int, TItem> insert, Action<TOwner, int> removeAt)
    {
        ArgumentNullException.ThrowIfNull(get);
        ArgumentNullException.ThrowIfNull(insert);
        ArgumentNullException.ThrowIfNull(removeAt);
        return Add(new DesignCollection<TOwner, TItem>(name, get, insert, removeAt));
    }

    /// <summary>Describes a reference to an object already owned elsewhere.</summary>
    public DesignTableBuilder<TOwner> Reference<TValue>(string name, Func<TOwner, TValue> get, Action<TOwner, TValue> set) =>
        Content(name, DesignContentKind.Reference, get, set);

    /// <summary>Records a member only handwritten application code may author.</summary>
    public DesignTableBuilder<TOwner> CodeOnly(string name, string reason) => Add(new DesignCodeOnly(name, reason));

    /// <summary>Copies the current declarations into a read-only table.</summary>
    public DesignTable<TOwner> Build() =>
        new(_baseTable, _factory, [.. _members], [.. _initializationPriorities]);

    private DesignTableBuilder<TOwner> Content<TValue>(string name, DesignContentKind kind, Func<TOwner, TValue> get,
        Action<TOwner, TValue> set)
    {
        ArgumentNullException.ThrowIfNull(get);
        ArgumentNullException.ThrowIfNull(set);

        return Add(new DesignContent<TOwner, TValue>(name, kind, get, set));
    }

    private DesignTableBuilder<TOwner> Add(DesignMember member)
    {
        foreach (var item in _members)
        {
            if (item.Name == member.Name)
            {
                throw new ArgumentException("A design member is already declared with this name.", nameof(member));
            }
        }

        _members.Add(member);
        return this;
    }
}
