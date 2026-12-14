using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private (ToolboxDrag Receipt, ToolboxPress Press, PointF Point)? _semanticToolboxHover;

    private static bool CanDragToolboxEntry(DesignCatalog.ToolboxEntry entry) =>
        entry.IsControl || IsSemanticToolboxModel(entry);

    private bool IsSemanticToolboxEntry(DesignCatalog.ToolboxEntry entry) =>
        IsSemanticToolboxModel(entry) || UsesEmptySubmenuCard(entry) || UsesEmptyPopupCard(entry) || UsesStockBarPart(entry) ||
        UsesStockMenuTitle(entry);

    private static bool IsSemanticToolboxModel(DesignCatalog.ToolboxEntry entry) =>
        ReferenceEquals(entry.Table, TabPage.DesignInfo) ||
        ReferenceEquals(entry.Table, TableColumn.DesignInfo) || ReferenceEquals(entry.Table, TreeNode.DesignInfo) ||
        ReferenceEquals(entry.Table, ContextMenu.DesignInfo) || IsGridCellEntry(entry);

    private static bool IsToolboxModelMember(DesignCatalog.ToolboxEntry entry, DesignMember member)
    {
        if (ReferenceEquals(entry.Table, TableColumn.DesignInfo)) { return ReferenceEquals(member, _tableColumns); }
        return !ReferenceEquals(entry.Table, TreeNode.DesignInfo) || IsTreeCollectionMember(member);
    }

    private void ObserveSemanticToolboxDrag(ToolboxPress press, ToolboxDrag receipt, PointF? point)
    {
        if (press.PopupShowing is { } showing)
        {
            ObservePopupSubmenuDrag(press, showing, receipt, point);
            return;
        }
        if (point is { } position && IsToolboxPressLive(press))
        {
            _semanticToolboxHover = (receipt, press, position);
            RefreshSemanticToolboxCue();
        }
        else if (ReferenceEquals(_semanticToolboxHover?.Receipt, receipt))
        {
            // Leave permits a new destination. Delivery clears the cue before it commits the current one.
            if (receipt.AimedAt(_showing)) { press.GroupBox = null; }
            ClearSemanticToolboxCue();
        }
    }

    private void ClearSemanticToolboxCue()
    {
        SetToolboxImage(null);
        SetToolboxModel(null);
        _surface?.PresentToolboxTree(null);
        bool hadHover = _semanticToolboxHover.HasValue;
        if (_semanticToolboxHover is { } previous)
        {
            previous.Receipt.SetProjection(false);
            if (!previous.Receipt.IsDelivering) { DisposeRegisteredStack(ref previous.Press.RegisteredStack); }
        }
        _semanticToolboxHover = null;
        if (IsActive && hadHover) { _status.Text = string.Empty; }
    }

    private void RefreshSemanticToolboxCue()
    {
        if (_semanticToolboxHover is not { } hover)
        {
            if (_placementCard is not null && _surface is { } armed) { ReadArmedToolboxProjection(armed); }
            return;
        }
        if (!hover.Receipt.IsLive || !IsToolboxPressLive(hover.Press) || _surface is not { } surface)
        {
            ClearSemanticToolboxCue();
            return;
        }

        var hit = surface.HitTest(hover.Point);
        var target = hit is null ? null : ReadSemanticToolboxTarget(hover.Press.Card.Entry, hit, hover.Point);
        if (hit is not null)
        {
            hover.Press.GroupBox = ReadToolboxGroupBoxSite(hover.Press.Card.Entry, hit, hover.Point, hover.Press.GroupBox);
        }
        var image = hit is null ? null : ReadToolboxPlacementImage(hover.Press.Card, hit, hover.Point,
            hover.Press.Visual, useHotspot: true, hover.Press.GroupBox, ref hover.Press.RegisteredStack);
        if (hit is null) { DisposeRegisteredStack(ref hover.Press.RegisteredStack); }
        var model = ReadToolboxModel(hover.Press.Card, target);
        bool tree = PresentToolboxTree(hover.Press.Card, target);
        SetToolboxModel(model);
        SetToolboxImage(image);
        hover.Receipt.SetProjection(image.HasValue || model.HasValue || tree);
        var entry = hover.Press.Card.Entry;
        string hint = UsesStockMenuTitle(entry) ? DescribeMenuTitle(model.HasValue)
            : UsesStockBarPart(entry) ? DescribeBarPart(entry, model.HasValue)
            : hit is not null && UsesEmptyContextMenuCard(entry) ? DescribeContextMenuPlacement(hit, target)
            : image.HasValue && target is null ? $"Place {entry.DisplayName} here."
            : DescribeSemanticToolboxTarget(target);
        if (_status.Text != hint) { _status.Text = hint; }
    }

    private static string DescribeSemanticToolboxTarget(SemanticToolboxTarget? target)
    {
        if (target is not { } destination) { return "Choose a compatible authored destination."; }
        if (destination.Owner is TreeView or TreeNode && destination.TreeRows is null)
        {
            return DescribeToolboxTreeRefusal(destination);
        }
        if (destination.ColumnPlacement is { } column)
        {
            if (column.Anchor is null) { return "Append a column."; }
            string side = column.After ? "after" : "before";
            return string.IsNullOrEmpty(column.Anchor.Header) ? $"Insert {side} this column." : $"Insert {side} {column.Anchor.Header}.";
        }
        if (destination.Owner is TreeNode node) { return $"Add a child to {node.Text}."; }
        if (destination.TabPagePlacement is not null) { return "Append a page."; }
        if (destination.GridCellPlacement is { } cell) { return $"Place in row {cell.Row}, column {cell.Column}."; }
        if (ReferenceEquals(destination.Member, _submenuSlot)) { return "Assign an empty submenu."; }
        if (ReferenceEquals(destination.Member, _windowPopups)) { return "Add an empty popup definition."; }
        return ReferenceEquals(destination.Member, _treeRoots) ? "Add a root node." : "Assign a new ContextMenu.";
    }

    private SemanticToolboxTarget? ReadSemanticToolboxTarget(DesignCatalog.ToolboxEntry entry, Control hit, PointF point)
    {
        if (ReferenceEquals(entry.Table, TreeNode.DesignInfo)) { return FindToolboxNodeTarget(hit, point); }
        if (ReferenceEquals(entry.Table, TabPage.DesignInfo)) { return ReadToolboxTabTarget(hit); }
        if (IsGridCellEntry(entry)) { return ReadToolboxGridTarget(entry, hit, point); }
        if (ReferenceEquals(entry.Table, ContextMenu.DesignInfo)) { return ReadContextMenuPlacementTarget(entry, hit); }
        if (UsesEmptySubmenuCard(entry)) { return ReadToolboxSubmenuTarget(hit); }
        if (UsesEmptyPopupCard(entry)) { return ReadToolboxPopupTarget(hit, point); }
        if (UsesStockBarPart(entry)) { return ReadBarPartTarget(entry, hit); }
        if (UsesStockMenuTitle(entry)) { return ReadMenuTitleTarget(hit, point); }
        for (Control? owner = hit; owner is not null; owner = owner.Parent)
        {
            if (!IsLiveAuthoringOwner(owner)) { continue; }
            var bounds = SelectionOverlay.WindowBounds(owner);
            var local = new PointF(point.X - bounds.X, point.Y - bounds.Y);
            if (ReferenceEquals(entry.Table, TableColumn.DesignInfo) && owner is TableView table)
            {
                return ReadToolboxColumnTarget(table, local, bounds.Location);
            }
        }
        return null;
    }

    private SemanticToolboxTarget? ReadToolboxColumnTarget(TableView table, PointF local, PointF origin)
    {
        if (table.ReadToolboxHeader(local) is not { } header) { return null; }
        var anchor = header.Index < 0 ? null : table.Columns[header.Index];
        if (anchor is not null && !IsLiveAuthoringOwner(anchor)) { return null; }
        var cue = header.Cue;
        cue.Offset(origin);
        return new(table, _tableColumns, header.Index < 0 ? table.Columns.Count : header.Index + (header.After ? 1 : 0),
            table.Attachment, table.ColumnStructure, 0, cue, new(anchor, header.After));
    }

    private SemanticToolboxTarget? ReadToolboxNodeTarget(TreeView tree, PointF local, PointF origin)
    {
        if (tree.GetType() != typeof(TreeView) || tree.ReadToolboxRow(local) is not { } row) { return null; }
        var member = row.Node is null ? _treeRoots : _treeChildren;
        var owner = (object?)row.Node ?? tree;
        if (!IsLiveToolboxTreeOwner(owner) || ReadTreeCollectionOwner(owner, member) is not { } collection) { return null; }
        var cue = row.Cue;
        cue.Offset(origin);
        return new(owner, member, null, tree.Attachment, collection.Nodes.Revision, collection.ParentMembership, cue,
            TreeRows: tree.ReadToolboxRows(row.Node, row.Index));
    }

    private bool PlaceSemanticToolboxDrop(ToolboxPress press, DesignSurface surface, Control hit, PointF point)
    {
        return PlaceSemanticToolboxTarget(press.Card, surface, hit, point, () => IsToolboxPressLive(press));
    }

    private bool PlaceSemanticToolboxTarget(ToolboxCard card, DesignSurface surface, Control hit, PointF point, Func<bool> isCurrent)
    {
        var entry = card.Entry;
        if (ReferenceEquals(entry.Table, ContextMenu.DesignInfo))
        {
            return PlacePointerContextMenu(entry, surface, hit, point, isCurrent);
        }
        if (UsesEmptySubmenuCard(entry)) { return PlaceToolboxSubmenu(surface, hit, point, isCurrent); }
        if (UsesEmptyPopupCard(entry)) { return PlaceToolboxPopup(surface, hit, point, isCurrent); }
        if (UsesStockBarPart(entry)) { return PlaceToolboxBarPart(card, surface, hit, point, isCurrent); }
        if (UsesStockMenuTitle(entry)) { return PlaceToolboxMenuTitle(card, surface, hit, point, isCurrent); }
        if (ReadSemanticToolboxTarget(entry, hit, point) is not { } target)
        {
            _status.Text = "Choose a compatible authored destination.";
            return false;
        }
        if (ReferenceEquals(entry.Table, TreeNode.DesignInfo))
        {
            return PlaceToolboxTreeNode(card, target, CurrentTarget, isCurrent);
        }
        if (target.TabPagePlacement is not null) { return PlaceToolboxTabPage(target, CurrentTarget); }
        if (target.GridCellPlacement is not null) { return PlaceToolboxGridCell(card, target, CurrentTarget, isCurrent); }
        if (target.Owner is TableView table && target.Index is int index && NeedsTableColumnProjection(table))
        {
            return PlaceProjectedTableColumn(card, table, index, target, CurrentTarget, isCurrent);
        }
        return PlaceToolboxModelInstance(card, target, CurrentTarget);

        bool CurrentTarget() => isCurrent() && surface.HitTest(point) is { } current &&
            ReadSemanticToolboxTarget(entry, current, point) == target;
    }

    private bool PlaceToolboxModelInstance(ToolboxCard card, SemanticToolboxTarget target, Func<bool> currentTarget)
    {
        var table = card.Entry.Table;
        try
        {
            var child = table.CreateInstance();
            SeedToolboxModel(card, child);
            if (!currentTarget()) { throw new OwnedChildStructureChangedException(); }
            VerifyToolboxFactory(table, child);
            if (!currentTarget()) { throw new OwnedChildStructureChangedException(); }
            if (TryInsert(target.Owner, target.Member, child, out var failure, target.Index) is not { } position)
            {
                if (IsActive) { _status.Text = failure?.Message ?? "The destination did not retain the item."; }
                return false;
            }
            VerifyToolboxFactory(table, child);
            PublishPlacedInstance(position with { ColumnPlacement = target.ColumnPlacement }, child, table);
            return true;
        }
        catch (InvalidOperationException failure)
        {
            if (IsActive) { _status.Text = failure.Message; }
            return false;
        }
    }

    private readonly record struct SemanticToolboxTarget(object Owner, DesignMember Member, int? Index,
        int Attachment, int Revision, int Membership, RectangleF Cue, TableToolboxPlacement? ColumnPlacement = null,
        TreeToolboxRows? TreeRows = null, TabToolboxProjection? TabPagePlacement = null,
        ContextMenuToolboxCue? ContextMenuCue = null, GridToolboxSlot? GridCellPlacement = null);

    private readonly record struct TableToolboxPlacement(TableColumn? Anchor, bool After);
}
