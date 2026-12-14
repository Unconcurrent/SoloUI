namespace SoloUI;

/// <summary>Reads an actual declaration, separately from its effective or confirmed value.</summary>
/// <typeparam name="TOwner">The type that owns the declaration.</typeparam>
/// <typeparam name="TValue">The declared value type.</typeparam>
/// <param name="owner">The object carrying the declaration.</param>
/// <param name="value">The declaration, when present.</param>
/// <returns>Whether the owner has an explicit declaration.</returns>
public delegate bool TryReadDeclaration<in TOwner, TValue>(TOwner owner, out TValue value);

/// <summary>An output writer for one typed design declaration.</summary>
/// <typeparam name="TValue">The declared value type.</typeparam>
/// <param name="context">The current output scope.</param>
/// <param name="value">The explicit declared value.</param>
/// <returns>A construction expression for the value.</returns>
public delegate string WriteDeclaration<in TValue>(DesignWriteContext context, TValue value);

/// <summary>Resolves named shared values while writing a designer partial.</summary>
public abstract class DesignWriteContext
{
    /// <summary>Writes a reference to an object already declared in the output scope.</summary>
    /// <param name="value">The actual shared object, used by identity.</param>
    /// <returns>The expression referring to that object.</returns>
    public abstract string Reference(object value);

    /// <summary>Writes an immutable font request in this output scope.</summary>
    public abstract string Font(Text.Font value);

    /// <summary>Writes the named system cursor or a shared custom cursor's construction expression.</summary>
    public abstract string Cursor(Input.Cursor value);

    /// <summary>Writes a theme request and preserves the identity of a shared custom theme.</summary>
    public abstract string Theme(Theme value);

    /// <summary>Writes a construction expression in this output scope, allowing one alias per shared instance.</summary>
    /// <param name="value">The instance whose reference identity is preserved.</param>
    /// <param name="expression">Its typed construction expression.</param>
    /// <returns>An alias in contexts that allocate shared locals, or the inline expression.</returns>
    public virtual string SharedResource(object value, string expression) => expression;

    internal virtual string? RegisteredResource(object value) => null;
}

/// <summary>An immutable description of one designable type and its base declaration.</summary>
public abstract class DesignTable
{
    private readonly (DesignMember Member, Func<object?, bool> Predicate)[] _initializationPriorities;

    private protected DesignTable(DesignTable? baseTable, IReadOnlyList<DesignMember> members,
        (DesignMember Member, Func<object?, bool> Predicate)[] initializationPriorities)
    {
        _initializationPriorities = initializationPriorities;
        BaseTable = baseTable;
        Members = members;
    }

    /// <summary>Starts a table with its base metadata and optional parameterless factory.</summary>
    /// <typeparam name="TOwner">The type described by the new table.</typeparam>
    /// <param name="baseTable">The declared base metadata, or null for a root description.</param>
    /// <param name="factory">The ordinary parameterless constructor, or null for a non-creatable base.</param>
    /// <returns>A builder whose results are immutable.</returns>
    public static DesignTableBuilder<TOwner> Extend<TOwner>(DesignTable? baseTable, Func<TOwner>? factory) where TOwner : class =>
        new(baseTable, factory);

    /// <summary>Gets the inherited type description, or null for a root description.</summary>
    public DesignTable? BaseTable { get; }

    /// <summary>Gets the entries declared by this type. Inherited entries live in <see cref="BaseTable"/>.</summary>
    public IReadOnlyList<DesignMember> Members { get; }

    /// <summary>Enumerates this table's members in the order for constructing a recorded initial declaration.</summary>
    /// <param name="read">Looks up only declarations saved for the object being initialized.</param>
    /// <returns>The table's actual entries in initialization order.</returns>
    public IEnumerable<DesignMember> InitializationOrder(Func<DesignMember, DesignDeclaration?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (_initializationPriorities.Length == 0) { return Members; }

        var ordered = new List<DesignMember>(Members.Count);
        foreach (var entry in _initializationPriorities)
        {
            if (read(entry.Member) is { } declaration && entry.Predicate(declaration.Value))
            {
                ordered.Add(entry.Member);
            }
        }
        foreach (var member in Members)
        {
            if (!ordered.Contains(member)) { ordered.Add(member); }
        }
        return ordered;
    }

    internal bool Contains(DesignMember member)
    {
        for (DesignTable? table = this; table is not null; table = table.BaseTable)
        {
            foreach (var entry in table.Members)
            {
                if (ReferenceEquals(member, entry))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Gets whether this type can be created by a parameterless factory.</summary>
    public abstract bool CanCreate { get; }

    /// <summary>Creates an instance through its registered ordinary constructor.</summary>
    /// <returns>The new instance.</returns>
    public abstract object CreateInstance();
}

/// <summary>A design table with a typed factory.</summary>
/// <typeparam name="TOwner">The described type.</typeparam>
public sealed class DesignTable<TOwner> : DesignTable where TOwner : class
{
    private readonly Func<TOwner>? _factory;

    internal DesignTable(DesignTable? baseTable, Func<TOwner>? factory, DesignMember[] members,
        (DesignMember Member, Func<object?, bool> Predicate)[] initializationPriorities)
        : base(baseTable, Array.AsReadOnly(members), initializationPriorities) => _factory = factory;

    /// <inheritdoc/>
    public override bool CanCreate => _factory is not null;

    /// <summary>Creates the described control or model.</summary>
    /// <returns>The new instance.</returns>
    public TOwner Create() => _factory is { } factory
        ? factory()
        : throw new InvalidOperationException("This type has no design factory.");

    /// <inheritdoc/>
    public override object CreateInstance() => Create();

    /// <summary>Gets the typed event entry declared on this table.</summary>
    /// <typeparam name="TArgs">The event argument type.</typeparam>
    /// <param name="name">The declared event name.</param>
    /// <returns>The event entry.</returns>
    public DesignEvent<TOwner, TArgs> Event<TArgs>(string name) => ReadEvent<DesignEvent<TOwner, TArgs>>(name);

    /// <summary>Gets the typed synchronous paint event declaration.</summary>
    public DesignPaintEvent<TOwner> PaintEvent(string name) => ReadEvent<DesignPaintEvent<TOwner>>(name);

    private TEntry ReadEvent<TEntry>(string name) where TEntry : DesignMember, IDesignEvent
    {
        foreach (var member in Members)
        {
            if (member.Name == name && member is TEntry entry)
            {
                return entry;
            }
        }

        throw new ArgumentException("The table has no event with that name and argument type.", nameof(name));
    }
}

/// <summary>One declared member of an immutable design table.</summary>
public abstract class DesignMember
{
    private protected DesignMember(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>Gets the member name used in ordinary application code.</summary>
    public string Name { get; }

    // Opted-in owners advance once per change of the exact declaration, including Reset.
    internal Func<object, long>? EditRevision { get; init; }
}
