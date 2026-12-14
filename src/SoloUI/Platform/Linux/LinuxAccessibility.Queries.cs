namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxAccessibility
{
    private static bool Component(string? method, AtSpiNode node, ref DbusReader reader, ref DbusWriter writer)
    {
        if (method is "GetExtents" or "GetPosition")
        {
            if (!reader.TryUInt32(out uint coordinates)) { return false; }
            var bounds = node.Bounds(coordinates);
            return method == "GetExtents" ? AtSpiWire.Rectangle(ref writer, bounds) : writer.Int32(bounds.X) && writer.Int32(bounds.Y);
        }
        if (method == "Contains")
        {
            return reader.TryInt32(out int x) && reader.TryInt32(out int y) && reader.TryUInt32(out uint coordinates) &&
                writer.Boolean(node.Bounds(coordinates).Contains(x, y));
        }
        return method switch
        {
            "GetSize" => writer.Int32(node.Bounds(1).Width) && writer.Int32(node.Bounds(1).Height),
            "GetLayer" => writer.UInt32(node.IsWindow ? 7u : 3u),
            _ => false,
        };
    }

    private static bool ActionQuery(string? method, ControlDescription description, ref DbusReader reader, ref DbusWriter writer)
    {
        if (method == "GetActions")
        {
            if (!writer.Open('a', "(sss)\0"u8, out var actions)) { return false; }
            try
            {
                int count = AtSpiWire.ActionCount(description.Actions);
                for (int i = 0; i < count; i++)
                {
                    if (!actions.Open('r', [], out var entry)) { return false; }
                    try
                    {
                        string name = AtSpiWire.ActionAt(description.Actions, i).Name;
                        if (!entry.String(name) || !entry.String(name) || !entry.String(string.Empty) || !actions.Close(ref entry))
                        { return false; }
                    }
                    finally { if (entry.IsOpen) { actions.Abandon(ref entry); } }
                }
                return writer.Close(ref actions);
            }
            finally { if (actions.IsOpen) { writer.Abandon(ref actions); } }
        }
        if (!reader.TryInt32(out int index)) { return false; }
        var action = AtSpiWire.ActionAt(description.Actions, index);
        if (action.Action == ControlAction.None) { return false; }
        return method switch
        {
            "GetName" or "GetLocalizedName" or "GetDescription" => writer.String(action.Name),
            "GetKeyBinding" => writer.String(string.Empty),
            _ => false,
        };
    }

    private bool SelectionQuery(string? method, AtSpiNode node, ref DbusReader reader, ref DbusWriter writer)
    {
        if (node.Describe().Records is null || !reader.TryInt32(out int index)) { return false; }
        return method switch
        {
            "GetSelectedChild" => Reference(ref writer, node.SelectedChild(index)),
            "IsChildSelected" => writer.Boolean(node.Child(index)?.Describe().State.HasFlag(ControlDescriptionState.Selected) == true),
            _ => false,
        };
    }

    private static bool TextQuery(string? method, ControlDescription description, ref DbusReader reader, ref DbusWriter writer)
    {
        string text = AtSpiText.Content(description);
        if (method == "GetText")
        {
            return reader.TryInt32(out int start) && reader.TryInt32(out int end) &&
                writer.String(AtSpiWire.Clean(AtSpiText.Slice(text, start, end)));
        }
        return method == "GetCharacterAtOffset" && reader.TryInt32(out int offset) && writer.Int32(AtSpiText.Character(text, offset));
    }
}
