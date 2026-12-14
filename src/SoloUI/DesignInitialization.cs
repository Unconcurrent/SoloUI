namespace SoloUI;

/// <summary>Records the plain objects, declarations and named bindings created by a generated partial.</summary>
public sealed class DesignInitialization : IDisposable
{
    private readonly Window _window;
    private readonly string _sourcePath;
    private readonly List<DesignObject> _objects = [];
    private readonly List<DesignBinding> _bindings = [];
    private readonly List<IDisposable> _resources = [];
    private HashSet<object>? _explicitNullImageSources;
    private bool _ended;

    internal DesignInitialization(Window window, string sourcePath)
    {
        _window = window;
        _sourcePath = sourcePath;
        _objects.Add(new DesignObject("this", window, window.Design));
    }

    /// <summary>Creates an ordinary control or model through its registered factory.</summary>
    /// <typeparam name="T">The described object type.</typeparam>
    /// <param name="name">The generated name for this instance.</param>
    /// <param name="table">The type's immutable design table.</param>
    /// <returns>The actual new object.</returns>
    public T Create<T>(string name, DesignTable<T> table) where T : class
    {
        VerifyActive();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(table);
        foreach (var item in _objects)
        {
            if (item.Name == name)
            {
                throw new ArgumentException("The generated name is already in use.", nameof(name));
            }
        }

        var result = table.Create();
        _objects.Add(new DesignObject(name, result, table));
        return result;
    }

    /// <summary>Transfers a newly created disposable asset to the window's authored resource lifetime.</summary>
    /// <typeparam name="T">The asset type.</typeparam>
    /// <param name="resource">The created asset, used by identity.</param>
    /// <returns>The same instance for ordinary assignment to borrowing properties.</returns>
    public T OwnResource<T>(T resource) where T : class, IDisposable
    {
        VerifyActive();
        ArgumentNullException.ThrowIfNull(resource);
        _window.OwnDesignResource(resource);
        _resources.Add(resource);
        return resource;
    }

    /// <summary>Subscribes a named handler through the real event and records this binding.</summary>
    /// <typeparam name="T">The event's owning type.</typeparam>
    /// <typeparam name="TArgs">The event argument type.</typeparam>
    /// <param name="owner">The object created by the generated partial.</param>
    /// <param name="entry">The typed public event metadata.</param>
    /// <param name="handler">The actual named handler.</param>
    /// <param name="methodName">The name to write in regenerated code.</param>
    public void Bind<T, TArgs>(T owner, DesignEvent<T, TArgs> entry, UIHandler<TArgs> handler, string methodName) where T : class
    {
        VerifyBinding(owner, entry, handler, methodName);
        // The forwarding subscription has a distinct identity even when handwritten code adds the same named handler.
        UIHandler<TArgs> subscription = (sender, args) => handler(sender, args);
        entry.Add(owner, subscription);
        _bindings.Add(new DesignBinding(owner, entry, methodName, () => entry.Remove(owner, subscription)));
    }

    /// <summary>Subscribes and records a named synchronous paint handler.</summary>
    public void Bind<T>(T owner, DesignPaintEvent<T> entry, UIPaintHandler handler, string methodName) where T : class
    {
        VerifyBinding(owner, entry, handler, methodName);
        // The forwarding subscription has a distinct identity even when handwritten code adds the same named handler.
        UIPaintHandler subscription = (object sender, in PaintContext context) => handler(sender, in context);
        entry.Add(owner, subscription);
        _bindings.Add(new DesignBinding(owner, entry, methodName, () => entry.Remove(owner, subscription)));
    }

    private void VerifyBinding(object owner, DesignMember entry, Delegate handler, string methodName)
    {
        VerifyActive();
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentException.ThrowIfNullOrWhiteSpace(methodName);
        if (!handler.HasSingleTarget)
        {
            throw new ArgumentException("A generated binding takes one named handler.", nameof(handler));
        }

        var found = false;
        foreach (var item in _objects)
        {
            if (ReferenceEquals(item.Instance, owner))
            {
                found = item.Table.Contains(entry);
                break;
            }
        }

        if (!found)
        {
            throw new ArgumentException("Bind an event declared on the generated instance.", nameof(owner));
        }
    }

    /// <summary>Appends an object through the registered ordered content adapter.</summary>
    public void AppendContent(object owner, string memberName, object child)
    {
        if (ContentEntry(owner, memberName) is not IDesignItems items)
        {
            throw new ArgumentException("The member is not ordered content.", nameof(memberName));
        }
        items.Insert(owner, items.Count(owner), child);
    }

    /// <summary>Sets a slot or reference through the registered content adapter.</summary>
    public void SetContent(object owner, string memberName, object? value)
    {
        var entry = ContentEntry(owner, memberName);
        if (value is not null || entry.Read(owner) is not null) { entry.Assign(owner, value); }
        if (ReferenceEquals(entry, Controls.Image.SourceDesignMember))
        {
            if (value is null) { (_explicitNullImageSources ??= new(ReferenceEqualityComparer.Instance)).Add(owner); }
            else { _explicitNullImageSources?.Remove(owner); }
        }
    }

    private IDesignContent ContentEntry(object owner, string memberName)
    {
        VerifyActive();
        var item = _objects.Find(candidate => ReferenceEquals(candidate.Instance, owner));
        for (var table = item?.Table; table is not null; table = table.BaseTable)
        {
            foreach (var member in table.Members)
            {
                if (member.Name == memberName && member is IDesignContent content) { return content; }
            }
        }
        throw new ArgumentException("The generated instance has no content member with that name.", nameof(memberName));
    }

