using System.Drawing;

namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxAccessibility
{
    private delegate bool WriteEvent(ref DbusWriter writer);

    private void Event(string path, string member, string detail, int first, int second,
        ReadOnlySpan<byte> type, WriteEvent write)
    {
        if (!_registered || _consumers.Count == 0) { return; }
        using var signal = DbusMessage.CreateSignal(path, "org.a11y.atspi.Event.Object", member);
        if (signal is null) { return; }
        var writer = signal.Append();
        if (!writer.String(detail) || !writer.Int32(first) || !writer.Int32(second) || !writer.Open('v', type, out var value))
        { return; }
        try
        {
            if (write(ref value) && writer.Close(ref value) && AtSpiWire.Empty(ref writer, "{sv}\0"u8)) { _ = Send(signal); }
        }
        finally { if (value.IsOpen) { writer.Abandon(ref value); } }
    }

    private void EmptyEvent(AtSpiNode node, string member, string detail = "", int first = 0) =>
        Event(node.Path, member, detail, first, 0, "i\0"u8, (ref DbusWriter writer) => writer.Int32(0));

    internal void StateChanged(AtSpiNode node, string state, bool enabled) =>
        Event(node.Path, "StateChanged", state, enabled ? 1 : 0, 0, "i\0"u8, (ref DbusWriter writer) => writer.Int32(0));

    internal void NameChanged(AtSpiNode node, string value) =>
        Event(node.Path, "PropertyChange", "accessible-name", 0, 0, "s\0"u8,
            (ref DbusWriter writer) => writer.String(AtSpiWire.Clean(value)));

    internal void ValueChanged(AtSpiNode node, ControlDescription description)
    {
        if (description.Range is { } range)
        {
            Event(node.Path, "PropertyChange", "accessible-value", 0, 0, "d\0"u8,
                (ref DbusWriter writer) => writer.Double(range.Value));
        }
        else
        {
            Event(node.Path, "PropertyChange", "accessible-value", 0, 0, "s\0"u8,
                (ref DbusWriter writer) => writer.String(AtSpiWire.Clean(description.Value ?? string.Empty)));
        }
    }

    internal void RoleChanged(AtSpiNode node, ControlDescription description) =>
        Event(node.Path, "PropertyChange", "accessible-role", 0, 0, "i\0"u8,
            (ref DbusWriter writer) => writer.Int32((int)AtSpiWire.Role(description).Id));

    internal void BoundsChanged(AtSpiNode node, Rectangle bounds) =>
        Event(node.Path, "BoundsChanged", string.Empty, 0, 0, "(iiii)\0"u8,
            (ref DbusWriter writer) => AtSpiWire.Rectangle(ref writer, bounds));

    private void ChildChanged(AtSpiNode parent, AtSpiNode child, string operation, int index)
    {
        Event(parent.Path, "ChildrenChanged", operation, index, 0, "(so)\0"u8,
            (ref DbusWriter writer) => AtSpiWire.Reference(ref writer, BusName, child.Path));
        child.RememberParent(operation == "add" ? parent.Path : null, index);
    }

    private void RootChildChanged(AtSpiNode child, string operation, int index) =>
        Event(RootPath, "ChildrenChanged", operation, index, 0, "(so)\0"u8,
            (ref DbusWriter writer) => AtSpiWire.Reference(ref writer, BusName, child.Path));

    internal void SelectionChanged(AtSpiNode container) => EmptyEvent(container, "SelectionChanged");

    internal void VisibleDataChanged(AtSpiNode node) => EmptyEvent(node, "VisibleDataChanged");

    internal void SelectedRecordChanged(AtSpiNode node, bool selected)
    {
        ExportToConsumers(node);
        StateChanged(node, "selected", selected);
    }

    internal void StructureChanged(AtSpiNode parent)
    {
        // Previous native snapshots supply the removed identities. The actual control tree supplies current children.
        // Both sets are bounded by exported references/direct controls; indexed sources are never materialized.
        var known = _nodes.Values.Where(child => child.PreviousParent == parent.Path).ToArray();
        foreach (var child in known) { ChildChanged(parent, child, "remove", child.PreviousIndex); }
        int count = parent.PhysicalChildCount();
        if (count <= AtSpiWire.ChildrenLimit)
        {
            for (int i = 0; i < count; i++)
            {
                if (parent.Child(i) is not { } child) { continue; }
                ExportToConsumers(child);
                ChildChanged(parent, child, "add", i);
            }
        }
        foreach (var child in known)
        {
            if (child.Key is null) { continue; }
            try { ChildChanged(parent, child, "add", child.IndexInParent()); }
            catch (ObjectDisposedException) { Retire(child); }
        }
        EmptyEvent(parent, "ModelChanged");
    }

    internal void ExportToConsumers(AtSpiNode node)
    {
        // Indexed event paths can be resolved from the existing source when requested. Events do not retain unqueried rows.
        if (node.Key.HasValue && node.Consumers == 0) { return; }
        _nodes.TryAdd(node.Path, node);
        foreach (var consumer in _consumers.Values)
        {
            if (consumer.Nodes.Add(node) && node.Consumers++ == 0) { node.Remember(); }
        }
    }
}
