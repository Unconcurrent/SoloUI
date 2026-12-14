namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxAccessibility
{
    private bool CacheItems(ref DbusWriter writer)
    {
        // Bulk discovery has an explicit native page bound. Never enumerate an indexed record source.
        var nodes = new List<AtSpiNode>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < WindowCount; i++)
        {
            if (WindowAt(i) is { } window && seen.Add(window.Path)) { nodes.Add(window); }
        }
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes.Count > AtSpiWire.ChildrenLimit)
            { throw new NotSupportedException("Use indexed discovery for this large control tree."); }
            var node = nodes[i];
            int count = node.PhysicalChildCount();
            for (int child = 0; child < count; child++)
            {
                if (node.Child(child) is { } current && seen.Add(current.Path)) { nodes.Add(current); }
                if (nodes.Count > AtSpiWire.ChildrenLimit)
                { throw new NotSupportedException("Use indexed discovery for this large control tree."); }
            }
        }
        foreach (var known in _nodes.Values)
        {
            if (known.Key.HasValue && seen.Add(known.Path)) { nodes.Add(known); }
            if (nodes.Count > AtSpiWire.ChildrenLimit)
            { throw new NotSupportedException("Use indexed discovery instead of a large bulk cache request."); }
        }
        if (!writer.Open('a', "((so)(so)(so)iiassusau)\0"u8, out var array)) { return false; }
        try
        {
            if (!CacheItem(ref array, null)) { return false; }
            foreach (var node in nodes) { if (!CacheItem(ref array, node)) { return false; } }
            return writer.Close(ref array);
        }
        finally { if (array.IsOpen) { writer.Abandon(ref array); } }
    }

    private bool CacheItem(ref DbusWriter writer, AtSpiNode? node)
    {
        var description = node?.Describe() ?? RootDescription;
        if (!writer.Open('r', [], out var item)) { return false; }
        try
        {
            return (node is null ? AtSpiWire.Reference(ref item, BusName, RootPath) : Reference(ref item, node)) &&
                AtSpiWire.Reference(ref item, BusName, RootPath) && ParentReference(ref item, node) &&
                item.Int32(node?.IndexInParent() ?? -1) && item.Int32(node?.ChildCount() ?? WindowCount) &&
                AtSpiWire.Strings(ref item, AtSpiWire.Interfaces(description, node is null)) &&
                item.String(AtSpiWire.Clean(description.Name)) &&
                item.UInt32(node is null ? 75 : AtSpiWire.Role(description).Id) && item.String(string.Empty) &&
                AtSpiWire.States(ref item, AtSpiWire.State(description)) && writer.Close(ref item);
        }
        finally { if (item.IsOpen) { writer.Abandon(ref item); } }
    }

    private void RemoveCache(AtSpiNode node)
    {
        if (!_registered) { return; }
        using var message = DbusMessage.CreateSignal("/org/a11y/atspi/cache", AtSpiWire.Cache, "RemoveAccessible");
        if (message is null) { return; }
        var writer = message.Append();
        if (AtSpiWire.Reference(ref writer, BusName, node.Path)) { _ = Send(message); }
    }
}
