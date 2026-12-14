using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    internal readonly record struct ToolboxMenuTitlePaint(MenuItem Specimen, Rectangle Bounds, bool Hovered,
        Rectangle OwnerBounds, DesignMoveGeometry? Reflow);

    private readonly Control.DesignProjection _menuTitleReflow = new();

    private bool UsesStockMenuTitle(DesignCatalog.ToolboxEntry entry) =>
        ReferenceEquals(entry.Table, MenuItem.DesignInfo) && _catalog.ReadToolboxPreview(entry.Table) is null;

    private static string DescribeMenuTitle(bool visible) =>
        visible ? "Append the Item title." : "Choose a visible MenuBar with room for another title.";

    private SemanticToolboxTarget? ReadMenuTitleTarget(Control hit, PointF point)
    {
        var bar = hit as MenuBar ?? (hit as MenuItem)?.Parent as MenuBar;
        if (bar is null || bar.GetType() != typeof(MenuBar) || bar.Surface != _original.Surface ||
            !bar.IsEnabledInTree || bar.IsMeasureDirty || bar.IsLayoutDirty || !IsLiveAuthoringOwner(bar)) { return null; }
        return new(bar, _menuBarControls, bar.Controls.Count, bar.Attachment, bar.PublicChildrenRevision,
            bar.ParentRevision, new(point, SizeF.Empty));
    }

    private SelectionOverlay.ToolboxModelState? ReadMenuTitleModel(Control source, SemanticToolboxTarget target)
    {
        if (target.Owner is not MenuBar owner || source is not MenuBar { Controls.Count: 1 } sample ||
            sample.Controls[0] is not MenuItem specimen ||
            owner.LocalBounds.Height < owner.EffectiveTheme.Metrics.MenuBarHeight) { return null; }
        DesignMoveGeometry? geometry = null;
        Rectangle bounds;
        if (owner.HasExplicitSize || owner.Parent == _original && owner.Dock == Edges.Top)
        {
            bounds = owner.ReadToolboxTitleBounds(specimen);
        }
        else
        {
            if (_menuTitleReflow.BuildMenuTitleAppend(owner, specimen) is not { } shape) { return null; }
            (geometry, bounds) = shape;
        }
        var clip = geometry?.Clip(owner) ?? WindowFrame.ClipOf(owner);
        if (bounds.Width <= 0 || bounds.Height <= 0 || !clip.Contains(bounds)) { return null; }
        float scale = owner.Surface!.Scale;
        var logical = new RectangleF(LayoutRounding.LogicalEdge(bounds.X, scale), LayoutRounding.LogicalEdge(bounds.Y, scale),
            LayoutRounding.LogicalEdge(bounds.Width, scale), LayoutRounding.LogicalEdge(bounds.Height, scale));
        var hovered = bounds.Contains((int)MathF.Floor(target.Cue.X * scale), (int)MathF.Floor(target.Cue.Y * scale));
        var ownerBounds = geometry?.Bounds(owner) ?? owner.PhysicalBounds;
        return new(owner, new ToolboxMenuTitlePaint(specimen, bounds, hovered, ownerBounds, geometry), logical, clip, bounds);
    }

    private bool PlaceToolboxMenuTitle(ToolboxCard card, DesignSurface surface, Control hit, PointF point, Func<bool> isCurrent)
    {
        if (ReadMenuTitleTarget(hit, point) is not { Owner: MenuBar bar, Index: int index } target || !isCurrent() ||
            surface.HitTest(point) is not { } current || ReadMenuTitleTarget(current, point) != target ||
            ReadToolboxModel(card, target) is not { Model: ToolboxMenuTitlePaint projection } model)
        {
            _status.Text = DescribeMenuTitle(visible: false);
            return false;
        }
        var child = CreateToolboxMenuItem();
        var table = card.Entry.Table;
        List<DesignDeclaration> initial = [];
        ReadOwnedReplacementDeclarations(child, table, initial);
        Exception? refusal = null;
        projection.Reflow?.RetainForCommit();
        try
        {
            var edit = CaptureMenuEdit(new(bar, _menuBarControls, bar.Controls));
            VerifyToolboxFactory(table, child);
            if (TryInsert(bar, _menuBarControls, child, out refusal, index, edit) is { } position)
            {
                _showing.Frame.SettleCurrentLayout(_showing.Root);
                VerifyMenuInsertion(edit, child, index, revision: 0);
                VerifyPlacedMenuTitle(bar, target, model, projection, child, isCurrent);
                VerifyToolboxFactory(table, child);
                if (!MatchesToolboxDeclarations(child, table, initial)) { throw new OwnedChildStructureChangedException(); }
                PublishPlacedInstance(position, child, table);
                return true;
            }
        }
        catch (InvalidOperationException failure) { refusal = failure; }
        finally { projection.Reflow?.ReleaseFromCommit(); }
        RefuseMenuToolboxItem(bar, bar.Controls, target.Attachment, child, initial, refusal,
            "The menu bar did not retain the proposed title.");
        return false;
    }

    private void VerifyPlacedMenuTitle(MenuBar bar, SemanticToolboxTarget target, SelectionOverlay.ToolboxModelState model,
        ToolboxMenuTitlePaint projection, MenuItem child, Func<bool> isCurrent)
    {
        if (!IsActive || _showing.IsRetiring || !isCurrent() || bar.Attachment != target.Attachment ||
            bar.ParentRevision != target.Membership || bar.PublicChildrenRevision != unchecked(target.Revision + 1) ||
            bar.PhysicalBounds != projection.OwnerBounds || WindowFrame.ClipOf(bar) != model.Clip ||
            projection.Reflow?.MatchesLiveLayout() == false || child.PhysicalBounds != projection.Bounds ||
            WindowFrame.ClipOf(child) != projection.Bounds ||
            child.Submenu is not null || child.ToolTip is not null || child.ContextMenu is not null)
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private void RefuseMenuToolboxItem(Control owner, ControlCollection items, int attachment, MenuItem child,
        List<DesignDeclaration> initial, Exception? refusal, string message)
    {
        if (_document.Find(child) is null && !child.IsDisposingOrDisposed && child.Children.IsEmpty &&
            child.Submenu is null && child.ToolTip is null && child.ContextMenu is null && child.LogicalToolTipOwner is null &&
            MatchesToolboxDeclarations(child, MenuItem.DesignInfo, initial))
        {
            if (child.Parent == owner && child.ParentRevision == 1 && owner.Attachment == attachment) { _ = items.Remove(child); }
            if (child.Parent is null && child.ParentRevision is 0 or 2) { child.Dispose(); }
        }
        if (IsActive) { _status.Text = refusal?.Message ?? message; }
    }
}
