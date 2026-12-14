using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static readonly DesignMember _gridColumnsForPlacement = Grid.DesignInfo.Members.Single(
        static member => member.Name == nameof(Grid.Columns));

    private static bool IsGridCellEntry(DesignCatalog.ToolboxEntry entry) => ReferenceEquals(entry.Table, GridCell<Control>.DesignInfo);

    private bool HasAuthoredGridColumns(Grid grid) =>
        grid.Columns == (_document.Declaration(grid, _gridColumnsForPlacement)?.Value is int columns ? columns : 1);

    private bool IsCurrentGridCellOwner(OwnedChildLifetime lifetime, Grid grid) =>
        IsCurrentOwnedChildOwner(lifetime) && HasAuthoredGridColumns(grid);

    private SemanticToolboxTarget? ReadToolboxGridTarget(DesignCatalog.ToolboxEntry entry, Control hit, PointF? pointer)
    {
        if (_catalog.ReadToolboxPreview(entry.Table) is not null) { return null; }
        for (Control? current = hit; current is not null; current = current.Parent)
        {
            if (current is not Grid grid) { continue; }
            if (!IsLiveAuthoringOwner(grid) || !HasAuthoredGridColumns(grid) || grid.Surface is not { } surface) { return null; }
            float scale = surface.Scale;
            Point? pixel = pointer is { } position
                ? new(LayoutRounding.PhysicalEdge(position.X, scale), LayoutRounding.PhysicalEdge(position.Y, scale)) : null;
            var reserved = ReadAuthoredGridReservations(grid).ToArray();
            if (grid.ReadToolboxSlot(pixel, slot => !IsReservedGridSlot(reserved, slot)) is not { } slot) { return null; }
            var bounds = slot.Bounds;
            var cue = new RectangleF(LayoutRounding.LogicalEdge(bounds.X, scale), LayoutRounding.LogicalEdge(bounds.Y, scale),
                LayoutRounding.LogicalEdge(bounds.Width, scale), LayoutRounding.LogicalEdge(bounds.Height, scale));
            return new(grid, _gridControls, null, grid.Attachment, grid.PublicChildrenRevision, 0, cue, GridCellPlacement: slot);
        }
        return null;
    }

    private void PlaceGridCellFromKeyboard(ToolboxCard card)
    {
        _ = CancelToolboxPlacement();
        if (Selection is { } selected && ReadToolboxGridTarget(card.Entry, selected, null) is { } target)
        {
            _ = PlaceToolboxGridCell(card, target, () => ReadToolboxGridTarget(card.Entry, selected, null) == target,
                () => CanUseSpecimen(card));
        }
        else { _status.Text = "Select an authored Grid with a visible vacant slot."; }
        if (IsActive) { _toolboxStatus.Text = _status.Text; }
    }

    private bool PlaceToolboxGridCell(ToolboxCard card, SemanticToolboxTarget target, Func<bool> currentTarget, Func<bool> currentPress)
    {
        if (target.Owner is not Grid grid || target.GridCellPlacement is not { } slot || !currentPress() || !currentTarget() ||
            ReadOwnedChildLifetime(grid, target.Member) is not { } lifetime) { return false; }
        var design = card.Entry.Table;
        var child = new GridCell<Control> { Row = slot.Row, Column = slot.Column, BackColor = GridCellToolboxFill };
        var declarations = ReadToolboxCellDeclarations(child);
        var saved = _document.Relationship(grid, target.Member);
        var original = CaptureGridPlacement(grid);
        Exception? refusal;
        try
        {
            VerifyToolboxFactory(design, child);
            if (!currentTarget()) { throw new OwnedChildStructureChangedException(); }
            if (TryInsert(grid, target.Member, child, out refusal) is { } position)
            {
                _showing.Frame.SettleCurrentLayout(_showing.Root);
                if (!currentPress() || !IsCurrentGridCellOwner(lifetime, grid) || _document.Relationship(grid, target.Member) != saved ||
                    !original.Matches(grid, child) || !grid.MatchesToolboxSlot(child, slot) || !IsPristineCell(child, declarations) ||
                    child.ParentRevision != 1 || IsReservedGridSlot(ReadAuthoredGridReservations(grid), slot))
                {
                    throw new OwnedChildStructureChangedException();
                }
                VerifyToolboxFactory(design, child);
                PublishPlacedInstance(position with { GridCellSlot = slot }, child, design);
                return true;
            }
        }
        catch (InvalidOperationException failure) { refusal = failure; }
        RefuseToolboxGridCell(grid, child, declarations, refusal);
        return false;
    }

    private OwnedPosition? ReinsertToolboxGridCell(OwnedPosition position, int? index, out Exception? failure)
    {
        if (position.Owner is not Grid grid || !HasAuthoredGridColumns(grid) || position.Child is not GridCell<Control> child ||
            position.GridCellSlot is not { } basis || child.Row != basis.Row || child.Column != basis.Column ||
            grid.ReadToolboxSlot(basis.Row, basis.Column) is not { } slot || IsReservedGridSlot(ReadAuthoredGridReservations(grid), slot))
        {
            throw new InvalidOperationException("The Grid cell is not currently available for Redo.");
        }
        int expected = unchecked(child.ParentRevision + 1);
        var declarations = ReadToolboxCellDeclarations(child);
        var before = CaptureGridPlacement(grid);
        var inserted = TryInsert(grid, position.Member, child, out failure, index);
        if (inserted is not null)
        {
            _showing.Frame.SettleCurrentLayout(_showing.Root);
            if (position.ChildOwner is { } owner && IsCurrentGridCellOwner(owner, grid) &&
                before.Matches(grid, child) && grid.MatchesToolboxSlot(child, slot) && child.ParentRevision == expected &&
                IsPristineCell(child, declarations) && !IsReservedGridSlot(ReadAuthoredGridReservations(grid), slot)) { return inserted; }
        }
        if (child.Parent == grid && child.ParentRevision == expected && !grid.IsDisposingOrDisposed && IsPristineCell(child, declarations))
        {
            grid.Controls.Remove(child);
        }
        return null;
    }

    private static GridPlacementBasis CaptureGridPlacement(Grid grid) =>
        new(grid.ArrangedRows.ToArray(), grid.ArrangedColumns.ToArray(), ReadGridNeighbors(grid).ToArray());

    private void RefuseToolboxGridCell(Grid grid, GridCell<Control> child, List<DesignDeclaration> declarations, Exception? refusal)
    {
        if (_document.Find(child) is null && IsPristineCell(child, declarations))
        {
            if (child.Parent == grid && child.ParentRevision == 1 && !grid.IsDisposingOrDisposed) { grid.Controls.Remove(child); }
            if (child.Parent is null && child.ParentRevision is 0 or 2 && !child.IsDisposingOrDisposed &&
                IsPristineCell(child, declarations)) { child.Dispose(); }
        }
        if (IsActive) { _status.Text = refusal?.Message ?? "The Grid did not retain the previewed slot."; }
    }

    private static bool IsPristineCell(GridCell<Control> child, List<DesignDeclaration> declarations) =>
        child.Content is null && child.ToolTip is null && child.ContextMenu is null &&
        ReadToolboxCellDeclarations(child).SequenceEqual(declarations);

    private static List<DesignDeclaration> ReadToolboxCellDeclarations(GridCell<Control> child)
    {
        var declarations = new List<DesignDeclaration>();
        ReadOwnedReplacementDeclarations(child, GridCell<Control>.DesignInfo, declarations);
        return declarations;
    }

    private static IEnumerable<GridNeighbor> ReadGridNeighbors(Grid grid, Control? except = null) =>
        grid.Controls.Where(child => child != except).Select(child =>
            new GridNeighbor(child, child.ParentRevision, child.Visible, child.PhysicalBounds));

    private sealed record GridPlacementBasis(float[] Rows, float[] Columns, GridNeighbor[] Neighbors)
    {
        internal bool Matches(Grid grid, Control child) => grid.ArrangedRows.SequenceEqual(Rows) &&
            grid.ArrangedColumns.SequenceEqual(Columns) && ReadGridNeighbors(grid, child).SequenceEqual(Neighbors);
    }

    private readonly record struct GridNeighbor(Control Control, int ParentRevision, bool Visible, Rectangle Bounds);
}
