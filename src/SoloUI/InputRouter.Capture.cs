using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

// Pointer capture owns the original press authority until the gesture completes or is cancelled.
internal sealed partial class InputRouter
{
    private (InputOrigin Origin, Control? Holder) _leftCapturePress;
    private PointF _capturePosition;

    /// <summary>
    /// Asks for hover to be recomputed from the last real pointer position, ordered with input, after the tree, layout or a
    /// relevant state changed under a stationary pointer. Only enter and leave are delivered; no pointer move is invented.
    /// </summary>
    public void RequestHoverRefresh()
    {
        if (_refreshQueued || Capture is not null || (!_pointerInside && _hoverPath.Count == 0) || _surface.Host is not { } host)
        {
            return;
        }

        _refreshQueued = true;
        host.Input.Enqueue(new WindowInput { Kind = WindowInputKind.HoverRefresh });
    }

    // A pointer that left during capture gets its leave now, since nothing holds the hover path any more.
    private bool BeginRefresh()
    {
        if (Capture is not null || (!_pointerInside && _hoverPath.Count == 0))
        {
            return false;
        }

        _hoverRestarts = 0;
        BeginHover(PointerHitAt(_lastPointer), hoverOnly: true);
        return true;
    }

    internal bool HasPointerGesture(PointerEventArgs args) =>
        ReferenceEquals(args, _pointerArgs) && OwnsPointerGesture(args.Gesture);

    internal bool OwnsPointerGesture(int gesture) => gesture == _gesture && Capture is not null;

    internal bool IsCurrentDesignPress(DesignSurface design, PointerEventArgs args) =>
        _routeDesigner == design && _deliveredToDesigner && _phase == RoutePhase.PointerRoute &&
        _pointerKind == PointerRouteKind.Down && IsCurrent(_routeId) && HasPointerGesture(args);

    internal InputOrigin CapturedPointerPress(PointerEventArgs args) =>
        HasPointerGesture(args) ? _pressOrigin : InputOrigin.None;

    internal InputOrigin ContinuingPointerPress(PointerEventArgs args) =>
        ReferenceEquals(args, _pointerArgs) ? _pointer.ContinuingPress : InputOrigin.None;

    internal CleanupFailures SettleTransferredPress(InputOrigin press, PointerButton button, bool hasHeldButtons, bool finish,
        bool completed = true)
    {
        bool left = button == PointerButton.Left;
        if (Capture is not { } holder || press != (left ? _leftCapturePress.Origin : _pressOrigin))
        {
            return default;
        }

        var failures = left && holder == _leftCapturePress.Holder && holder.SettleCaptureButton(button)
            ? ResolveCursorCapturing() : default;
        if (finish)
        {
            if (left) { _leftCapturePress = default; }
            if (!hasHeldButtons) { failures.Add(ReleaseCaptureCapturing(completed)); }
        }
        return failures;
    }

    private CleanupFailures SettleContinuingPointerRoute(bool finish) =>
        _kind == WindowInputKind.Pointer && _pointer.ContinuingPress != InputOrigin.None
            ? _routeHost?.SettleContinuingPointerRelease(_pointer.ContinuingPress, finish) ?? default
            : default;

    private void UpdateCaptureButton()
    {
        if (_pointerKind == PointerRouteKind.Down && _pointer.Button == PointerButton.Left && Capture is { } holder)
        {
            _leftCapturePress = (_pointer.Origin, holder);
        }
        else if (_pointerKind == PointerRouteKind.Up)
        {
            if (_pointer.Button == PointerButton.Left) { _leftCapturePress = default; }
            if (Capture?.SettleCaptureButton(_pointer.Button) == true) { ResolveCursor(); }
        }
    }

    internal Control? RoutedPointerHit(PointerEventArgs args) =>
        ReferenceEquals(args, _pointerArgs) && !args.OutsideSurface ? HitTest(args.WindowPosition) : null;

    internal Control? HitPopupPointer(PointF point) => HitTest(point);

    private Control? PointerHitAt(PointF point) => _pointerInside ? HitTest(point) : null;

    // While captured, the holder is hovered only if the pointer is over both the showing and the holder.
    private void UpdateCapturedHover(Control holder) =>
        holder.SetFlags(InteractionFlags.Hovered,
            on: _pointerInside && holder.PhysicalBounds.Contains(PhysicalPoint(_pointer.Position)));

    private void SetCapture(Control control)
    {
        // The cursor resolved as capture begins is kept until release, wherever the pointer goes.
        _capturedCursor = CursorOfHitPath();
        _capturePosition = _pointer.Position;
        Capture = control;
        _gesture++;
        var failures = ForgetCandidates();

        // A drag started later in this gesture continues the press, which is the origin the system accepts for it.
        _pressOrigin = _pointer.Origin;
        _surface.Host?.Native?.SetPointerCapture(true);
        failures.ThrowIfAny();
    }

    private void ReleaseCapture(bool completed = false) => ReleaseCaptureCapturing(completed).ThrowIfAny();

    // Ends capture completely, native capture included, even when a callback throws; the failures are returned.
    private CleanupFailures ReleaseCaptureCapturing(bool completed = false, InputOrigin continuingPress = default)
    {
        RetireHistoryPress();
        // Only the release of the last button completes a gesture; every other end of capture also ends its click sequence.
        if (!completed)
        {
            ForgetClicks();
        }

        if (Capture is not { } holder)
        {
            return default;
        }

        // A release that activates has ended the press already; any other end of capture cancels it. Hover then catches up
        // with the last real pointer state in input order; after a normal release the route recomputes it itself first.
        Capture = null;
        _leftCapturePress = default;
        var retired = ++_gesture;
        if (_surface.Root is Window { ActiveDesignSurface: not null } window)
        {
            window.Invalidate(Affects.Paint);
        }
        var host = _surface.Host;
        var claimed = _claimed;
        var failures = ForgetCandidates();
        if (claimed is not null)
        {
            failures.Capture((claimed, completed), static state => state.claimed.CaptureEnded(state.completed));
        }

        failures.Add(EndHolder(holder));

        // A callback may replace the showing or gesture. Never clear capture on its successor.
        if (_gesture == retired && _surface.Host == host)
        {
            failures.Add(ResolveCursorCapturing());
            failures.Capture((Native: host?.Native, Press: continuingPress),
                static state => state.Native?.SetPointerCapture(false, state.Press));
            failures.Capture(this, static current => current.RequestHoverRefresh());
        }
        return failures;
    }
}
