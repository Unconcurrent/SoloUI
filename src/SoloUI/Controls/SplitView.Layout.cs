using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <content>Layout: sharing the length between the panes and the splitter, and the resize rule of <see cref="FixedPane"/>.</content>
public partial class SplitView
{
    /// <summary>Measures the shown panes side by side or stacked, with the splitter between them.</summary>
    /// <param name="available">The room for content and padding.</param>
    /// <returns>The panes and splitter plus padding.</returns>
    protected override SizeF MeasureCore(SizeF available) => MeasureSplit(available, static (child, offer) => child.Measure(offer));

    internal SizeF MeasureSplit(SizeF available, Func<Control, SizeF, SizeF> measure)
    {
        var padding = Padding;
        var room = padding.Inset(available);
        if (!_firstPane.IsShown || !_secondPane.IsShown)
        {
            var only = SingleShownPane;
            measure(only == _firstPane ? _secondPane : _firstPane, SizeF.Empty);
            measure(_splitter, SizeF.Empty);
            var size = only is null ? SizeF.Empty : measure(only, room);
            return padding.Outset(size);
        }

        var (firstAlong, secondAlong, across, thickness) = ResolvePaneMeasure(room);
        var first = measure(_firstPane, Axis(firstAlong, across));
        var second = measure(_secondPane, Axis(secondAlong, across));
        measure(_splitter, Axis(thickness, across));
        var total = (float)Math.Min(float.MaxValue, (double)Along(first) + thickness + Along(second));
        var widest = MathF.Max(Across(first), Across(second));
        var content = Axis(total, widest);
        return padding.Outset(content);
    }

    internal override bool HasWidthDependentHeight =>
        SingleShownPane?.HasWidthDependentAutoHeight ??
        (IsHorizontal && (_firstPane.HasWidthDependentAutoHeight || _secondPane.HasWidthDependentAutoHeight));

    internal override float HeightForArrangedWidth(float width, float measuredHeight) =>
        HeightForSplitWidth(width, measuredHeight, static (child, x, room) => child.HeightForSlotWidth(x, room, child.DesiredSize.Height));

    internal float HeightForSplitWidth(float width, float measuredHeight, Func<Control, float, float, float> exact)
    {
        var padding = Padding;
        var room = padding.Inset(new SizeF(width, 0));
        var origin = new PointF(padding.Left, padding.Top);
        float height;
        if (SingleShownPane is { } only)
        {
            height = exact(only, origin.X, room.Width);
        }
        else if (IsHorizontal && _firstPane.IsShown && _secondPane.IsShown)
        {
            var slots = ReadPanePlacement(room, origin);
            height = Math.Max(exact(_firstPane, slots.First.X, slots.First.Width),
                exact(_secondPane, slots.Second.X, slots.Second.Width));
        }
        else
        {
            return measuredHeight;
        }

        return ProjectedDesiredSize(padding.Outset(new SizeF(room.Width, height))).Height;
    }

    private (float First, float Second, float Across, float Thickness) ResolvePaneMeasure(SizeF room)
    {
        var thickness = SplitterThickness;
        var along = Along(room);
        var across = Across(room);
        var requested = _fixedPane == FixedPane.None && _splitterIntent.Settled ? _position : _splitterIntent.Value;
        var first = float.IsFinite(along) && _fixedPane == FixedPane.None
            ? MathF.Max(0, PreferredPosition(MathF.Max(0, along - thickness)))
            : float.IsNaN(requested) ? (float.IsFinite(along) ? MathF.Max(0, along - thickness) / 2 : along)
            : MathF.Max(0, requested);
        var second = float.IsFinite(along) ? MathF.Max(0, along - thickness - first) : along;
        return (first, second, across, thickness);
    }