    /// <summary>Captures the declarations and bindings after successful initialization.</summary>
    public void Complete()
    {
        VerifyActive();
        var declarations = new List<DesignDeclaration>();
        var content = new List<DesignContentRelation>();
        foreach (var item in _objects)
        {
            for (DesignTable? table = item.Table; table is not null; table = table.BaseTable)
            {
                foreach (var member in table.Members)
                {
                    if (member is IDesignValue valueMember && valueMember.TryReadDeclared(item.Instance, out var declared))
                    {
                        declarations.Add(new DesignDeclaration(item.Instance, member, declared));
                    }
                    else if (member is IDesignContent relation)
                    {
                        var value = relation.Read(item.Instance);
                        if (relation.Kind == DesignContentKind.Collection && value is System.Collections.IEnumerable collection)
                        {
                            var children = new List<object>();
                            foreach (var child in collection)
                            {
                                if (child is not null)
                                {
                                    children.Add(child);
                                }
                            }

                            value = Array.AsReadOnly(children.ToArray());
                        }

                        if (value is null && ReferenceEquals(member, Controls.Image.SourceDesignMember) &&
                            _explicitNullImageSources?.Contains(item.Instance) != true) { continue; }
                        content.Add(new DesignContentRelation(item.Instance, member, value));
                    }
                }
            }
        }

        var definition = new DesignDefinition(_sourcePath, [.. _objects], [.. declarations], [.. content], [.. _bindings], [.. _resources]);
        _ended = true;
        _window.EndDesignInitialization(this, definition);
    }

    /// <summary>Abandons the incomplete definition and releases its detached controls.</summary>
    public void Abandon()
    {
        if (_ended) { return; }
        _window.VerifyOwnerThread();
        _ended = true;
        _window.EndDesignInitialization(this, null);
        var failures = default(CleanupFailures);
        for (int index = _bindings.Count - 1; index >= 0; index--)
        {
            failures.Capture(_bindings[index], static binding => binding.Remove());
        }
        for (int index = _objects.Count - 1; index > 0; index--)
        {
            if (_objects[index].Instance is Control { Parent: null } control &&
                (control.Window is null || control is Window { Host: null }))
            {
                failures.Capture(control, static child => child.Dispose());
            }
        }
        failures.ThrowIfAny();
    }

    /// <summary>Captures the definition for existing generated initialization scopes.</summary>
    public void Dispose()
    {
        if (!_ended) { Complete(); }
    }

    private void VerifyActive()
    {
        ObjectDisposedException.ThrowIf(_ended, this);
        _window.VerifyPartOwnerAccess();
    }
}

/// <summary>An object created by the generated partial.</summary>
/// <param name="Name">Its generated name.</param>
/// <param name="Instance">The live object.</param>
/// <param name="Table">The metadata for the live object.</param>
public sealed record DesignObject(string Name, object Instance, DesignTable Table);

/// <summary>An explicit initial value captured from the generated partial.</summary>
/// <param name="Instance">The owning object.</param>
/// <param name="Member">The member's metadata.</param>
/// <param name="Value">The explicit value, even when it equals the default.</param>
public sealed record DesignDeclaration(object Instance, DesignMember Member, object? Value);

/// <summary>An initial relationship from one object to a slot, ordered collection or reference.</summary>
/// <param name="Instance">The owning object.</param>
/// <param name="Member">The member's metadata.</param>
/// <param name="Value">The original reference or an immutable ordered list of references.</param>
public sealed record DesignContentRelation(object Instance, DesignMember Member, object? Value);

/// <summary>A named event binding created by the generated partial.</summary>
/// <param name="Instance">The event owner.</param>
/// <param name="Event">The typed event entry.</param>
/// <param name="MethodName">The user partial's handler name.</param>
/// <param name="Remove">Removes that exact subscription from the existing event.</param>
public sealed record DesignBinding(object Instance, DesignMember Event, string MethodName, Action Remove);

/// <summary>The original declarations recorded by a generated partial, separate from current runtime state.</summary>
public sealed class DesignDefinition
{
    internal DesignDefinition(string sourcePath, DesignObject[] objects, DesignDeclaration[] declarations,
        DesignContentRelation[] content, DesignBinding[] bindings, IDisposable[] resources)
    {
        SourcePath = sourcePath;
        Objects = Array.AsReadOnly(objects);
        Declarations = Array.AsReadOnly(declarations);
        Content = Array.AsReadOnly(content);
        Bindings = Array.AsReadOnly(bindings);
        Resources = Array.AsReadOnly(resources);
    }

    /// <summary>Gets the path of the generated partial.</summary>
    public string SourcePath { get; }

    /// <summary>Gets the objects created by the partial.</summary>
    public IReadOnlyList<DesignObject> Objects { get; }

    /// <summary>Gets the initial declarations captured after initialization.</summary>
    public IReadOnlyList<DesignDeclaration> Declarations { get; }

    /// <summary>Gets the initial content and reference relationships.</summary>
    public IReadOnlyList<DesignContentRelation> Content { get; }

    /// <summary>Gets the bindings that belong to the generated partial.</summary>
    public IReadOnlyList<DesignBinding> Bindings { get; }

    /// <summary>Gets the designer-created assets owned by this window.</summary>
    public IReadOnlyList<IDisposable> Resources { get; }
}
