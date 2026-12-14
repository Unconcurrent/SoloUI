namespace SoloUI.Designer;

// The startup records are the authoring state. A runtime setter changing another control does not edit these records.
internal sealed class DesignDocument(DesignDefinition definition)
{
    private readonly Dictionary<object, DesignObject> _objects =
        definition.Objects.ToDictionary(record => record.Instance, ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _excluded = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, DesignContentRelation> _ownedParents = ReadOwnedParents(definition.Content);
    private int _objectCounter;

    internal string? LastOutput { get; set; }
    internal bool PendingOutput { get; set; }
    internal string SourcePath => definition.SourcePath;
    internal IEnumerable<DesignObject> Objects => _objects.Values.Where(record => !_excluded.Contains(record.Instance));
    internal List<DesignContentRelation> Content { get; } = [.. definition.Content];
    internal List<DesignBinding> Bindings { get; } = [.. definition.Bindings];
    internal IReadOnlyList<IDisposable> Resources => definition.Resources;
    internal List<DesignDeclaration> Declarations { get; } = [.. definition.Declarations];

    internal DesignObject? Find(object instance) => _objects.GetValueOrDefault(instance);

    internal bool IsIncluded(object instance) => _objects.ContainsKey(instance) && !_excluded.Contains(instance);

    internal object? AuthoredParent(object instance) => _ownedParents.GetValueOrDefault(instance)?.Instance;

    internal void Include(IEnumerable<object> values, bool include)
    {
        foreach (var value in values)
        {
            if (include) { _excluded.Remove(value); }
            else { _excluded.Add(value); }
        }
    }

    internal void Add(object instance, DesignTable table)
    {
        string name;
        do { name = "component" + (++_objectCounter).ToString(System.Globalization.CultureInfo.InvariantCulture); }
        while (_objects.Values.Any(value => value.Name == name));
        _objects.Add(instance, new DesignObject(name, instance, table));
    }

    internal DesignContentRelation? Relationship(object owner, DesignMember member) =>
        Content.FirstOrDefault(record => record.Instance == owner && record.Member == member);

    internal void RecordContent(object owner, DesignMember member, object? value) =>
        RestoreContent(owner, member, new(owner, member, value));

    internal void RestoreContent(object owner, DesignMember member, DesignContentRelation? relation)
    {
        int previous = Content.FindIndex(record => record.Instance == owner && record.Member == member);
        if (previous >= 0) { IndexOwnedParent(_ownedParents, Content[previous], remove: true); }
        if (relation is not null) { IndexOwnedParent(_ownedParents, relation, remove: false); }
        if (relation is null)
        {
            if (previous >= 0) { Content.RemoveAt(previous); }
        }
        else if (previous < 0) { Content.Add(relation); }
        else { Content[previous] = relation; }
    }

    private static Dictionary<object, DesignContentRelation> ReadOwnedParents(IEnumerable<DesignContentRelation> content)
    {
        var parents = new Dictionary<object, DesignContentRelation>(ReferenceEqualityComparer.Instance);
        foreach (var relation in content) { IndexOwnedParent(parents, relation, remove: false); }
        return parents;
    }

    private static void IndexOwnedParent(Dictionary<object, DesignContentRelation> parents, DesignContentRelation relation, bool remove)
    {
        if (relation.Member is IDesignItems && relation.Value is IEnumerable<object> children)
        {
            foreach (var child in children) { Index(child); }
        }
        else if (relation.Member is IDesignContent { Kind: DesignContentKind.Slot } && relation.Value is { } child)
        {
            Index(child);
        }

        void Index(object item)
        {
            if (!remove) { parents[item] = relation; }
            else if (ReferenceEquals(parents.GetValueOrDefault(item), relation)) { parents.Remove(item); }
        }
    }

    internal DesignDeclaration? Declaration(object instance, DesignMember member) =>
        Declarations.FirstOrDefault(entry => entry.Instance == instance && entry.Member == member);

    internal void Record(object instance, DesignMember member, IDesignValue entry)
    {
        var declaration = entry.TryReadDeclared(instance, out object? value) ? new DesignDeclaration(instance, member, value) : null;
        Restore(instance, member, declaration);
    }

    internal void Restore(object instance, DesignMember member, DesignDeclaration? value)
    {
        var at = Declarations.FindIndex(declaration => declaration.Instance == instance && declaration.Member == member);
        if (value is null)
        {
            if (at >= 0) { Declarations.RemoveAt(at); }
        }
        else if (at < 0) { Declarations.Add(value); }
        else { Declarations[at] = value; }
    }
}