    /// <summary>Places the panes and the splitter at the position, after the resize rule and the minimum sizes.</summary>
    /// <param name="size">The split view's size.</param>
    protected override void ArrangeCore(SizeF size)
    {
        var padding = Padding;
        var room = padding.Inset(size);
        var origin = new PointF(padding.Left, padding.Top);
        if (!_firstPane.IsShown || !_secondPane.IsShown)
        {
            // A pane without shown content gives the whole area to the other, and the splitter is hidden.
            // Hiding the splitter goes through the framework's visibility, which ends its capture and moves focus away.
            var only = SingleShownPane;
            (only == _firstPane ? _secondPane : _firstPane).ArrangeExact(new RectangleF(origin, SizeF.Empty));
            _splitter.Visible = false;
            _splitter.ArrangeExact(new RectangleF(origin, SizeF.Empty));
            only?.ArrangeExact(new RectangleF(origin, room));
            NotifyDesignSplitView();
            return;
        }

        _splitter.Visible = true;

        var (length, across, thickness, position) = ResolvePaneLayout(room);
        RememberSplitter(length, position);
        ApplyPosition(position);
        _laidOut = true;
        _lastRoom = length;
        var second = MathF.Max(0, length - position);
        _firstPane.ArrangeExact(new RectangleF(origin, Axis(position, across)));
        _splitter.ArrangeExact(new RectangleF(Offset(origin, position), Axis(thickness, across)));
        _secondPane.ArrangeExact(new RectangleF(Offset(origin, (double)position + thickness), Axis(second, across)));
        NotifyDesignSplitView();
    }

    internal SplitterBar DesignDivider => _splitter;

    internal SplitPane? SingleShownPane => (_firstPane.IsShown, _secondPane.IsShown) switch
    {
        (true, false) => _firstPane,
        (false, true) => _secondPane,
        _ => null,
    };

    internal PanePlacement ReadPanePlacement(SizeF room, PointF origin)
    {
        var (length, across, thickness, position) = ResolvePaneLayout(room);
        var second = MathF.Max(0, length - position);
        return new(new(origin, Axis(position, across)), new(Offset(origin, position), Axis(thickness, across)),
            new(Offset(origin, (double)position + thickness), Axis(second, across)));
    }

    internal static RectangleF ReadInitialPanePlacement(RectangleF bounds, Orientation orientation, ThemeMetrics metrics,
        float scale, SizeF firstMinimum, SizeF secondMinimum, bool first)
    {
        bool horizontal = orientation == Orientation.Horizontal;
        float thickness = (float)Math.Min(float.MaxValue, (double)metrics.BorderWidth + metrics.SpacingUnit);
        float length = Math.Max(0, (horizontal ? bounds.Width : bounds.Height) - thickness);
        float position = ClampPosition(length / 2, length, scale, horizontal ? firstMinimum.Width : firstMinimum.Height,
            horizontal ? secondMinimum.Width : secondMinimum.Height);
        float start = first ? 0 : position + thickness;
        float extent = first ? position : Math.Max(0, length - position);
        return horizontal ? new(bounds.X + start, bounds.Y, extent, bounds.Height) :
            new(bounds.X, bounds.Y + start, bounds.Width, extent);
    }

    private (float Length, float Across, float Thickness, float Position) ResolvePaneLayout(SizeF room)
    {
        var thickness = SplitterThickness;
        var length = MathF.Max(0, Along(room) - thickness);
        var across = Across(room);
        return (length, across, thickness, ClampToPanes(PreferredPosition(length), length));
    }

    internal readonly record struct PanePlacement(RectangleF First, RectangleF Divider, RectangleF Second);

    private void RememberSplitter(float length, float position)
    {
        // A request that has yet to move a constrained divider can still take effect when space returns.
        if (!_splitterIntent.Settled && _laidOut && position == _position && _splitterIntent.Value != position) { return; }

        if (_fixedPane == FixedPane.None)
        {
            // Reserve the original share across the pixel rounding and minimums of later layouts.
            if (_splitterIntent.Settled || length <= 0) { return; }
            if (float.IsNaN(_splitterIntent.Value)) { position = length / 2; }
        }
        _splitterIntent = new(position, length, true);
    }

    private float PreferredPosition(float length)
    {
        var intent = _splitterIntent;
        if (intent.Settled) { return ResizePosition(intent.Value, intent.Room, length); }
        return float.IsNaN(intent.Value) ? length / 2 : intent.Value;
    }

