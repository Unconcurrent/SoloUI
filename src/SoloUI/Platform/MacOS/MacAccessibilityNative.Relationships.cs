using System.Runtime.InteropServices;

namespace SoloUI.Platform.MacOS;

internal static unsafe partial class MacAccessibilityNative
{
    private static bool InstallRelationships(nint type, string boolean)
    {
        foreach (string name in new[] { "accessibilityColumns", "accessibilityDisclosedRows", "accessibilityDisclosedByRow" })
        { if (!Add(type, name, (nint)(delegate* unmanaged<nint, nint, nint>)&Property, "@@:")) { return false; } }
        foreach (string name in new[] { "accessibilityRowCount", "accessibilityColumnCount", "accessibilityDisclosureLevel" })
        { if (!Add(type, name, (nint)(delegate* unmanaged<nint, nint, nint>)&RelationshipNumber, "q@:")) { return false; } }
        foreach (string name in new[] { "accessibilityRowIndexRange", "accessibilityColumnIndexRange" })
        { if (!Add(type, name, (nint)(delegate* unmanaged<nint, nint, MacRange>)&CellRange, "{_NSRange=QQ}@:")) { return false; } }
        return Add(type, "isAccessibilityDisclosed", (nint)(delegate* unmanaged<nint, nint, byte>)&BooleanProperty, boolean + "@:")
            && Add(type, "setAccessibilityDisclosed:", (nint)(delegate* unmanaged<nint, nint, byte, void>)&SetBoolean, "v@:" + boolean)
            && Add(type, "accessibilityCellForColumn:row:",
                (nint)(delegate* unmanaged<nint, nint, nint, nint, nint>)&CellForColumn, "@@:qq");
    }

    [UnmanagedCallersOnly]
    private static nint RelationshipNumber(nint self, nint command) => Query(self, command, static (node, selector) =>
    {
        var description = node.Describe();
        return (nint)(_names[selector] switch
        {
            "accessibilityColumnCount" when description.Records is IControlTable table => table.ColumnCount,
            "accessibilityRowCount" when description.Records is IControlTable or IControlOutline => description.Records.Count,
            "accessibilityDisclosureLevel" => node.Disclosure?.Level ?? -1,
            _ => -1,
        });
    }, (nint)(-1));

    [UnmanagedCallersOnly]
    private static MacRange CellRange(nint self, nint command) => Query(self, command, static (node, selector) =>
    {
        if (!node.IsCell || node.Table is not { } table) { return MacTextInput.NotFound; }
        var expected = MacAccessibleNode.RelationshipRevision(node.Control);
        int index = _names[selector] == "accessibilityRowIndexRange" ? table.IndexOfKey(node.RowKey)
            : table.IndexOfColumn(node.ColumnToken);
        return index >= 0 && expected == MacAccessibleNode.RelationshipRevision(node.Control)
            ? new MacRange((nuint)index, 1) : MacTextInput.NotFound;
    }, MacTextInput.NotFound);

    [UnmanagedCallersOnly]
    private static nint CellForColumn(nint self, nint command, nint column, nint row) => Query(self, (column, row),
        static (node, call) =>
        {
            if (!node.IsControl || node.Table is not { } table) { return 0; }
            var expected = MacAccessibleNode.RelationshipRevision(node.Control);
            if ((nuint)call.column >= (nuint)table.ColumnCount || (nuint)call.row >= (nuint)table.Count ||
                expected != MacAccessibleNode.RelationshipRevision(node.Control)) { return 0; }
            var token = table.ColumnAt((int)call.column);
            long key = table.GetKey((int)call.row);
            if (expected != MacAccessibleNode.RelationshipRevision(node.Control)) { return 0; }
            var cell = node.Server.Node(node.Control, key, token);
            return expected == MacAccessibleNode.RelationshipRevision(node.Control) ? cell.Handle : 0;
        }, (nint)0);
}
