namespace SoloUI.Designer;

public sealed partial class DesignCatalog
{
    private readonly Dictionary<DesignMember, EventRegistration> _events = [];

    /// <summary>Registers the output type of an event on its authoritative typed design table.</summary>
    public void RegisterEvent<TOwner, TArgs>(DesignTable<TOwner> table, string name, string qualifiedArgumentType)
        where TOwner : class
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(qualifiedArgumentType);
        var entry = table.Event<TArgs>(name);
        _events.Add(entry, new(table, qualifiedArgumentType, (owner, methodName) =>
        {
            UIHandler<TArgs> placeholder = static (_, _) => default;
            entry.Add((TOwner)owner, placeholder);
            return new DesignBinding(owner, entry, methodName, () => entry.Remove((TOwner)owner, placeholder));
        }));
    }

    private void RegisterPaintEvent<TOwner>(DesignTable<TOwner> table, string name) where TOwner : class
    {
        var entry = table.PaintEvent(name);
        // The new stub has no live body until rebuild. Record the binding without installing a renderer.
        _events.Add(entry, new(table, "global::SoloUI.PaintContext",
            (owner, methodName) => new DesignBinding(owner, entry, methodName, static () => { }), BorrowsContext: true));
    }

    internal EventRegistration Event(DesignMember member) => _events.TryGetValue(member, out var entry)
        ? entry
        : throw new InvalidOperationException("Register the event's argument type before emitting its named binding.");

    internal sealed record EventRegistration(
        DesignTable DeclaringTable,
        string ArgumentType,
        Func<object, string, DesignBinding> AddPlaceholder,
        bool BorrowsContext = false);
}
