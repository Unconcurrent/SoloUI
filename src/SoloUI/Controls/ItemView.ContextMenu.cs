using System.Drawing;

namespace SoloUI.Controls;

public abstract partial class ItemView
{
    internal int SourceRevision { get; private set; }
    private Func<ItemContextMenuTarget, ContextMenu?>? _itemContextMenu;

    /// <summary>Gets or sets the resolver for item context menus, or null to use ordinary context menu routing.</summary>
    /// <remarks>
    /// The resolver runs once per eligible request. Its returned menu stays application-owned. Returning null keeps
    /// ordinary context menu routing. Use the menu's Opening event to prepare or veto presentation.
    /// </remarks>
    public Func<ItemContextMenuTarget, ContextMenu?>? ItemContextMenu
    {
        get => _itemContextMenu;
        set => Set(ref _itemContextMenu, value, Affects.None, ReferenceEqualityComparer.Instance);
    }

    internal ItemContextMenuTarget? CaptureItemMenuTarget(Control hit, PointF? point, out RectangleF anchor)
    {
        anchor = default;
        if (Source is not { } source || Surface?.Host is not { IsRetiring: false } host ||
            !TryGetItemMenuIdentity(hit, point, out int index, out long? key))
        {
            return null;
        }

        var table = this as TableView;
        var cell = table?.CaptureItemMenuCell(point);
        var node = this is TreeView tree ? tree.ContextMenuNode(index) : null;
        anchor = point is { } pointer ? new(pointer, SizeF.Empty) : ItemMenuKeyboardAnchor(index, cell);
        return new(this, source, index, node is null ? key : null, node, cell, host, SourceRevision);
    }

    internal RectangleF ItemMenuKeyboardAnchor(int? index, ItemMenuCell? cell)
    {
        var bounds = index is int row ? VisibleItemBounds(row) : RectangleF.Empty;
        if (this is TableView table && cell is { } activeCell) { bounds = table.ContextMenuCellBounds(bounds, activeCell); }
        return bounds.Width > 0 && bounds.Height > 0 ? bounds : new(0, 0, 0, LocalBounds.Height);
    }

    internal bool ResolveItemMenuTarget(ItemContextMenuTarget target, out int? index)
    {
        VerifyPartOwnerAccess();
        index = null;
        if (target.Binding != SourceRevision || target.Attachment != Attachment || Surface?.Host != target.Showing ||
            target.Showing.IsRetiring || IsDisposingOrDisposed || Source != target.Source)
        {
            return false;
        }

        if (target.Node is { } node)
        {
            if (node.Tree != this || node.Membership != target.NodeMembership) { return false; }
            if (((TreeView)this).IndexOf(node) is >= 0 and var visible) { index = visible; }
            return true;
        }

        var source = target.Source;
        int version = source.OrderVersion;
        int current = target.Key is long key ? source.GetOrderSnapshot()?.IndexOfKey(key) ?? -1
            : target.OrderVersion == version ? target.Index : -1;
        if (source.OrderVersion != version || target.Binding != SourceRevision || target.Attachment != Attachment ||
            (uint)current >= (uint)ItemCount ||
            target.Cell is { } cell && !((TableView)this).IsItemMenuCellCurrent(cell))
        {
            return false;
        }

        index = current;
        return true;
    }

    private protected int FindItemMenuKey(long key) => _order?.IndexOfKey(key) ?? -1;

    private protected virtual bool TryGetItemMenuIdentity(Control hit, PointF? point, out int index, out long? key)
    {
        index = point is { } position ? RowAt(position) : FocusedIndex;
        key = TryGetKey(index, out long stable) ? stable : null;
        return (uint)index < (uint)ItemCount;
    }

    private protected virtual RectangleF VisibleItemBounds(int index) => RectangleF.Intersect(RowBounds(index), RowArea);
}