    private float ClampToPanes(float position, float length)
    {
        // The limits apply in whole physical pixels after rounding, the first minimum rounded up and applied last, so the
        // first pane never ends up below its minimum and wins when both cannot fit.
        var scale = Surface?.Scale ?? 1f;
        var firstMinimum = _firstPane.Slot.Content is { } first ? Along(_firstPane.Padding.Outset(first.MinimumSize)) : 0;
        var secondMinimum = _secondPane.Slot.Content is { } second ? Along(_secondPane.Padding.Outset(second.MinimumSize)) : 0;
        return ClampPosition(position, length, scale, firstMinimum, secondMinimum);
    }

    private static float ClampPosition(float position, float length, float scale, float firstMinimum, float secondMinimum)
    {
        var pixels = LayoutRounding.RoundPhysical(position * (double)scale);
        var largest = (int)Math.Clamp(Math.Floor(((double)length - secondMinimum) * scale), int.MinValue, int.MaxValue);
        var smallest = Math.Max(0, LayoutRounding.RoundPhysical(LayoutRounding.CeilingSize(firstMinimum, scale) * (double)scale));
        pixels = Math.Max(Math.Min(pixels, largest), smallest);
        return LayoutRounding.LogicalEdge(pixels, scale);
    }

    private float ResizePosition(float position, float oldRoom, float room) => oldRoom == room ? position : _fixedPane switch
    {
        FixedPane.Second => position + (room - oldRoom),
        FixedPane.None => oldRoom > 0 ? (float)((double)position * room / oldRoom) : room / 2,
        _ => position,
    };

    private float Along(SizeF size) => IsHorizontal ? size.Width : size.Height;

    private float Across(SizeF size) => IsHorizontal ? size.Height : size.Width;

    private SizeF Axis(float along, float across) => IsHorizontal ? new SizeF(along, across) : new SizeF(across, along);

    private PointF Offset(PointF origin, double along) => IsHorizontal
        ? new((float)Math.Min(float.MaxValue, origin.X + along), origin.Y)
        : new(origin.X, (float)Math.Min(float.MaxValue, origin.Y + along));
}

/// <summary>The splitter between a split view's panes: a Border line with a grab margin, dragged or moved with arrow keys.</summary>
internal sealed class SplitterBar : Control
{
    // A painted divider; it holds no controls.


    private readonly SplitView _owner;
    private bool _dragging;
    private float _grab;
    private float _dragInitial;
    private long _touchContact;
    private float _touchInitial;

    public SplitterBar(SplitView owner)
    {
        _owner = owner;
        Focusable = true;
        TabStop = false;
        Composition.Add(new Visuals.PreparedFills(ResolveArrangedDivider), CompositionLayer.Content);
    }

    internal override void CaptureEnded() => SetDragging(false);

    internal SplitView SplitOwner => _owner;
    internal bool IsDragging => _dragging;

    protected override Cursor? CursorAt(PointF localPoint) =>
        _owner.Orientation == Orientation.Horizontal ? Cursor.ResizeHorizontal : Cursor.ResizeVertical;

    protected override Color DefaultBackColor(Theme theme) =>
        _owner.UseOpaqueSplitter ? Color.FromArgb(255, theme.Muted) : base.DefaultBackColor(theme);

    internal void PaintDivider(in PaintContext context, SizeF bounds)
    {
        PaintFrameBackground(context, new RectangleF(PointF.Empty, bounds));
        ResolveDivider(bounds, context).Paint(context.Canvas);
    }

    private Visuals.RectangleFills ResolveArrangedDivider(in RectangleF bounds, in PaintContext context) =>
        ResolveDivider(LocalBounds.Size, context);

    private Visuals.RectangleFills ResolveDivider(SizeF bounds, in PaintContext context)
    {
        // Section 11: a 1 px Border line, drawn 4 thick in Ring while hovered or dragged, centred on the line.
        var active = _dragging || _touchContact != 0 || IsPointerOver;
        var width = active ? 4 : context.Theme.Metrics.BorderWidth;
        var line = _owner.Orientation == Orientation.Horizontal
            ? new RectangleF((bounds.Width - width) / 2, 0, width, bounds.Height)
            : new RectangleF(0, (bounds.Height - width) / 2, bounds.Width, width);
        return new(new(line, active ? context.Theme.Ring : context.StateColor(context.Theme.Border)),
            FocusedPaneMark(bounds, context.Theme));
    }

