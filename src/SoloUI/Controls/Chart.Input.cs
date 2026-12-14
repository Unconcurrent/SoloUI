using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

public abstract partial class ChartControl
{
    private ChartPointKey? _pressed;
    private int _pressGesture;
    private (long Contact, ChartPointKey Key)? _touchPoint;
    private float _lastTouchScale;

    /// <inheritdoc/>
    protected override TouchGestures SupportedTouchGestures =>
        (_options.PointInteraction ? TouchGestures.Tap : TouchGestures.None) |
        (_options.PanAndZoom ? TouchGestures.Pan | TouchGestures.Pinch | TouchGestures.Magnify : TouchGestures.None);

    internal override TouchGestures TouchGesturesAt(PointF local) =>
        _presentation.PlotBounds.Contains(local) ? DirectTouchGestures : TouchGestures.None;

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        var origin = WindowOrigin;
        var point = new PointF(gesture.Position.X - origin.X, gesture.Position.Y - origin.Y);
        if (gesture.Kind == TouchGestures.Tap)
        {
            RoutePointTouch(in gesture, point);
            return;
        }
        if (gesture.Kind is not (TouchGestures.Pinch or TouchGestures.Magnify)) { return; }
        if (gesture.Phase == TouchGesturePhase.Started)
        {
            _lastTouchScale = _presentation.PlotBounds.Contains(point) ? 1 : 0;
            return;
        }
        if (gesture.Phase != TouchGesturePhase.Updated || _lastTouchScale <= 0 || gesture.Scale <= 0) { return; }
        ZoomAt(point, _lastTouchScale / gesture.Scale);
        _lastTouchScale = gesture.Scale;
        if (gesture.Delta != PointF.Empty) { PanPlot(gesture.Delta); }
    }

    private void RoutePointTouch(in TouchGesture gesture, PointF point)
    {
        if (gesture.Phase == TouchGesturePhase.Started)
        {
            if (_touchPoint is not null || !_options.PointInteraction) { return; }
            EnsureGeometry();
            if (_presentation.Geometry.Hit(point) is { } hit) { _touchPoint = (gesture.ContactId, hit.Key); }
            return;
        }
        if (_touchPoint is not { } press || press.Contact != gesture.ContactId ||
            gesture.Phase is not (TouchGesturePhase.Completed or TouchGesturePhase.Cancelled)) { return; }
        _touchPoint = null;
        if (gesture.Phase != TouchGesturePhase.Completed || !_options.PointInteraction || Surface?.Host is not { } host) { return; }
        EnsureGeometry();
        if (_presentation.Geometry.Hit(point) is not { } mark || mark.Key != press.Key) { return; }
        _ = Focus();
        if (CanTakeInput && Surface?.Host == host)
        {
            var invocation = host.Root.Router.CaptureInvocation(this, InvocationKind.Touch);
            host.Application.Boundary.Observe(Activate(mark, invocation));
        }
    }

    internal override PointF ConsumeTouchPan(PointF amount) => PanPlot(new(-amount.X, -amount.Y)) ? PointF.Empty : amount;

    /// <inheritdoc/>
    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        if (e.Button == PointerButton.Left && _options.PointInteraction && Surface?.Router.Capture == this)
        {
            EnsureGeometry();
            _pressed = _presentation.Geometry.Hit(e.GetPosition(this))?.Key;
            _pressGesture = e.Gesture;
        }
        return default;
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerMove(PointerEventArgs e)
    {
        PointF position = e.GetPosition(this);
        if (!_pan.Active)
        {
            EnsureGeometry();
            _pointer = position;
            SetHover(_options.PointInteraction ? _presentation.Geometry.Hit(position) : null);
        }
        return default;
    }

    /// <inheritdoc/>
    protected override ValueTask OnPointerUp(PointerEventArgs e)
    {
        if (e.Button != PointerButton.Left) { return default; }
        var router = Surface?.Router;
        bool overPlot = router?.RoutedPointerHit(e) == this;
        bool panned = _pan.Active;
        _pan.Cancel();
        if (panned)
        {
            EnsureGeometry();
            PointF position = e.GetPosition(this);
            _pointer = overPlot ? position : null;
            SetHover(overPlot && _options.PointInteraction ? _presentation.Geometry.Hit(position) : null);
        }
        var pressed = _pressed;
        _pressed = null;
        if (pressed is null || e.Gesture != _pressGesture || router?.Capture != this || !overPlot) { return default; }
        EnsureGeometry();
        if (_presentation.Geometry.Hit(e.GetPosition(this)) is not { } mark || mark.Key != pressed) { return default; }
        e.Handled = true;
        return Activate(mark, e.Invocation);
    }

    /// <inheritdoc/>
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        if (!HasKeyboardFocus || !_options.PointInteraction || e.Modifiers != KeyModifiers.None) { return default; }
        EnsureGeometry();
        switch (e.Key)
        {
            case Key.Left or Key.Up:
                MovePointFocus(-1);
                break;
            case Key.Right or Key.Down:
                MovePointFocus(1);
                break;
            case Key.Escape when _selected.HasValue:
                SelectPoint(null);
                break;
            case Key.Enter or Key.Space when _presentation.Geometry.NavigableCount > 0:
                e.Handled = true;
                if (!e.IsRepeat) { return Activate(CurrentFocusMark(), e.Invocation); }
                return default;
            default:
                return default;
        }
        e.Handled = true;
        return default;
    }

    /// <inheritdoc/>
    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        if (!_options.PanAndZoom || _plot.Domain is null || e.IsInertial
            || e.Modifiers != _options.ZoomModifiers || e.DeltaY == 0)
        {
            return default;
        }
        var origin = WindowOrigin;
        var point = new PointF(e.WindowPosition.X - origin.X, e.WindowPosition.Y - origin.Y);
        if (!_presentation.PlotBounds.Contains(point)) { return default; }
        double unit = e.UnitSize(1, 5);
        if (e.IsPrecise) { unit = 0.04; }
        double factor = Math.Exp(Math.Clamp(e.DeltaY * unit * 0.16, -8, 8));
        if (ZoomAt(point, factor)) { e.Consume(e.DeltaX, 0); }
        return default;
    }

    private bool ZoomAt(PointF point, double factor)
    {
        if (!_options.PanAndZoom || _plot.Domain is null ||
            _presentation.PlotBounds.Width <= 0 || _presentation.PlotBounds.Height <= 0) { return false; }
        EnsureGeometry();
        var (domain, value) = ViewportFractions(point);
        var (first, last) = Zoom(_viewport.DomainStart, _viewport.DomainEnd, domain, factor);
        var (low, high) = Zoom(_viewport.ValueStart, _viewport.ValueEnd, value, factor);
        ChartViewport next = new(first, last, low, high);
        if (next == _viewport) { return false; }
        SetViewport(next);
        return true;
    }

    private bool PanPlot(PointF delta)
    {
        if (!_options.PanAndZoom || _plot.Domain is null || _viewport == ChartViewport.Full ||
            _presentation.PlotBounds.Width <= 0 || _presentation.PlotBounds.Height <= 0) { return false; }
        EnsureGeometry();
        var start = ViewportFractions(_presentation.PlotBounds.Location);
        var end = ViewportFractions(new(_presentation.PlotBounds.Left + delta.X, _presentation.PlotBounds.Top + delta.Y));
        var (domain, domainEnd) = Slide(_viewport.DomainStart, _viewport.DomainEnd, start.Domain - end.Domain);
        var (value, valueEnd) = Slide(_viewport.ValueStart, _viewport.ValueEnd, start.Value - end.Value);
        ChartViewport next = new(domain, domainEnd, value, valueEnd);
        if (next == _viewport) { return false; }
        SetViewport(next);
        return true;
    }

    private static (double Start, double End) Slide(double start, double end, double delta)
    {
        double span = end - start;
        return Place(start + (delta * span), span);
    }

    internal override void CaptureEnded()
    {
        _pressed = null;
        _pan.Cancel();
    }

    internal override void FocusLeft()
    {
        DamageFocus();
        _focused = null;
        _pressed = null;
        _pan.Cancel();
        _pointer = null;
        SetHover(null);
    }

    /// <inheritdoc/>
    protected override void OnDetached(Window window)
    {
        _pointer = null;
        _hover = null;
        _presentation.ClearReadout();
        _resizePresentation?.ClearReadout();
        _pressed = null;
        _focused = null;
        _pan.Cancel();
        base.OnDetached(window);
    }

    private ValueTask LeavePlot(object sender, PointerEventArgs e)
    {
        _pointer = null;
        SetHover(null);
        return default;
    }

    private ValueTask Activate(ChartMark mark, InvocationContext invocation)
    {
        SetFocusedPoint(mark.Key);
        SelectPoint(mark.Key);
        return CanTakeInput && SelectedPoint == mark.Key && IsEligible(mark.Key)
            ? _pointActivated.InvokeAsync(new(mark.Key, mark.Value, invocation)) : default;
    }

    private ChartMark CurrentFocusMark() =>
        _presentation.FocusMark(_focused);

    private void MovePointFocus(int step)
    {
        int count = _presentation.Geometry.NavigableCount;
        if (count == 0) { return; }
        int current = _focused is { } key ? _presentation.Geometry.NavigationIndex(key) : -1;
        int next = current < 0 ? (step > 0 ? 0 : count - 1) : Math.Clamp(current + step, 0, count - 1);
        SetFocusedPoint(_presentation.Geometry.Navigate(next).Key);
    }

    private void SetFocusedPoint(ChartPointKey key)
    {
        if (_focused == key) { return; }
        DamageFocus();
        _focused = key;
        DamageFocus();
    }

    private void SetHover(ChartMark? mark)
    {
        if (_hover?.Key == mark?.Key) { return; }
        _hover = mark;
        PrepareReadout();
        DamageLocal(_presentation.ReadoutBounds);
    }

    private void DamageFocus()
    {
        if (_presentation.Geometry.NavigableCount > 0) { DamageLocal(_presentation.Geometry.MarkStateBounds(CurrentFocusMark())); }
        else { DamageLocal(_presentation.PlotBounds); }
    }

    private void DamageMark(ChartPointKey? key)
    {
        if (key is { } current && _presentation.Geometry.TryMark(current, out var mark))
        {
            DamageLocal(_presentation.Geometry.MarkStateBounds(mark));
        }
    }

    private void DamageLocal(RectangleF bounds)
    {
        if (bounds.IsEmpty || Surface is not { } surface) { return; }
        float scale = surface.Scale;
        int left = PhysicalBounds.Left;
        int top = PhysicalBounds.Top;
        surface.AddDamage(Rectangle.FromLTRB(
            LayoutRounding.RoundPhysical(left + (bounds.Left * (double)scale)),
            LayoutRounding.RoundPhysical(top + (bounds.Top * (double)scale)),
            LayoutRounding.RoundPhysical(left + (bounds.Right * (double)scale)),
            LayoutRounding.RoundPhysical(top + (bounds.Bottom * (double)scale))));
        surface.RequestFrame();
    }

    private (double Domain, double Value) ViewportFractions(PointF point)
    {
        double x = (point.X - _presentation.PlotBounds.Left) / _presentation.PlotBounds.Width;
        double y = (point.Y - _presentation.PlotBounds.Top) / _presentation.PlotBounds.Height;
        bool horizontal = _presentation.Geometry.Projection.Horizontal;
        double domain = horizontal ? y : x;
        double value = horizontal ? x : 1 - y;
        return (_options.DomainAxis.Reversed ? 1 - domain : domain, _options.ValueAxis.Reversed ? 1 - value : value);
    }

    private static (double Start, double End) Zoom(double start, double end, double origin, double factor)
    {
        double span = end - start;
        double size = Math.Clamp(span * factor, 0.0001, 1);
        return Math.Abs(size - span) < 1e-15 ? (start, end) : Place(start + ((span - size) * origin), size);
    }

    private static (double Start, double End) Place(double start, double length)
    {
        start = Math.Clamp(start, 0, 1 - length);
        return (start, start + length);
    }

    private sealed class PanBehavior(ChartControl chart) : DragBehavior
    {
        private ChartViewport _initial;
        private (double Domain, double Value) _start;
        private bool _armed;

        internal bool Active { get; private set; }

        internal void Cancel() => Active = _armed = false;

        protected override ValueTask OnPointerAsync(PointerRouteKind kind, PointerEventArgs args)
        {
            if (kind == PointerRouteKind.Down && args.Button == PointerButton.Left && chart._options.PanAndZoom
                && chart._plot.Domain is not null && chart._presentation.PlotBounds.Contains(args.GetPosition(chart)))
            {
                _initial = chart._viewport;
                if (_initial != ChartViewport.Full && RegisterDrag(args))
                {
                    chart.EnsureGeometry();
                    _start = chart.ViewportFractions(args.GetPosition(chart));
                    _armed = true;
                }
            }
            else if (kind == PointerRouteKind.Move && Active && (args.Buttons & PointerButtons.Left) != 0)
            {
                PanTo(args);
            }
            else if (kind == PointerRouteKind.Up && args.Button == PointerButton.Left) { Cancel(); }
            return default;
        }

        protected override void OnDragThreshold(PointerEventArgs move)
        {
            if (!_armed || (move.Buttons & PointerButtons.Left) == 0 || !TryClaimDrag(move)) { return; }
            Active = true;
            chart._pressed = null;
            chart._pointer = null;
            chart.SetHover(null);
            PanTo(move);
        }

        protected override void OnDragEnded(bool completed) => Cancel();

        private void PanTo(PointerEventArgs move)
        {
            var (domain, value) = chart.ViewportFractions(move.GetPosition(chart));
            var (start, end) = Slide(_initial.DomainStart, _initial.DomainEnd, _start.Domain - domain);
            var (low, high) = Slide(_initial.ValueStart, _initial.ValueEnd, _start.Value - value);
            chart.SetViewport(new(start, end, low, high));
            move.Handled = true;
        }

    }
}
