using System.Drawing;
using SoloUI.Input;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class InputRouter
{
    [ThreadStatic]
    private static InputRouter? _executingRouter;

    [ThreadStatic]
    private static int _executingRoute;

    internal InputOrigin ImplicitOrigin =>
        _executingRouter == this && IsCurrent(_executingRoute) && _routeDesigner is null ? RoutedOrigin : InputOrigin.None;

    // An awaited default action still routes its own original input. A kinetic scroll confers no authority.
    internal InputOrigin RoutedOrigin
    {
        get
        {
            if (_kind == WindowInputKind.NativeAction) { return _nativeOrigin; }
            if (_deliveringTouch) { return _touchOrigin; }
            return _phase switch
            {
                RoutePhase.PointerTarget or RoutePhase.PointerRoute or RoutePhase.PointerDefaults or RoutePhase.PointerFinish
                    => _pointer.Origin,
                RoutePhase.KeyRoute or RoutePhase.KeyDefaults or RoutePhase.KeyFinish => _key.Origin,
                _ => InputOrigin.None,
            };
        }
    }

    /// <summary>Ends presses and kinetic movement without activating, as deactivation requires, and releases capture.</summary>
    public CleanupFailures CancelPresses()
    {
        CancelScrollMomentum();
        var failures = _surface.EndKeyGestures();
        failures.Add(RetireTouches(null));
        failures.Add(ReleaseCaptureCapturing());
        return failures;
    }

    internal InvocationContext CaptureInvocation(Control presenter, InvocationKind kind, RectangleF? anchor = null) =>
        new(presenter, anchor ?? new RectangleF(presenter.WindowOrigin, presenter.LocalBounds.Size),
            kind, Stamp with { Attachment = presenter.Attachment });

    internal ExecutionScope EnterExecution(int route) => new(this, route);

    // This scope surrounds a synchronous call only. An async consumer carries InvocationContext through its own await.
    internal readonly struct ExecutionScope : IDisposable
    {
        private readonly InputRouter? _previousRouter;
        private readonly int _previousRoute;

        internal ExecutionScope(InputRouter router, int route)
        {
            _previousRouter = _executingRouter;
            _previousRoute = _executingRoute;
            _executingRouter = router;
            _executingRoute = route;
        }

        public void Dispose()
        {
            _executingRouter = _previousRouter;
            _executingRoute = _previousRoute;
        }
    }

    internal CleanupFailures RetireInputMode(bool enteringDesign)
    {
        CancelScrollMomentum();
        var former = _routeId++;
        var failures = default(CleanupFailures);
        if (_surface.Root is Window && _surface.Host is { } showing) { failures.Add(showing.RetireHistoryInput()); }
        if (enteringDesign && _surface.Host is { } host)
        {
            failures.Capture((host, _dragSession), static state => state.host.EnterDesignerDragMode(state._dragSession));
        }

        if (_phase != RoutePhase.Done)
        {
            // The handler still owns the old arguments while its task completes.
            _pointerArgs = new PointerEventArgs(_surface.Root);
            _wheelArgs = new WheelEventArgs();
            _keyArgs = new KeyEventArgs();
            _dragArgs = new DragEventArgs(_surface.Root);
            _points = new PointF[_points.Length];
            failures.Add(EndRouteCapturing(failed: true, retiringInputMode: true));
        }

        _routeHost?.ReleaseRoute(former);
        failures.Add(RetireTouches(root: null));
        failures.Add(CancelPresses());
        return failures;
    }
}
