using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private float _touchZoomStart;
    private long _touchSelection;
    private long _touchMouseContact;
    private int _touchMouseTransportRevision;

    /// <inheritdoc/>
    protected override TouchGestures SupportedTouchGestures =>
        TouchGestures.Tap | TouchGestures.Hold | TouchGestures.Pan | TouchGestures.Pinch | TouchGestures.Magnify;

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        var point = new PointF(gesture.Position.X - WindowOrigin.X, gesture.Position.Y - WindowOrigin.Y);
        if (gesture.Kind is TouchGestures.Pinch or TouchGestures.Magnify)
        {
            UpdateTouchZoom(in gesture, point);
            return;
        }
        if (gesture.Kind == TouchGestures.Tap)
        {
            RouteTouchTap(in gesture, point);
            return;
        }
        if (gesture.Kind != TouchGestures.Hold) { return; }
        if (gesture.Phase == TouchGesturePhase.Started && _touchSelection == 0 && GridBounds.Contains(point) &&
            !CanReportMouseAt(point, KeyModifiers.None))
        {
            ReleaseSynchronizedOutput();
            FocusTerminal();
            EndSelectionGesture();
            var hit = ReadPoint(point);
            _touchSelection = gesture.ContactId;
            _anchor = _extent = hit;
            MarkSelection();
            RefreshPaint();
        }
        if (gesture.ContactId != _touchSelection) { return; }
        if (gesture.Phase == TouchGesturePhase.Updated) { ContinueSelection(point); }
        if (gesture.Phase is TouchGesturePhase.Completed or TouchGesturePhase.Cancelled) { _touchSelection = 0; }
    }

    private void RouteTouchTap(in TouchGesture gesture, PointF point)
    {
        if (gesture.Phase == TouchGesturePhase.Started)
        {
            if (_touchMouseContact == 0 && CanReportMouseAt(point, KeyModifiers.None)) { _touchMouseContact = gesture.ContactId; }
            return;
        }
        if (gesture.Phase is not (TouchGesturePhase.Completed or TouchGesturePhase.Cancelled)) { return; }
        bool admitted = _touchMouseContact == gesture.ContactId;
        if (admitted) { _touchMouseContact = 0; }
        if (gesture.Phase != TouchGesturePhase.Completed || !GridBounds.Contains(point)) { return; }

        var host = Surface?.Host;
        int attachment = Attachment;
        int revision = _touchMouseTransportRevision;
        FocusTerminal();
        if (!admitted || host is null || !TouchMouseRouteIsCurrent(host, attachment, revision) ||
            !CanReportMouseAt(point, KeyModifiers.None) || EncodeMouse(point, 0, release: false) is not { } down)
        {
            return;
        }
        var up = _parser.MouseMode == 9 ? null : EncodeMouse(point, 0, release: true);
        var bytes = up is null ? down : [.. down, .. up];
        host.Application.Dispatcher.Post(() => TouchMouseRouteIsCurrent(host, attachment, revision)
            ? SendUserInput(bytes) : default);
    }

    private bool TouchMouseRouteIsCurrent(WindowHost host, int attachment, int revision) =>
        !host.IsRetiring && Surface?.Host == host && Attachment == attachment &&
        _touchMouseTransportRevision == revision;

    private void RetireTouchMouseTransport()
    {
        _touchMouseContact = 0;
        _touchMouseTransportRevision++;
    }

    /// <summary>Adjusts the pane by whole font points requested by a zoom gesture.</summary>
    protected virtual void ZoomFromTouch(int points) => Zoom(points);

    internal override bool SupportsTouchPanMomentum => true;

    internal override PointF ConsumeTouchPan(PointF amount)
    {
        if (amount.Y == 0) { return amount; }
        ReleaseSynchronizedOutput();
        float before = _viewport.Offset.Y;
        SetViewportOffset(before + amount.Y);
        return new(amount.X, amount.Y - (_viewport.Offset.Y - before));
    }

    private void UpdateTouchZoom(in TouchGesture gesture, PointF point)
    {
        if (gesture.Phase == TouchGesturePhase.Started)
        {
            _touchZoomStart = GridBounds.Contains(point) ? _fontSize : 0;
        }
        if (gesture.Phase == TouchGesturePhase.Updated && _touchZoomStart > 0 && float.IsFinite(gesture.Scale))
        {
            int delta = (int)MathF.Round(Math.Clamp(_touchZoomStart * gesture.Scale, 8, 48) - _fontSize);
            if (delta != 0) { ZoomFromTouch(delta); }
        }
    }
}
