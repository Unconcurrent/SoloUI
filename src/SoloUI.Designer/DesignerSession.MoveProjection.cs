using System.Drawing;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private LayoutProposal ProposePrivateMove(LayoutGesture gesture, PointF position)
    {
        gesture.PrivateBasis = null;
        var ordinary = OrdinaryProposal(gesture, position);
        if (ordinary.Location == gesture.Location || gesture.PrivateClaim is not { } claim || _surface is not { } design)
        { return ordinary; }

        try { return BuildPrivateMove(gesture, ordinary, design, claim); }
        catch (Exception exception) when (exception is not ResourceUnavailableException { IsFrameworkFailure: true })
        {
            _showing.Application.Boundary.ReportCaught(exception);
            return ordinary;
        }
    }

    private LayoutProposal BuildPrivateMove(LayoutGesture gesture, LayoutProposal ordinary, DesignSurface design,
        MoveProjectionClaim claim)
    {
        if (MoveProjectionBasis.Capture(design, claim) is not { } basis) { return ordinary; }
        var request = new MoveProjectionRequest(ordinary.Location, gesture.Scale, basis.RootArranges, basis.MeasureBoundary);
        var result = claim.Project(request);
        if (!gesture.Gesture.IsActive || !CanContinueLayout(gesture) || !basis.IsCurrent()
            || result?.Seal(basis.Scope, gesture.Control) is not { } geometry) { return ordinary; }
        gesture.PrivateBasis = basis;
        return RenderedProposal(gesture, ordinary.Location, geometry);
    }

    private void PreparePrivateMove()
    {
        if (_layout is not { PrivateBasis: { } basis, Latest: { } position } gesture) { return; }
        if (!gesture.Gesture.IsActive || !CanContinueLayout(gesture))
        {
            ClearLayoutPreview();
            return;
        }
        try
        {
            if (basis.IsCurrent()) { return; }
        }
        catch (Exception exception) when (exception is not ResourceUnavailableException { IsFrameworkFailure: true })
        {
            WithdrawPrivateMove(gesture, position);
            _showing.Application.Boundary.ReportCaught(exception);
            return;
        }
        WithdrawPrivateMove(gesture, position);
    }

    private void WithdrawPrivateMove(LayoutGesture gesture, PointF position)
    {
        if (!ReferenceEquals(_layout, gesture)) { return; }
        gesture.PrivateBasis = null;
        PublishLayoutPreview(gesture, OrdinaryProposal(gesture, position));
    }
}
