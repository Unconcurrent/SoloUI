namespace SoloUI.Platform.Linux;

internal sealed partial class AtSpiNode
{
    internal AtSpiNode? Parent()
    {
        _ = Describe();
        return IsWindow ? null : server.Node(surface, Key.HasValue ? control : control.Parent ?? host.Root.Root);
    }

    internal int ChildCount()
    {
        var description = Describe();
        long count = Key.HasValue ? 0 : (long)PhysicalChildCount() + (description.Records?.Count ?? 0);
        return count <= int.MaxValue ? (int)count
            : throw new NotSupportedException("The combined child count exceeds the native signed index range.");
    }

    internal int PhysicalChildCount()
    {
        int count = 0;
        // These are already instantiated direct controls, never the indexed record source.
        foreach (var child in control.Children) { if (child.Describe().Role != ControlRole.Decorative) { count++; } }
        return count;
    }

    internal AtSpiNode? Child(int index)
    {
        var description = Describe();
        if (index < 0 || Key.HasValue) { return null; }
        foreach (var child in control.Children)
        {
            if (child.Describe().Role == ControlRole.Decorative) { continue; }
            if (index-- == 0) { return server.Node(surface, child); }
        }
        return description.Records is { } records && index < records.Count
            ? server.Node(surface, control, records.GetKey(index)) : null;
    }

    internal AtSpiNode? Record(long key) => control.Describe().Records is { } records && records.IndexOfKey(key) >= 0
        ? server.Node(surface, control, key) : null;

    internal int IndexInParent()
    {
        _ = Describe();
        if (IsWindow) { return server.WindowIndex(surface); }
        if (Key is { } key && control.Describe().Records is { } records)
        {
            long recordIndex = (long)PhysicalChildCount() + records.IndexOfKey(key);
            return recordIndex <= int.MaxValue ? (int)recordIndex
                : throw new NotSupportedException("The record exceeds the native signed index range.");
        }
        if (control.Parent is not { } parent) { return -1; }
        int index = 0;
        foreach (var child in parent.Children)
        {
            if (child.Describe().Role == ControlRole.Decorative) { continue; }
            if (child == control) { return index; }
            index++;
        }
        return -1;
    }

    internal AtSpiNode? SelectedChild(int selectedIndex)
    {
        if (selectedIndex < 0 || Describe().Records is not { } records || selectedIndex >= records.SelectedCount)
        { return null; }
        // The shared contract has bounded selection reads. Refuse an unbounded selected-index materialization.
        if (selectedIndex >= AtSpiWire.SelectionLimit)
        { throw new NotSupportedException("Use indexed child state to inspect a selection larger than the bounded selection page."); }
        Span<long> keys = stackalloc long[AtSpiWire.SelectionLimit];
        int read = records.ReadSelectedKeys(keys[..(selectedIndex + 1)]);
        return read > selectedIndex ? server.Node(surface, control, keys[selectedIndex]) : null;
    }
}
