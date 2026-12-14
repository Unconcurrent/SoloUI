using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private SelectionOverlay.ToolboxModelState? ReadToolboxModel(ToolboxCard card, SemanticToolboxTarget? target)
    {
        if (target is not { } destination || card.Example is not { Root: { } source }) { return null; }
        if (UsesStockBarPart(card.Entry)) { return ReadBarPartModel(source, destination); }
        if (UsesStockMenuTitle(card.Entry)) { return ReadMenuTitleModel(source, destination); }
        if (destination.ContextMenuCue is { } menu && destination.Owner is Control owner)
        {
            return new(owner, menu, menu.LogicalCard, menu.Clip, menu.Damage);
        }
        if (destination.TabPagePlacement is { } tab && destination.Owner is TabView view)
        {
            return new(view, tab, tab.Strip, tab.Clip, tab.Clip);
        }
        if (destination.GridCellPlacement is { } cell && destination.Owner is Grid grid)
        {
            return new(grid, cell, destination.Cue, cell.Clip, cell.Clip);
        }
        if (source is TableView { Columns.Count: > 0 } sample && destination.Owner is TableView table && destination.Index is int index)
        {
            var column = sample.Columns[0];
            if (NeedsTableColumnProjection(table))
            {
                var previous = _overlay.ToolboxModelPaint?.Model as TableToolboxColumns;
                if (ReadTableColumnProjection(table, index, column, previous) is not { } projection) { return null; }
                var clip = projection.Reflow?.Clip(table) ?? projection.Basis.Clip;
                return new(table, projection, SelectionOverlay.WindowBounds(table), clip, clip);
            }
            return ProjectToolboxModel(table, column, table.ReadToolboxColumnBounds(index, column));
        }

        return null;
    }

    private SelectionOverlay.ToolboxModelState? ProjectToolboxModel(Control owner, object model, RectangleF bounds)
    {
        bounds.Offset(SelectionOverlay.WindowBounds(owner).Location);
        var clip = WindowFrame.ClipOf(owner);
        if (owner is TableView table) { clip = Rectangle.Intersect(clip, table.ToolboxHeaderClip()); }
        var damage = Rectangle.Intersect(clip, _overlay.Damage(bounds));
        return bounds.Width > 0 && bounds.Height > 0 && damage.Width > 0 && damage.Height > 0
            ? new(owner, model, bounds, clip, damage) : null;
    }

    private static void SeedToolboxModel(ToolboxCard card, object child)
    {
        if (child is TableColumn column && card.Example?.Root is TableView { Columns.Count: > 0 } table)
        {
            var specimen = table.Columns[0];
            column.Header = specimen.Header;
            column.Width = specimen.Width;
            column.Alignment = specimen.Alignment;
            column.Sortable = specimen.Sortable;
        }
    }

    private void SetToolboxModel(SelectionOverlay.ToolboxModelState? next)
    {
        if (_overlay.ToolboxModelPaint == next) { return; }
        var previous = _overlay.ToolboxModelPaint;
        var hover = _overlay.Hover;
        var selection = _overlay.Selection;
        var oldHover = hover is null ? RectangleF.Empty : _overlay.ToolboxAwareBounds(hover);
        var oldSelection = selection is null ? RectangleF.Empty : _overlay.ToolboxAwareBounds(selection);
        _overlay.ToolboxModelPaint = next;
        if (!IsActive || _surface is not { } surface) { return; }
        surface.ToolboxColumns = next?.Model as TableToolboxColumns;
        surface.PresentToolboxReflow(next is { } target && target.Reflow is { } geometry
            ? new(target.Owner, Point.Empty, geometry,
                RebaseChildHover: target.Model is ToolboxMenuTitlePaint ||
                    target.Owner is Toolbar && target.Model is ToolboxBarPartPaint) : null);
        if (previous is { } oldModel) { surface.DamageOverlay(oldModel.Damage); }
        if (next is { } model) { surface.DamageOverlay(model.Damage); }
        DamageReflowOutline(hover, oldHover);
        DamageReflowOutline(selection, oldSelection);

        void DamageReflowOutline(Control? control, RectangleF oldBounds)
        {
            if (control is null) { return; }
            var bounds = _overlay.ToolboxAwareBounds(control);
            if (bounds == oldBounds) { return; }
            surface.DamageOverlay(_overlay.Damage(oldBounds));
            surface.DamageOverlay(_overlay.Damage(bounds));
        }
    }
}
