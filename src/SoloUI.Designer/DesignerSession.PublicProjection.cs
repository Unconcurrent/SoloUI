using System.Drawing;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private const string _projectionUnavailable = "The Designer cannot render this layout preview. The control was not changed.";
    private bool _publicRefreshPosted;

    private void SetLayoutProjectionCallbacks()
    {
        if (_surface is not { } design) { return; }
        design.PrepareMovePaint = PrepareMovePaint;
        design.LayoutProjectionChanged = QueuePublicProjectionRefresh;
    }

    private void QueuePublicProjectionRefresh()
    {
        if (IsActive) { _showing.Root.RequestFrame(); }
        if (_publicRefreshPosted || _layout is not { HasPublicClaim: true, Latest: not null }) { return; }
        _publicRefreshPosted = true;
        _showing.Application.Dispatcher.Post(RefreshPublicProjection);
    }

    private void RefreshPublicProjection()
    {
        _publicRefreshPosted = false;
        if (_layout is not { HasPublicClaim: true, Latest: { } position } gesture) { return; }
        if (!PublicGestureIsCurrent(gesture)) { RefusePublicProjection(); return; }
        if (gesture.PublicPreview?.Basis.IsCurrent() == true) { return; }
        _showing.Frame.SettleCurrentLayout(_showing.Root);
        if (ReferenceEquals(_layout, gesture)) { UpdatePublicProjection(gesture, position); }
    }

    private void ValidatePublicProjection(LayoutGesture gesture)
    {
        if (gesture.PublicPreview is not { } preview || preview.Basis.IsCurrent()) { return; }
        if (_publicRefreshPosted && PublicGestureIsCurrent(gesture))
        {
            gesture.PublicPreview = null;
            ClearLayoutPaint();
        }
        else { RefusePublicProjection(); }
    }

    private bool PublicGestureIsCurrent(LayoutGesture gesture) =>
        gesture.PublicRegistration?.IsCurrent(_showing) == true && gesture.Gesture.IsActive && CanContinueLayout(gesture);

    private void UpdatePublicProjection(LayoutGesture gesture, PointF position)
    {
        if (ReadPublicProjection(gesture, position) is not { } preview)
        {
            if (ReferenceEquals(_layout, gesture)) { RefusePublicProjection(); }
            return;
        }
        if (!ReferenceEquals(_layout, gesture)) { return; }
        gesture.PublicPreview = preview;
        if (_status.Text == _projectionUnavailable) { _status.Text = string.Empty; }
        PublishLayoutPreview(gesture, preview.Proposal);
    }

    private PublicProjection? ReadPublicProjection(LayoutGesture gesture, PointF position)
    {
        if (!PublicGestureIsCurrent(gesture) || gesture.PublicRegistration is not { } registration || _surface is not { } design)
        {
            return null;
        }

        try
        {
            if (MoveProjectionBasis.Capture(design, registration.Owner, gesture.Control, registration.Roots,
                registration.ReadGeneration) is not { } basis) { return null; }
            var ordinary = OrdinaryProposal(gesture, position);
            var participants = Array.AsReadOnly(basis.Scope.Select(static item => item.ReadPublicState()).ToArray());
            DesignMoveGeometry? Project(PointF location, SizeF? size, bool rebase, Rectangle? expected)
            {
                var request = new DesignLayoutRequest(registration.Operation, location, size, gesture.Edges, expected, rebase,
                    gesture.Scale, basis.RootArranges, basis.MeasureBoundary, participants);
                var result = registration.Project(request);
                return PublicGestureIsCurrent(gesture) && basis.IsCurrent() ? result?.Seal(basis.Scope, gesture.Scale) : null;
            }
            var proposal = gesture.Edges == Edges.None
                ? ProjectMove(gesture, ordinary, Project(ordinary.Location, null, false, null))
                : ProposeResize(gesture, ordinary, position, (location, size, rebase, expected) =>
                    Project(location, size, rebase, expected));
            return proposal.Paint is not null ? new PublicProjection(basis, proposal) : null;
        }
        catch (Exception failure) when (failure is not ResourceUnavailableException { IsFrameworkFailure: true })
        {
            _showing.Application.Boundary.ReportCaught(failure);
            return null;
        }
    }

    private static LayoutProposal ProjectMove(LayoutGesture gesture, LayoutProposal ordinary, DesignMoveGeometry? geometry) =>
        geometry is null ? ordinary : RenderedProposal(gesture, ordinary.Location, geometry);

    private void RefusePublicProjection()
    {
        ClearLayoutPreview();
        if (IsActive) { _status.Text = _projectionUnavailable; }
    }

    private void CompletePublicProjection(LayoutGesture gesture, PointF position)
    {
        if (gesture.PublicPreview is not { } offered || !offered.Basis.IsCurrent() || !PublicGestureIsCurrent(gesture))
        {
            if (gesture.Latest.HasValue) { RefusePublicProjection(); }
            else { ClearLayoutPreview(); }
            return;
        }

        var preview = position == gesture.Latest ? offered : ReadPublicProjection(gesture, position);
        if (!ReferenceEquals(_layout, gesture)) { return; }
        ClearLayoutPreview();
        if (preview is not { } accepted || accepted.Proposal.Paint?.Geometry is not { } geometry || !accepted.Basis.IsCurrent())
        {
            RefusePublicProjection();
            return;
        }
        var before = gesture.ResizeBasis ?? ReadResizePair(gesture.Control);
        if (!TryCommitProjectedLayout(gesture, before, accepted.Proposal, geometry, accepted.Basis)) { RefusePublicProjection(); }
    }

    private static ResizePair ReadProjectedResize(ResizePair before, LayoutProposal proposal)
    {
        var location = before.Location;
        if (!Equals(location.LiveValue, proposal.Location))
        {
            location = location with { HasLiveDeclaration = true, LiveValue = proposal.Location };
        }
        var size = before.Size;
        if (proposal.ResizeSize is { } request)
        {
            size = size with { HasLiveDeclaration = true, LiveValue = request };
        }
        return before with { Location = location, Size = size };
    }

    private void PublishProjectedMove(Control control, ValueSnapshot before)
    {
        _document.Record(control, before.Member, before.Entry);
        var after = SnapshotProperty(control, nameof(Control.Location));
        RecordEdit(session => session.RestoreValue(after, before), session => session.RestoreValue(before, after));
        Select(control);
    }

    private sealed record PublicProjection(MoveProjectionBasis Basis, LayoutProposal Proposal);
}
