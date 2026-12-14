using System.Drawing;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private const float _moveSnapDistance = 6f;

    private Point SnapMoveShift(LayoutGesture gesture, Point shift)
    {
        float tolerance = _moveSnapDistance * gesture.Scale;
        var horizontal = new SnapAxis(tolerance);
        var vertical = new SnapAxis(tolerance);
        var bounds = gesture.Physical;
        foreach (var peer in gesture.Parent.PublicChildren)
        {
            if (ReferenceEquals(peer, gesture.Control) || !peer.IsVisibleInTree || !_document.IsIncluded(peer)) { continue; }
            var target = peer.PhysicalBounds;
            if (target.Width <= 0 || target.Height <= 0 || WindowFrame.ClipOf(peer) != target) { continue; }

            horizontal.Consider((long)target.Left - bounds.Left - shift.X, leading: true);
            horizontal.Consider((long)target.Right - bounds.Right - shift.X, leading: false);
            vertical.Consider((long)target.Top - bounds.Top - shift.Y, leading: true);
            vertical.Consider((long)target.Bottom - bounds.Bottom - shift.Y, leading: false);
        }

        return new(shift.X + horizontal.Correction, shift.Y + vertical.Correction);
    }

    private static LayoutProposal? ProposeSnappedMove(LayoutGesture gesture, Point shift)
    {
        if (TranslateMove(gesture, shift) is { } translated) { return translated; }

        var scale = gesture.Scale;
        var location = new PointF(
            (float)(gesture.Location.X + shift.X / (double)scale),
            (float)(gesture.Location.Y + shift.Y / (double)scale));
        gesture.Projection ??= new();
        if (gesture.Projection.Build(gesture.Control, location) is not { } geometry) { return null; }

        var bounds = geometry.Bounds(gesture.Control);
        return bounds.Size == gesture.Physical.Size && bounds.X == (long)gesture.Physical.X + shift.X &&
            bounds.Y == (long)gesture.Physical.Y + shift.Y ? RenderedProposal(gesture, location, geometry) : null;
    }

    private struct SnapAxis(float tolerance)
    {
        private long _distance = long.MaxValue;
        private bool _leading;

        internal int Correction { get; private set; }

        internal void Consider(long correction, bool leading)
        {
            long distance = Math.Abs(correction);
            if (distance > tolerance || distance > _distance || distance == _distance && (!leading || _leading)) { return; }
            _distance = distance;
            _leading = leading;
            Correction = (int)correction;
        }
    }
}
