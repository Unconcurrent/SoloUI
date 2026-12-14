namespace SoloUI.Controls;

/// <summary>The item and optional cell captured for one item context menu opening.</summary>
/// <remarks>Retain this value for asynchronous commands. Resolve it again before acting on the view's current binding.</remarks>
public sealed class ItemContextMenuTarget
{
    internal ItemContextMenuTarget(ItemView view, ItemSource source, int index, long? key, TreeNode? node,
        ItemMenuCell? cell, WindowHost showing, int binding)
    {
        View = view;
        Source = source;
        Index = index;
        Key = key;
        Node = node;
        NodeMembership = node?.Membership ?? 0;
        Cell = cell;
        Showing = showing;
        Binding = binding;
        Attachment = view.Attachment;
        OrderVersion = source.OrderVersion;
    }

    /// <summary>Gets the view that supplied the item.</summary>
    public ItemView View { get; }

    /// <summary>Gets the item source bound when the menu was requested.</summary>
    public ItemSource Source { get; }

    /// <summary>Gets the item's index at the time of the request.</summary>
    public int Index { get; }

    /// <summary>Gets the stable data key for a keyed row, or null for a tree node or a positional row.</summary>
    public long? Key { get; }

    /// <summary>Gets the node when the menu was requested for a tree row.</summary>
    public TreeNode? Node { get; }

    /// <summary>Gets the column when the menu was requested for a table cell.</summary>
    public TableColumn? Column => Cell?.Column;

    /// <summary>Gets the column's binding position at the time of the request, for a table cell.</summary>
    public int? ColumnIndex => Cell?.Index;

    /// <summary>Gets the source-owned field when the invoked cell is bound to one.</summary>
    public TableField? Field => Cell?.Binding?.Field;

    /// <summary>Resolves the captured item and cell in their original live view binding.</summary>
    /// <param name="index">The current index, or null if the target is invalid or is a collapsed tree node.</param>
    /// <returns>True if the original item and any captured cell are still valid.</returns>
    public bool TryResolve(out int? index) => View.ResolveItemMenuTarget(this, out index);

    internal WindowHost Showing { get; }
    internal ItemMenuCell? Cell { get; }
    internal int Attachment { get; }
    internal int Binding { get; }
    internal int OrderVersion { get; }
    internal int NodeMembership { get; }

    internal object PopupIdentity
    {
        get
        {
            (int Index, long Version)? position = Key.HasValue || Node is not null ? null : (Index, OrderVersion);
            return (Source, Binding, Key, Node, NodeMembership, Cell, position);
        }
    }
}

internal readonly record struct ItemMenuCell(TableColumn Column, ColumnBinding? Binding, int Index, int Membership, int Structure);
