using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    internal readonly record struct ToolboxBarPartPaint(DesignMoveGeometry? Reflow, StatusBarSegment? Segment,
        Rectangle SegmentBounds, Rectangle OwnerBounds);

    private readonly Control.DesignProjection _statusReflow = new();

    private static bool IsSpacer(DesignCatalog.ToolboxEntry entry) => ReferenceEquals(entry.Table, Toolbar.Spacer.DesignInfo);

    private bool UsesStockBarPart(DesignCatalog.ToolboxEntry entry) =>
        (IsSpacer(entry) || ReferenceEquals(entry.Table, StatusBarSegment.DesignInfo)) &&
        _catalog.ReadToolboxPreview(entry.Table) is null;

    private static string DescribeBarPart(DesignCatalog.ToolboxEntry entry, bool visible) => IsSpacer(entry)
        ? visible ? "Insert a spacer before this button." : "Choose a visible authored Toolbar button with room to move."
        : visible ? "Append the Ready segment." : "Choose a visible StatusBar with room for the segment.";

    private Control? FindBarPartOwner(DesignCatalog.ToolboxEntry entry, Control hit)
    {
        Type type = IsSpacer(entry) ? typeof(Toolbar) : typeof(StatusBar);
        for (Control? control = hit; control is not null; control = control.Parent)
        {
            if (control.GetType() == type) { return IsLiveAuthoringOwner(control) ? control : null; }
        }
        return null;
    }

    private SemanticToolboxTarget? ReadBarPartTarget(DesignCatalog.ToolboxEntry entry, Control hit)
    {
        if (FindBarPartOwner(entry, hit) is not { IsMeasureDirty: false, IsLayoutDirty: false } owner ||
            owner.Surface != _original.Surface) { return null; }
        if (owner is Toolbar toolbar)
        {
            if (!toolbar.HasExplicitSize || hit is not Button || hit.Parent != toolbar || !IsLiveAuthoringOwner(hit)) { return null; }
            int index = toolbar.Controls.IndexOf(hit);
            return index < 0 ? null : BarPartTarget(toolbar, _toolbarControls, index);
        }
        var status = (StatusBar)owner;
        return BarPartTarget(status, _statusControls, status.Controls.Count);
    }

    private static SemanticToolboxTarget BarPartTarget(Control bar, DesignMember member, int index) =>
        new(bar, member, index, bar.Attachment, bar.PublicChildrenRevision, bar.ParentRevision, SelectionOverlay.WindowBounds(bar));

    private SelectionOverlay.ToolboxModelState? ReadBarPartModel(Control source, SemanticToolboxTarget target)
    {
        var owner = (Control)target.Owner;
        var clip = WindowFrame.ClipOf(owner);
        if (clip.Width <= 0 || clip.Height <= 0) { return null; }
        if (owner is Toolbar toolbar && target.Index is int index)
        {
            var bounds = new Dictionary<Control, Rectangle>(ReferenceEqualityComparer.Instance);
            if (!toolbar.ReadToolboxSpacer(index, clip, bounds) || !bounds.Keys.Any(child =>
                _document.IsIncluded(child) && bounds[child] != child.PhysicalBounds)) { return null; }
            var previous = _overlay.ToolboxModelPaint?.Model is ToolboxBarPartPaint bar ? bar.Reflow : null;
            var geometry = previous is not null && previous.Matches(bounds) ? previous : new DesignMoveGeometry();
            if (geometry != previous) { geometry.Update(bounds); }
            return new(owner, new ToolboxBarPartPaint(geometry, null, Rectangle.Empty, owner.PhysicalBounds),
                target.Cue, clip, clip);
        }
        if (owner is not StatusBar { IsEnabledInTree: true } status || source is not StatusBarSegment segment) { return null; }
        float scale = owner.Surface!.Scale;
        if (!status.HasExplicitSize)
        {
            if (_statusReflow.BuildStatusAppend(status, segment) is not { } projected) { return null; }
            return StatusSegmentModel(status, segment, projected.Segment, projected.Geometry.Clip(status), scale, projected.Geometry);
        }

        var slot = status.ReadToolboxSegmentSlot(LayoutRounding.CeilingSize(_toolboxSegmentWidth, scale));
        return FitsToolboxSegment(status, segment, slot)
            ? StatusSegmentModel(status, segment, status.ProjectChildDeviceBounds(slot), clip, scale, null) : null;
    }

    private static SelectionOverlay.ToolboxModelState? StatusSegmentModel(StatusBar status, StatusBarSegment segment,
        Rectangle device, Rectangle clip, float scale, DesignMoveGeometry? geometry)
    {
        if (device.Width <= 0 || device.Height <= 0 || !clip.Contains(device)) { return null; }
        var logical = new RectangleF(LayoutRounding.LogicalEdge(device.X, scale), LayoutRounding.LogicalEdge(device.Y, scale),
            LayoutRounding.LogicalEdge(device.Width, scale), LayoutRounding.LogicalEdge(device.Height, scale));
        var ownerBounds = geometry?.Bounds(status) ?? status.PhysicalBounds;
        return new(status, new ToolboxBarPartPaint(geometry, segment, device, ownerBounds), logical, clip, device);
    }

    private static bool FitsToolboxSegment(StatusBar status, StatusBarSegment segment, RectangleF slot)
    {
        if (slot.Width <= 0 || slot.Height <= 0 || status.Surface?.TextRenderer is not { } renderer) { return false; }
        using var appearance = new Control.ToolboxAppearanceScope(segment, status);
        return segment.MoveText.MeasureDesignMove(segment, renderer, slot.Width).Height <= slot.Height;
    }

    private static Control MakeBarPart(DesignCatalog.ToolboxEntry entry) =>
        IsSpacer(entry) ? new Toolbar.Spacer() : CreateStatusSegmentExample();

    private void PlaceBarPartFromSelection(DesignCatalog.ToolboxEntry entry, Control hit)
    {
        if (FindBarPartOwner(entry, hit) is not { } owner)
        {
            _status.Text = DescribeBarPart(entry, visible: false);
            return;
        }
        _ = PlaceInstance(owner, IsSpacer(entry) ? _toolbarControls : _statusControls, MakeBarPart(entry), entry.Table);
    }

    private bool PlaceToolboxBarPart(ToolboxCard card, DesignSurface surface, Control hit, PointF point, Func<bool> isCurrent)
    {
        if (ReadBarPartTarget(card.Entry, hit) is not { } target || !isCurrent() ||
            surface.HitTest(point) is not { } current || ReadBarPartTarget(card.Entry, current) != target ||
            ReadToolboxModel(card, target) is not { Model: ToolboxBarPartPaint projection } model)
        {
            _status.Text = DescribeBarPart(card.Entry, visible: false);
            return false;
        }

        var child = MakeBarPart(card.Entry);
        var overflow = (model.Owner as Toolbar)?.CaptureToolboxOverflow();
        var table = card.Entry.Table;
        List<DesignDeclaration> initial = [];
        ReadOwnedReplacementDeclarations(child, table, initial);
        Exception? refusal = null;
        projection.Reflow?.RetainForCommit();
        try
        {
            VerifyToolboxFactory(table, child);
            if (TryInsert(target.Owner, target.Member, child, out refusal, target.Index) is { } position)
            {
                _showing.Frame.SettleCurrentLayout(_showing.Root);
                if (!isCurrent()) { throw new OwnedChildStructureChangedException(); }
                VerifyPlacedBarPart(target, model, projection, child);
                if (model.Owner is Toolbar toolbar && !toolbar.MatchesToolboxOverflow(overflow!))
                {
                    throw new OwnedChildStructureChangedException();
                }
                VerifyToolboxFactory(table, child);
                if (!MatchesToolboxDeclarations(child, table, initial)) { throw new OwnedChildStructureChangedException(); }
                PublishPlacedInstance(position, child, table);
                return true;
            }
        }
        catch (InvalidOperationException failure)
        {
            refusal = failure;
        }
        finally { projection.Reflow?.ReleaseFromCommit(); }
        RefuseBarPart(target, child, table, initial, refusal);
        return false;
    }

    private void VerifyPlacedBarPart(SemanticToolboxTarget target, SelectionOverlay.ToolboxModelState model,
        ToolboxBarPartPaint projection, Control child)
    {
        var owner = model.Owner;
        if (!IsActive || _showing.IsRetiring || !IsLiveAuthoringOwner(owner) ||
            owner.Attachment != target.Attachment || owner.ParentRevision != target.Membership ||
            owner.PublicChildrenRevision != unchecked(target.Revision + 1) || owner.PhysicalBounds != projection.OwnerBounds ||
            WindowFrame.ClipOf(owner) != model.Clip || child.Parent != owner || child.ParentRevision != 1 ||
            projection.Reflow?.MatchesLiveLayout() == false ||
            projection.Segment is not null && (child.PhysicalBounds != projection.SegmentBounds ||
                child is not StatusBarSegment { Text: _toolboxSegmentCaption }))
        {
            throw new OwnedChildStructureChangedException();
        }
    }

    private void RefuseBarPart(SemanticToolboxTarget target, Control child, DesignTable table,
        List<DesignDeclaration> initial, Exception? refusal)
    {
        if (_document.Find(child) is null && !child.IsDisposingOrDisposed && child.Children.IsEmpty &&
            child.LogicalToolTipOwner is null && child.ToolTip is null && child.ContextMenu is null &&
            MatchesToolboxDeclarations(child, table, initial))
        {
            if (child.Parent == target.Owner && child.ParentRevision == 1 &&
                ReadOwnedChildLifetime(target.Owner, target.Member) is { Controls: { } controls, Attachment: var attachment } &&
                attachment == target.Attachment)
            {
                _ = controls.Remove(child);
            }
            if (child.Parent is null && child.ParentRevision is 0 or 2) { child.Dispose(); }
        }
        if (IsActive) { _status.Text = refusal?.Message ?? "The bar did not retain the proposed part."; }
    }

    private static bool MatchesToolboxDeclarations(Control child, DesignTable table, List<DesignDeclaration> initial)
    {
        List<DesignDeclaration> current = [];
        ReadOwnedReplacementDeclarations(child, table, current);
        return initial.SequenceEqual(current);
    }
}
