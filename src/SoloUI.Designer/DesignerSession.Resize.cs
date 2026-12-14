using System.Drawing;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private delegate DesignMoveGeometry? ResizeProjection(PointF location, SizeF size, bool rebaseAnchor, Rectangle expected);

    private LayoutProposal ProposeResize(LayoutGesture gesture, LayoutProposal ordinary, PointF position,
        ResizeProjection? project = null)
    {
        var target = gesture.Control;
        float scale = gesture.Scale;
        bool left = (gesture.Edges & Edges.Left) != 0;
        bool top = (gesture.Edges & Edges.Top) != 0;
        var (dx, dy) = ReadResizeMotion(gesture, position);
        var decision = ResolveResize(target);
        if (!decision.ChangesExtent(left ? -dx : dx, top ? -dy : dy)) { return ordinary; }
        if (!decision.Width.Allows(left ? -dx : dx)) { dx = 0; }
        if (!decision.Height.Allows(top ? -dy : dy)) { dy = 0; }
        var size = target.ConstrainDesignResize(new SizeF(
            RequestedExtent(gesture.Physical.Width, dx, left, scale),
            RequestedExtent(gesture.Physical.Height, dy, top, scale)));
        var settled = target.ArrangeDesignResizeSize(size, scale);
        var start = gesture.Physical;
        var current = target.DesignResizeSettledSize;
        // An axis already at its limit keeps the device extent from its existing raw layout phase.
        int width = dx == 0 || settled.Width == current.Width ? start.Width : LayoutRounding.PhysicalEdge(settled.Width, scale);
        int height = dy == 0 || settled.Height == current.Height ? start.Height : LayoutRounding.PhysicalEdge(settled.Height, scale);
        if (width == start.Width && height == start.Height) { return ordinary; }
        size = new SizeF(width == start.Width ? target.Size.Width : size.Width, height == start.Height ? target.Size.Height : size.Height);
        long x = left ? (long)start.Right - width : start.Left;
        long y = top ? (long)start.Bottom - height : start.Top;
        if (x < int.MinValue || y < int.MinValue || x + width > int.MaxValue || y + height > int.MaxValue) { return ordinary; }
        var expected = new Rectangle((int)x, (int)y, width, height);
        var delta = new SizeF(LayoutRounding.LogicalEdge(expected.X - start.X, scale),
            LayoutRounding.LogicalEdge(expected.Y - start.Y, scale));
        return ResolveResize(gesture, ordinary, size, expected, delta, project, decision.UsesOwnerPosition);
    }

    private static (double X, double Y) ReadResizeMotion(LayoutGesture gesture, PointF position) =>
        ((gesture.Edges & (Edges.Left | Edges.Right)) != 0 ? (double)position.X - gesture.Start.X : 0,
         (gesture.Edges & (Edges.Top | Edges.Bottom)) != 0 ? (double)position.Y - gesture.Start.Y : 0);

    private static float RequestedExtent(int extent, double pointerDelta, bool leading, float scale)
    {
        int motion = LayoutRounding.PhysicalEdge(pointerDelta, scale);
        int size = (int)Math.Clamp((long)extent + (leading ? -(long)motion : motion), 1, int.MaxValue);
        return LayoutRounding.LogicalEdge(size, scale);
    }

    private static LayoutProposal ResolveResize(LayoutGesture gesture, LayoutProposal ordinary, SizeF size,
        Rectangle expected, SizeF delta, ResizeProjection? project, bool usesOwnerPosition)
    {
        var target = gesture.Control;
        gesture.Projection ??= new();
        if (usesOwnerPosition) { return ResolveAlignedResize(gesture, ordinary, size, expected, project); }

        if (target.Dock != Edges.None)
        {
            var docked = project is null ? gesture.Projection.Build(target, gesture.Location, size)
                : project(gesture.Location, size, false, expected);
            return docked is not null && docked.Bounds(target) == expected
                ? RenderedProposal(gesture, gesture.Location, docked) with { ResizeSize = size } : ordinary;
        }

        var location = gesture.Location + delta;
        bool rebase = false;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (!float.IsFinite(location.X) || !float.IsFinite(location.Y)) { break; }
            var geometry = project is null ? gesture.Projection.Build(target, location, size, rebase)
                : project(location, size, rebase, expected);
            if (geometry is null) { break; }
            var bounds = geometry.Bounds(target);
            if (MatchesRequestedResize(bounds, expected, size))
            {
                return RenderedProposal(gesture, location, geometry) with { ResizeSize = size, RebaseResizeAnchor = rebase };
            }
            if (!rebase)
            {
                // Reapplying a warm two-edge anchor would stretch the already settled request a second time.
                rebase = true;
                continue;
            }
            if (attempt == 1)
            {
                var aligned = target.DesignResizeSettledLocation() + delta;
                var settledLocation = new PointF(size.Width > 0 ? aligned.X : location.X, size.Height > 0 ? aligned.Y : location.Y);
                if (settledLocation != location) { location = settledLocation; continue; }
            }
            location = new(
                size.Width <= 0 ? location.X : CorrectResizeOrigin(location.X, bounds.X, expected.X,
                    bounds.Width, expected.Width, gesture.Scale),
                size.Height <= 0 ? location.Y : CorrectResizeOrigin(location.Y, bounds.Y, expected.Y,
                    bounds.Height, expected.Height, gesture.Scale));
        }
        return ordinary;
    }

    private static LayoutProposal ResolveAlignedResize(LayoutGesture gesture, LayoutProposal ordinary, SizeF size,
        Rectangle expected, ResizeProjection? project)
    {
        var target = gesture.Control;
        var authored = target.Size;
        while (size != authored)
        {
            var geometry = project is null ? gesture.Projection!.Build(target, gesture.Location, size)
                : project(gesture.Location, size, false, expected);
            if (geometry is null) { break; }
            var bounds = geometry.Bounds(target);
            var effective = new SizeF(bounds.Width == gesture.Physical.Width ? authored.Width : size.Width,
                bounds.Height == gesture.Physical.Height ? authored.Height : size.Height);
            if (effective == size) { return RenderedProposal(gesture, gesture.Location, geometry) with { ResizeSize = size }; }
            // A layout may limit the drag even though its track shares cannot be known from the selected box alone.
            // Do not silently make a constrained axis explicit when only the other axis changed.
            size = effective;
        }
        return ordinary;
    }

    private static bool MatchesRequestedResize(Rectangle bounds, Rectangle expected, SizeF request) =>
        (request.Width <= 0 || bounds.X == expected.X && bounds.Width == expected.Width) &&
        (request.Height <= 0 || bounds.Y == expected.Y && bounds.Height == expected.Height);

    private static float CorrectResizeOrigin(float request, int actual, int expected, int extent, int expectedExtent, float scale)
    {
        long shift = (long)expected - actual;
        // A fractional size limit can leave an edge on a half-pixel. Move within the fixed device pixel to resolve it.
        double phase = shift == 0 && Math.Abs((long)expectedExtent - extent) == 1 ? Math.Sign(expectedExtent - extent) * 0.25 : 0;
        return (float)(request + (shift + phase) / scale);
    }

    private bool _writingResize;

    private ResizePair ReadResizePair(Control control) =>
        new(SnapshotProperty(control, nameof(Control.Location)), SnapshotProperty(control, nameof(Control.Size)), control.Dock);

    private bool ResizePairIsCurrent(ResizePair basis) => ReadResizePair(basis.Target) == basis;

    private void CompleteCheckedResize(LayoutGesture gesture, ResizePair before, PointF position)
    {
        var offered = _surface?.MovePaint?.Geometry;
        offered?.RetainForCommit();
        try
        {
            ClearLayoutPreview();
            var (dx, dy) = ReadResizeMotion(gesture, position);
            var authority = ResolveResize(gesture.Control);
            bool changesExtent = authority.ChangesExtent((gesture.Edges & Edges.Left) != 0 ? -dx : dx,
                (gesture.Edges & Edges.Top) != 0 ? -dy : dy);
            if (!changesExtent || DraggedBounds(gesture, position) == gesture.Bounds || !CanContinueLayout(gesture)) { return; }

            LayoutProposal proposal = default;
            if (offered is not null && gesture.Latest is { } last)
            {
                var held = ProposeLayout(gesture, last);
                // Fractional edge correction can rebuild the held proposal through intermediate buffer geometries.
                if (held.Paint?.Geometry is { } rebuilt &&
                    (ReferenceEquals(rebuilt, offered) || offered.MatchesStockProjection(rebuilt)) && CanContinueLayout(gesture))
                {
                    proposal = last == position ? held : ProposeLayout(gesture, position);
                }
            }
            if (proposal.Paint?.Geometry is not { } geometry || proposal.ResizeSize is not { } request ||
                !CanContinueLayout(gesture))
            {
                if (IsActive) { _status.Text = _projectionUnavailable; }
                return;
            }
            if (!TryCommitProjectedLayout(gesture, before, proposal, geometry) && IsActive)
            {
                _status.Text = _projectionUnavailable;
            }
        }
        finally { offered?.ReleaseFromCommit(); }
    }

    private bool TryCommitProjectedLayout(LayoutGesture gesture, ResizePair before, LayoutProposal proposal,
        DesignMoveGeometry geometry, MoveProjectionBasis? registered = null)
    {
        bool resizing = gesture.Edges != Edges.None;
        if (resizing && (proposal.ResizeSize is null || geometry.Bounds(gesture.Control) == gesture.Physical)) { return true; }
        var desired = ReadProjectedResize(before, proposal);
        bool rebase = proposal.RebaseResizeAnchor;
        if (!rebase && before == desired) { return true; }
        var anchor = ReadResizeAnchor(gesture.Control);
        if (registered?.IsCurrent() == false || !TryWriteResize(gesture.Parent, gesture.Attachment, before, desired)) { return false; }
        if (rebase) { gesture.Control.SetDesignResizeAnchor(SizeF.Empty); }
        var written = ReadResizePair(gesture.Control);
        int revision = gesture.Control.DesignResizeRequestRevision;
        _showing.Frame.SettleCurrentLayout(_showing.Root);
        if (!ResizeWriteIsCurrent(gesture.Parent, gesture.Attachment, written, revision) ||
            gesture.Control.Anchor != anchor.Edges) { return false; }
        if (registered?.IsCurrentAfterWrite() == false || !geometry.MatchesLiveLayout())
        {
            if (TryWriteResize(gesture.Parent, gesture.Attachment, written, before) && gesture.Control.Anchor == anchor.Edges)
            {
                gesture.Control.SetDesignResizeAnchor(anchor.ParentSize);
            }
            return false;
        }
        if (resizing) { PublishResize(gesture, before, anchor, rebase); }
        else { PublishProjectedMove(gesture.Control, before.Location); }
        return true;
    }

    private void PublishResize(LayoutGesture gesture, ResizePair before, ResizeAnchor anchor, bool rebase)
    {
        _document.Record(before.Target, before.Location.Member, before.Location.Entry);
        _document.Record(before.Target, before.Size.Member, before.Size.Entry);
        var after = ReadResizePair(before.Target);
        var parent = gesture.Parent;
        int attachment = gesture.Attachment;
        bool locationChanged = !Equals(before.Location.LiveValue, after.Location.LiveValue);
        ResizeAnchor? undoAnchor = rebase || locationChanged ? anchor : null;
        ResizeAnchor? redoAnchor = rebase ? new(anchor.Edges, SizeF.Empty) : null;
        RecordEdit(session => session.RestoreResize(parent, attachment, after, before, undoAnchor),
            session => session.RestoreResize(parent, attachment, before, after, redoAnchor));
        Select(before.Target);
    }

    private static ResizeAnchor ReadResizeAnchor(Control target)
    {
        _ = target.AnchorPlacement(out var parentSize);
        return new(target.Anchor, parentSize);
    }

    private void RestoreResize(Control parent, int attachment, ResizePair expected, ResizePair desired, ResizeAnchor? anchor)
    {
        if (!TryWriteResize(parent, attachment, expected, desired))
        {
            throw new StaleHistoryException("The resize target or its placement changed outside the designer.");
        }
        var target = desired.Target;
        if (anchor is { } placement && placement.Edges == target.Anchor)
        {
            target.SetDesignResizeAnchor(placement.ParentSize);
        }
        _document.Restore(target, desired.Location.Member, desired.Location.Declaration);
        _document.Restore(target, desired.Size.Member, desired.Size.Declaration);
    }

    private bool TryWriteResize(Control parent, int attachment, ResizePair before, ResizePair desired)
    {
        var target = before.Target;
        if (_writingResize || !HasResizeOwner(target, parent, attachment) || !ResizePairIsCurrent(before)) { return false; }
        _writingResize = true;
        try
        {
            int revision = target.DesignResizeRequestRevision;
            var intermediate = before with { Location = desired.Location with { Declaration = before.Location.Declaration } };
            WriteResizeValue(before.Location, intermediate.Location, ref revision);
            if (!ResizeWriteIsCurrent(parent, attachment, intermediate, revision)) { return false; }
            var final = intermediate with { Size = desired.Size with { Declaration = before.Size.Declaration } };
            WriteResizeValue(before.Size, final.Size, ref revision);
            return ResizeWriteIsCurrent(parent, attachment, final, revision);
        }
        finally { _writingResize = false; }
    }

    private bool ResizeWriteIsCurrent(Control parent, int attachment, ResizePair expected, int revision) =>
        HasResizeOwner(expected.Target, parent, attachment)
        && expected.Target.DesignResizeRequestRevision == revision && ResizePairIsCurrent(expected);

    private bool HasResizeOwner(Control target, Control parent, int attachment) =>
        target.Attachment == attachment && ReferenceEquals(target.Parent, parent) && ResizeEdges(target) != Edges.None
        && ReferenceEquals(target.Surface, _original.OwnSurface);

    private static void WriteResizeValue(ValueSnapshot before, ValueSnapshot after, ref int revision)
    {
        if (before.HasLiveDeclaration == after.HasLiveDeclaration && Equals(before.LiveValue, after.LiveValue)) { return; }
        revision = unchecked(revision + 1);
        if (after.HasLiveDeclaration) { after.Entry.SetValue(after.Instance, after.LiveValue); }
        else { after.Entry.Reset(after.Instance); }
    }

    private readonly record struct ResizeAnchor(Edges Edges, SizeF ParentSize);

    private readonly record struct ResizePair(ValueSnapshot Location, ValueSnapshot Size, Edges Dock)
    {
        internal Control Target => (Control)Location.Instance;
    }
}
