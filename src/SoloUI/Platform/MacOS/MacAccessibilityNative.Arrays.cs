using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static unsafe partial class MacAccessibilityNative
{
    private static int Count(MacAccessibleNode node, ControlDescription description, string name) => name switch
    {
        "AXChildren" => node.ChildCount(description),
        "AXRows" when description.Role is ControlRole.Table or ControlRole.Tree => description.Records?.Count ?? -1,
        "AXColumns" when description.Records is IControlTable table => table.ColumnCount,
        "AXDisclosedRows" when node.Disclosure is { } disclosure => disclosure.ChildCount,
        _ => -1,
    };

    private static nint Children(MacAccessibleNode node, nuint start, nuint maximum, string name = "AXChildren")
    {
        var expected = MacAccessibleNode.RelationshipRevision(node.Control);
        var description = node.Describe();
        int total = Count(node, description, name);
        if (total < 0) { return 0; }
        nuint count = start >= (nuint)total ? 0 : Math.Min(maximum, (nuint)total - start);
        if (count > 256) { return 0; }
        nint array = Get(Class("NSMutableArray"), Selector("array"));
        for (nuint i = 0; i < count; i++)
        {
            if (expected != MacAccessibleNode.RelationshipRevision(node.Control)) { return 0; }
            int index = checked((int)(start + i));
            var child = name switch
            {
                "AXColumns" when description.Records is IControlTable table => node.Server.Node(node.Control, null, table.ColumnAt(index)),
                "AXDisclosedRows" => node.Server.Node(node.Control,
                    ((IControlOutline)node.Control).DisclosedKey(node.RowKey, index)),
                "AXRows" when description.Records is { } records => node.Server.Node(node.Control, records.GetKey(index)),
                _ => node.Child(index, description),
            };
            if (child is null) { return 0; }
            Send(array, Selector("addObject:"), child.Handle);
        }
        return expected == MacAccessibleNode.RelationshipRevision(node.Control) ? array : 0;
    }

    private static nint Selected(MacAccessibleNode node)
    {
        nint array = Get(Class("NSMutableArray"), Selector("array"));
        var owner = node.Control as IControlRecordSelection;
        var expected = owner?.Revision;
        if (!node.IsControl || node.IsRetired || node.Describe().Records is not { } records) { return array; }
        int count = records.SelectedCount;
        if ((uint)count > 20 || owner?.Revision != expected) { return 0; }
        Span<long> keys = stackalloc long[20];
        if (records.ReadSelectedKeys(keys[..count]) != count || owner?.Revision != expected) { return 0; }
        for (int i = 0; i < count; i++)
        {
            var row = node.Server.Node(node.Control, keys[i]);
            if (node.IsRetired || owner?.Revision != expected) { return 0; }
            Send(array, Selector("addObject:"), row.Handle);
        }
        return array;
    }

    [UnmanagedCallersOnly]
    private static nuint ArrayCount(nint self, nint command, nint attribute) => Query(self, (self, attribute), static (node, call) =>
    {
        string name = MacServices.ReadString(call.attribute);
        if (call.self == node.Server.Surface.View)
        { return name == "AXChildren" ? (nuint)Get(ViewChildren(node), Selector("count")) : 0; }
        var description = node.Describe();
        return name switch
        {
            "AXChildren" or "AXRows" or "AXColumns" or "AXDisclosedRows" => (nuint)Math.Max(0, Count(node, description, name)),
            "AXSelectedChildren" or "AXSelectedRows" => !node.IsControl ? 0 : (nuint)(description.Records?.SelectedCount ?? 0),
            _ => 0,
        };
    }, (nuint)0);

    [UnmanagedCallersOnly]
    private static nint ArrayValues(nint self, nint command, nint attribute, nuint index, nuint maximum) =>
        Query(self, (self, attribute, index, maximum), static (node, call) =>
        {
            string name = MacServices.ReadString(call.attribute);
            if (name == "AXChildren" && call.self != node.Server.Surface.View) { return Children(node, call.index, call.maximum); }
            if (name is "AXRows" or "AXColumns" or "AXDisclosedRows")
            { return Children(node, call.index, call.maximum, name); }
            nint all = name == "AXChildren" ? ViewChildren(node) : name is "AXSelectedChildren" or "AXSelectedRows" ? Selected(node) : 0;
            if (all == 0) { return 0; }
            nuint total = (nuint)Get(all, Selector("count"));
            nuint count = call.index >= total ? 0 : Math.Min(call.maximum, total - call.index);
            nint result = Get(Class("NSMutableArray"), Selector("array"));
            for (nuint i = 0; i < count; i++)
            { Send(result, Selector("addObject:"), Get(all, Selector("objectAtIndex:"), call.index + i)); }
            return result;
        }, (nint)0);

    [UnmanagedCallersOnly]
    private static nuint IndexOf(nint self, nint command, nint child) => Query(self, (self, child), static (node, call) =>
    {
        if (call.self == node.Server.Surface.View)
        { return (nuint)Get(ViewChildren(node), Selector("indexOfObjectIdenticalTo:"), call.child); }
        return _nodes.TryGetValue(call.child, out var target) && target.TryDescribe(out _) ? node.IndexOf(target) : nuint.MaxValue >> 1;
    }, nuint.MaxValue >> 1);
}
