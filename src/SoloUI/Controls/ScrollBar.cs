using System.Drawing;
using SoloUI.Input;
using SoloUI.Visuals;

namespace SoloUI.Controls;

// Design: ScrollBar.
// Look: ScrollBarSize thick track with no fill and a 1 px Border line on its inner edge, toward the content. Thumb
//   filled Input, 8 thick, 1 from the line side, at least 20 long, no arrows. Hover and drag use the hover and pressed
//   mixes of Input. Input, not Border, so the thumb stays visible in White. SPECIFICATION.md wins on any conflict;
//   sizes are logical units, colours are theme roles.
// Feel: Dragging the thumb keeps capture; pressing the track pages toward the pointer and repeats while held after 400
//   ms every 50 ms until the thumb reaches the pointer. Never takes focus.
/// <summary>A scroll bar: a thumb showing which part of a range is visible, moved by dragging, paging and the wheel.</summary>
/// <remarks>
/// <para>
/// <see cref="Value"/> runs from <see cref="Minimum"/> to <see cref="Maximum"/> minus <see cref="ViewportSize"/>, the part
/// in view. Dragging the thumb follows the pointer; pressing the track pages by the viewport toward the pointer and repeats
/// while held. Wheel pages use the viewport and wheel lines use <see cref="SmallChange"/>. The bar is the theme's
/// scroll bar size thick and has no arrow buttons.
/// </para>
/// <para>
/// <see cref="ValueChanged"/> is a value-entry event (section 8): its handler never runs twice at once, and when it
/// completes it runs once more if the value changed meanwhile. Changes made from code raise it too.
/// </para>
/// </remarks>
public partial class ScrollBar : Control
{
    private static readonly TimeSpan _initialPageDelay = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan _pageInterval = TimeSpan.FromMilliseconds(50);

    private readonly UITimer _repeat;
    private Orientation _orientation = Orientation.Vertical;
    private float _minimum;
    private float _maximum = _defaultMaximum;
    private float _viewportSize = _defaultViewport;
    private float _smallChange = _defaultSmallChange;
    private float _value;
    private float? _requestedValue;
    private readonly ValueChangeEvent<EventArgs> _valueChanged;
    private bool _dragging;
    private bool _paging;
    private float _grab;
    private float _pagePointer;

    private enum TrackHit { None, Thumb, Before, After }

    /// <summary>Creates a vertical scroll bar over 0 to 100 with a viewport of 10.</summary>
    public ScrollBar()
    {
        PointerFocusable = false;
        _valueChanged = new ValueChangeEvent<EventArgs>(this);
        _repeat = new UITimer(this) { Interval = _initialPageDelay };
        _repeat.Tick += (_, _) =>
        {
            _repeat.Interval = _pageInterval;
            if (ContinueDesignViewportTracking(settle: true)) { PageTowardPointer(); }
            return default;
        };
        Composition.Add(new TrackPart(this), CompositionLayer.Content);
    }

    /// <summary>Occurs when <see cref="Value"/> changes, by the user or from code.</summary>
    public event UIHandler<EventArgs>? ValueChanged
    {
        add => _valueChanged.Add(value);
        remove => _valueChanged.Remove(value);
    }