    private Visuals.RectangleFill FocusedPaneMark(SizeF bounds, Theme theme)
    {
        int side = _owner.FocusedPaneSide();
        if (side == 0) { return default; }
        bool horizontal = _owner.Orientation == Orientation.Horizontal;
        float along = horizontal ? bounds.Height : bounds.Width;
        float across = horizontal ? bounds.Width : bounds.Height;
        float length = Math.Min(along, 24);
        float thickness = Math.Min(across / 2, 2);
        float position = (along - length) / 2;
        float edge = side < 0 ? 0 : across - thickness;
        var marker = horizontal ? new RectangleF(edge, position, thickness, length)
            : new RectangleF(position, edge, length, thickness);
        return new(marker, theme.Ring);
    }

    protected override ValueTask OnPointerDown(PointerEventArgs e)
    {
        if (e.Button == PointerButton.Left)
        {
            BeginDividerDrag(e);
            e.Handled = true;
        }

        return default;
    }

    protected override ValueTask OnPointerMove(PointerEventArgs e)
    {
        if (_dragging)
        {
            MoveDividerDrag(e);
            e.Handled = true;
        }

        return default;
    }

    protected override ValueTask OnPointerUp(PointerEventArgs e)
    {
        if (e.Button == PointerButton.Left && _dragging)
        {
            EndDividerDrag();
            _owner.SaveSplitterPersonalization(_dragInitial);
        }

        return default;
    }

    internal void BeginDividerDrag(PointerEventArgs e)
    {
        _grab = Along(e.GetPosition(this));
        _dragInitial = _owner.SplitterPosition;
        SetDragging(true);
    }

    internal void MoveDividerDrag(PointerEventArgs e)
    {
        var leading = _owner.Orientation == Orientation.Horizontal ? _owner.Padding.Left : _owner.Padding.Top;
        _owner.MoveSplitterTo(Along(e.GetPosition(_owner)) - leading - _grab);
    }

    internal void EndDividerDrag() => SetDragging(false);

    protected override TouchGestures SupportedTouchGestures => TouchGestures.Drag;

    protected override void OnTouchGesture(in TouchGesture gesture)
    {
        if (gesture.Kind != TouchGestures.Drag) { return; }
        if (gesture.Phase == TouchGesturePhase.Started && _touchContact == 0 && !_dragging)
        {
            _touchContact = gesture.ContactId;
            _touchInitial = _owner.SplitterPosition;
            Invalidate(Affects.Paint);
            return;
        }
        if (_touchContact != gesture.ContactId) { return; }
        if (gesture.Phase is TouchGesturePhase.Updated or TouchGesturePhase.Completed)
        {
            _owner.MoveSplitterTo(_touchInitial + (Along(gesture.Position) - Along(gesture.Start)));
        }
        if (gesture.Phase is TouchGesturePhase.Completed or TouchGesturePhase.Cancelled)
        {
            _touchContact = 0;
            if (CanDeliverOwnedEvent) { Invalidate(Affects.Paint); }
            if (gesture.Phase == TouchGesturePhase.Completed && CanTakeInput) { _owner.SaveSplitterPersonalization(_touchInitial); }
        }
    }

    private void SetDragging(bool dragging)
    {
        if (_dragging != dragging)
        {
            _dragging = dragging;
            Invalidate(Affects.Paint);
        }
    }

    // Arrow keys along the split move the splitter by the theme's spacing unit.
    protected override ValueTask OnKeyDown(KeyEventArgs e)
    {
        int direction = DividerKeyDirection(e.Key);
        if (direction != 0)
        {
            float initial = _owner.SplitterPosition;
            StepDivider(direction);
            _owner.SaveSplitterPersonalization(initial);
            e.Handled = true;
        }

        return default;
    }

    internal int DividerKeyDirection(Key key) => (key, _owner.Orientation) switch
    {
        (Key.Left, Orientation.Horizontal) or (Key.Up, Orientation.Vertical) => -1,
        (Key.Right, Orientation.Horizontal) or (Key.Down, Orientation.Vertical) => 1,
        _ => 0,
    };

    internal void StepDivider(int direction) =>
        _owner.MoveSplitterTo(_owner.SplitterPosition + direction * EffectiveTheme.Metrics.SpacingUnit);

    private float Along(PointF point) => _owner.Orientation == Orientation.Horizontal ? point.X : point.Y;

}