    /// <summary>Gets or sets the direction the bar scrolls in. Vertical by default.</summary>
    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown orientation.");
            }

            Set(ref _orientation, value, Affects.Measure | Affects.Paint);
        }
    }

    /// <summary>Gets or sets the start of the range. 0 by default.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a value that is not finite.</exception>
    public float Minimum
    {
        get => _minimum;
        set => SetBound(ref _minimum, Finite(value), _value);
    }

    /// <summary>Gets or sets the end of the range; a Maximum below Minimum counts as Minimum. 100 by default.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a value that is not finite.</exception>
    public float Maximum
    {
        get => _maximum;
        set => SetBound(ref _maximum, Finite(value), _value);
    }

    /// <summary>Gets or sets how much of the range is in view, which sizes the thumb and is one page. 10 by default.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a negative value or one that is not finite.</exception>
    public float ViewportSize
    {
        get => _viewportSize;
        set => SetBound(ref _viewportSize, NotNegative(value), _value);
    }

    /// <summary>Gets or sets how far one line moves, in range units, as one wheel line does. 1 by default.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a negative value or one that is not finite.</exception>
    public float SmallChange
    {
        get => _smallChange;
        set
        {
            if (Set(ref _smallChange, NotNegative(value), Affects.None)) { NoteDesignChange(step: true); }
        }
    }

    /// <summary>Gets or sets the start of the part in view, kept between Minimum and Maximum minus ViewportSize.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to a value that is not finite.</exception>
    public float Value
    {
        get { ObservePosition("read ScrollBar.Value during paint"); return _value; }
        set => SetRequestedPosition(value, value);
    }

    /// <summary>Gets or sets a framework callback run synchronously when the value changes, as a scroll view uses its bars.</summary>
    internal Action<ScrollBar>? InternalValueChanged { get; set; }

    internal bool WheelHandledByOwner { get; set; }

    internal Func<double, double>? WheelMovementByOwner { get; set; }

    internal void SetScrollRange(float extent, float viewport, float offset, float line)
    {
        Set(ref _minimum, 0, Affects.Paint);
        Set(ref _maximum, extent, Affects.Paint);
        Set(ref _viewportSize, viewport, Affects.Paint);
        Set(ref _smallChange, line, Affects.None);
        SetCurrentValue(offset, observeDesign: false);
    }

    private void SetBound(ref float field, float value, double position) =>
        SetCurrentValue(position, Set(ref field, value, Affects.Paint));

    private void SetRequestedPosition(float? request, float position)
    {
        VerifyMutable();
        if (request.HasValue) { request = Finite(request.Value); }
        bool changed = _requestedValue != request;
        _requestedValue = request;
        SetCurrentValue(position, changed);
    }

    private void SetCurrentValue(double value, bool declarationChanged = false, bool observeDesign = true)
    {
        bool changed = Set(ref _value, ClampPosition(value, _minimum, _maximum, _viewportSize), Affects.Paint);
        if (observeDesign && (declarationChanged || changed)) { NoteDesignChange(step: false); }
        if (!changed) { return; }
        InternalValueChanged?.Invoke(this);
        if (CanDeliverOwnedEvent) { _valueChanged.Raise(EventArgs.Empty); }
    }

    private float Largest => EffectiveUpper(_minimum, _maximum, _viewportSize);

    private static float EffectiveUpper(float minimum, float maximum, float viewport) => MathF.Max(minimum, maximum - viewport);

    private static float ClampPosition(double value, float minimum, float maximum, float viewport) =>
        (float)Math.Clamp(value, minimum, EffectiveUpper(minimum, maximum, viewport));

    private bool IsVertical => _orientation == Orientation.Vertical;

    private float Thickness => EffectiveTheme.Metrics.ScrollBarSize;

    private float TrackLength => IsVertical ? LocalBounds.Height : LocalBounds.Width;

    /// <summary>Gets the thumb's rectangle in local coordinates.</summary>
    internal RectangleF ThumbBounds => ReadThumbBounds(LocalBounds.Size, _minimum, _maximum, _viewportSize, _value);

    internal RectangleF ReadRangeThumb(float extent, float viewport, float offset, SizeF? track = null) =>
        ReadThumbBounds(track ?? LocalBounds.Size, 0, extent, viewport, ClampPosition(offset, 0, extent, viewport));

    private RectangleF ReadThumbBounds(SizeF track, float minimum, float maximum, float viewport, float value)
    {
        var length = IsVertical ? track.Height : track.Width;
        var range = (double)maximum - minimum;
        var thumb = range <= 0 || viewport >= range ? length : MathF.Max(20, (float)(length * (double)viewport / range));
        thumb = MathF.Min(thumb, length);
        var travel = (double)EffectiveUpper(minimum, maximum, viewport) - minimum;
        var start = travel <= 0 ? 0 : (float)((length - thumb) * ((double)value - minimum) / travel);
        return IsVertical ? new RectangleF(0, start, track.Width, thumb) : new RectangleF(start, 0, thumb, track.Height);
    }

    /// <summary>Takes the theme's scroll bar thickness across and two thicknesses along.</summary>
    /// <param name="available">The room offered.</param>
    /// <returns>The desired size.</returns>
    protected override SizeF MeasureCore(SizeF available) => ResizeNaturalSize;

    internal bool CanProjectStandaloneBar => GetType() == typeof(ScrollBar) && !WheelHandledByOwner &&
        Children.IsEmpty && CompositionIfAny?.Parts is [{ Part: TrackPart }];

    internal SizeF ResizeNaturalSize =>
        IsVertical ? new SizeF(Thickness, Thickness * 2) : new SizeF(Thickness * 2, Thickness);

    internal void PaintStandaloneResize(in PaintContext context, SizeF size)
    {
        PaintFrameBackground(context, new(PointF.Empty, size));
        PaintDesignTrack(context, size, ReadThumbBounds(size, _minimum, _maximum, _viewportSize, _value));
    }

    /// <inheritdoc/>
    protected override Cursor? CursorAt(PointF localPoint) =>
        Cursor ?? (HitTrack(Along(localPoint), ThumbBounds) == TrackHit.None ? null : Input.Cursor.Grab);

    internal override Cursor? CaptureCursor => _dragging ? Input.Cursor.Grabbing : null;

    /// <summary>Starts a thumb drag or pages toward the pointer.</summary>
    /// <param name="e">The event arguments.</param>
    /// <returns>A completed task.</returns>
    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        if (e.Button != PointerButton.Left || Surface?.Router is not { } router ||
            router.Capture != this || !router.HasPointerGesture(e))
        {
            return default;
        }

        StartTracking(e, router);
        return default;
    }

    private void StartTracking(PointerEventArgs e, InputRouter router)
    {
        var local = e.GetPosition(this);
        if (!LocalBounds.Contains(local)) { return; }
        var position = Along(local);
        var thumb = ThumbBounds;
        var hit = HitTrack(position, thumb);
        if (hit == TrackHit.Thumb)
        {
            _dragging = true;
            _grab = position - (IsVertical ? thumb.Top : thumb.Left);
            Invalidate(Affects.Paint);
            router.ResolveCursor();
        }
        else if (hit is TrackHit.Before or TrackHit.After)
        {
            // Paging repeats only while this gesture lives: a ValueChanged handler that disables, hides or detaches the
            // bar ends the gesture, and then no repeat starts.
            _paging = true;
            _pagePointer = position;
            PageTowardPointer();
            if (_paging && CanTakeInput && Surface?.Router.Capture == this && ContinueDesignViewportTracking(settle: true))
            {
                _repeat.Interval = _initialPageDelay;
                _repeat.Start();
            }
        }

        e.Handled = true;
    }

    /// <summary>Moves the thumb with the pointer while dragging, and follows the pointer while paging.</summary>
    /// <param name="e">The event arguments.</param>
    /// <returns>A completed task.</returns>
    protected override ValueTask OnPointerMove(PointerEventArgs e)
    {
        MoveTracking(e);
        return default;
    }

    private void MoveTracking(PointerEventArgs e)
    {
        var position = Along(e.GetPosition(this));
        if (_dragging)
        {
            var thumb = ThumbBounds;
            var free = TrackLength - (IsVertical ? thumb.Height : thumb.Width);
            SetCurrentValue(free <= 0 ? _minimum : _minimum + ((position - _grab) / (double)free * ((double)Largest - _minimum)));
            e.Handled = true;
        }
        else if (_paging)
        {
            _pagePointer = position;
            e.Handled = true;
        }
    }

    /// <summary>Ends a thumb drag or paging when the left button that started it is released.</summary>
    /// <param name="e">The event arguments.</param>
    /// <returns>A completed task.</returns>
    protected override ValueTask OnPointerUp(PointerEventArgs e)
    {
        SettleCaptureButton(e.Button);
        return default;
    }

    internal override bool SettleCaptureButton(PointerButton button)
    {
        if (button != PointerButton.Left || (!_dragging && !_paging)) { return false; }
        bool hadGrip = _dragging;
        EndTracking();
        return hadGrip;
    }

    /// <summary>Scrolls by the wheel along the bar, leaving what it cannot scroll to the controls above.</summary>
    /// <param name="e">The event arguments.</param>
    /// <returns>A completed task.</returns>
    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        if (WheelHandledByOwner) { return default; }

        var amount = IsVertical ? e.DeltaY : e.DeltaX;
        if (amount == 0)
        {
            return default;
        }

        // Precise logical pixels convert to the bar's range units through its line step.
        var unit = e.IsPrecise ? _smallChange / EffectiveTheme.Metrics.RowHeight : e.UnitSize(_smallChange, _viewportSize);
        if (unit <= 0)
        {
            return default;
        }

        double wanted = amount * (double)unit;
        if (WheelMovementByOwner is { } move)
        {
            var left = Scroll.Remaining(amount, wanted, move(wanted), unit);
            e.ConsumeScroll(IsVertical ? e.DeltaX : left, IsVertical ? left : e.DeltaY);
            return default;
        }

        double before = _value;
        double target = Math.Clamp(before + wanted, _minimum, Largest);
        SetCurrentValue(target);
        var remaining = Scroll.Remaining(amount, wanted, (float)target - before, unit);
        e.ConsumeScroll(IsVertical ? e.DeltaX : remaining, IsVertical ? remaining : e.DeltaY);
        if (e.Unit != WheelUnit.Pages && MathF.Abs(remaining) < 1e-4f)
        {
            e.Consume(IsVertical ? e.DeltaX : 0, IsVertical ? 0 : e.DeltaY);
        }
        return default;
    }

    /// <summary>Ends dragging and paging whenever the gesture ends, by release, loss, cancellation or transfer.</summary>
    internal override void CaptureEnded() => EndTracking();

    /// <summary>Stops paging, as the bar's disposal requires.</summary>
    private protected override CleanupFailures ReleaseFrameworkState()
    {
        WheelMovementByOwner = null;
        EndTracking();
        return base.ReleaseFrameworkState();
    }

    private static float Finite(float value) =>
        float.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "The value must be finite.");

    private static float NotNegative(float value) =>
        float.IsFinite(value) && value >= 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "The value must be finite and not negative.");

    private float Along(PointF point) => IsVertical ? point.Y : point.X;

    private long _touchThumb;
    private float _touchGrab;

    /// <inheritdoc/>
    protected override TouchGestures SupportedTouchGestures => TouchGestures.Drag;

    /// <inheritdoc/>
    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        if (gesture.Kind != TouchGestures.Drag) { return; }
        if (gesture.Phase is TouchGesturePhase.Completed or TouchGesturePhase.Cancelled && _touchThumb == gesture.ContactId)
        {
            _touchThumb = 0;
            return;
        }
        if (_dragging || _paging) { return; }
        float position = Along(new(gesture.Position.X - WindowOrigin.X, gesture.Position.Y - WindowOrigin.Y));
        var thumb = ThumbBounds;
        if (gesture.Phase == TouchGesturePhase.Started && _touchThumb == 0)
        {
            switch (HitTrack(position, thumb))
            {
                case TrackHit.Thumb:
                    _touchThumb = gesture.ContactId;
                    _touchGrab = position - (IsVertical ? thumb.Top : thumb.Left);
                    break;
                case TrackHit.Before: SetCurrentValue((double)_value - _viewportSize); break;
                case TrackHit.After: SetCurrentValue((double)_value + _viewportSize); break;
            }
        }
        if (_touchThumb != gesture.ContactId) { return; }
        if (gesture.Phase == TouchGesturePhase.Updated)
        {
            var free = TrackLength - (IsVertical ? thumb.Height : thumb.Width);
            SetCurrentValue(free <= 0 ? _minimum : _minimum + ((position - _touchGrab) / (double)free * ((double)Largest - _minimum)));
        }
    }

    private TrackHit HitTrack(float position, RectangleF thumb)
    {
        if (Largest <= _minimum) { return TrackHit.None; }
        float start = IsVertical ? thumb.Top : thumb.Left;
        float end = IsVertical ? thumb.Bottom : thumb.Right;
        if (position < start) { return _viewportSize > 0 && _value > _minimum ? TrackHit.Before : TrackHit.None; }
        if (position >= end) { return _viewportSize > 0 && _value < Largest ? TrackHit.After : TrackHit.None; }
        return TrackLength > (IsVertical ? thumb.Height : thumb.Width) ? TrackHit.Thumb : TrackHit.None;
    }

    private void EndTracking()
    {
        _designViewportTracking = null;
        bool repaint = _dragging && CanDeliverOwnedEvent;
        _dragging = false;
        _paging = false;
        _repeat.Stop();
        if (repaint) { Invalidate(Affects.Paint); }
    }

    // Pages by the viewport toward the pointer, stopping once the thumb reaches it or the gesture ended.
    private void PageTowardPointer()
    {
        if (!_paging || !CanTakeInput)
        {
            EndTracking();
            return;
        }

        switch (HitTrack(_pagePointer, ThumbBounds))
        {
            case TrackHit.Before: SetCurrentValue((double)_value - _viewportSize); break;
            case TrackHit.After: SetCurrentValue((double)_value + _viewportSize); break;
            default: _repeat.Stop(); break;
        }
    }

    private sealed class TrackPart(ScrollBar bar) : VisualPart
    {
        public override SizeF Measure(SizeF available) => SizeF.Empty;

        public override void Arrange(RectangleF bounds) { }

        public override void Paint(in PaintContext context)
        {
            var projected = (bar.Parent as TableView)?.ReadToolboxTrack(bar);
            if (projected is { } track && track.Bounds != bar.PhysicalBounds)
            {
                bar.PaintToolboxTrack(context, track.Bounds, track.LogicalSize(context.Canvas.Scale), track.Thumb);
                return;
            }
            bar.PaintDesignTrack(context, bar.LocalBounds.Size, projected?.Thumb ?? bar.ThumbBounds);
        }
    }

    internal virtual void PaintDesignTrack(in PaintContext context, in SizeF area, in RectangleF thumb)
    {
        PreparedPrimitives.Commands marks = default;
        PrepareTrack(ref marks, context.Theme, context.State, in area, in thumb);
        marks.Paint(context);
    }

    internal void PaintToolboxTrack(in PaintContext context, in Rectangle track, in SizeF size, in RectangleF thumb)
    {
        using var clip = context.Canvas.ClipAtPhysical(in track);
        PreparedPrimitives.Commands marks = default;
        PrepareTrack(ref marks, context.Theme, VisualState, in size, in thumb);
        marks.Paint(context);
    }

    private void PrepareTrack(ref PreparedPrimitives.Commands marks, Theme theme, VisualState state,
        in SizeF area, in RectangleF thumb)
    {
        float border = theme.Metrics.BorderWidth;
        bool vertical = IsVertical;
        RectangleF edge = vertical ? new(0, 0, border, area.Height) : new(0, 0, area.Width, border);
        float cross = Math.Max(0, (vertical ? area.Width : area.Height) - border - 1);
        RectangleF inset = vertical ? new(border, thumb.Y, cross, thumb.Height) : new(thumb.X, border, thumb.Width, cross);
        if (_dragging && state != VisualState.Disabled) { state = VisualState.Pressed; }
        marks.Box(edge, theme.Border);
        marks.Box(inset, theme.StateColor(theme.Input, state));
    }
}
