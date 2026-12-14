using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

// Design: ScrollView.
// Look: No border of its own. A ScrollBar appears on an axis only while content overflows it; where both meet the
//   corner square is filled Background. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are
//   theme roles.
// Feel: Wheel scrolls the innermost view that can still move that way; precise touchpad deltas scroll pixel exactly.
//   Scrolling never moves focus.
/// <summary>Shows one content control larger than its area, scrolled with scroll bars, the wheel and touchpads.</summary>
/// <remarks>
/// <para>
/// The content is measured without limit along the axes that scroll, as <see cref="HorizontalScroll"/> and
/// <see cref="VerticalScroll"/> choose, and clipped to the viewport. Scroll bars take the theme's scroll bar size when
/// shown, with a corner square when both show; deciding <see cref="ScrollMode.Auto"/> bars measures at most twice.
/// </para>
/// <para>
/// The wheel scrolls by lines of the theme's row height and touchpads by their logical amount; what the view cannot scroll
/// because it reached its end goes on to the next scrolling control above it.
/// </para>
/// </remarks>
public partial class ScrollView : Control
{
    private PointF? _requestedOffset;
    private readonly ScrollViewport _viewport;
    private readonly ScrollBar _verticalBar;
    private readonly ScrollBar _horizontalBar;
    private readonly ScrollCorner _corner;
    private ScrollMode _horizontalScroll = ScrollMode.Disabled;
    private ScrollMode _verticalScroll = ScrollMode.Auto;
    private readonly ValueChangeEvent<EventArgs> _scrollOffsetChanged;
    private readonly Action _raiseOffsetChanged;

    private bool _hasDecision;
    private int _overlapDepth;
    private int _overlapGeometry = int.MinValue;
    private int _overlapAttachment = int.MinValue;
    private SizeF _decidedRoom;
    private bool _decidedVertical;
    private bool _decidedHorizontal;

    /// <summary>Creates an empty scroll view that scrolls vertically.</summary>
    public ScrollView()
    {
        _scrollOffsetChanged = new ValueChangeEvent<EventArgs>(this);
        _raiseOffsetChanged = RaiseOffsetChanged;
        _verticalBar = new ScrollBar { Orientation = Orientation.Vertical, Visible = false };
        _horizontalBar = new ScrollBar { Orientation = Orientation.Horizontal, Visible = false };
        _viewport = new ScrollViewport(this, _horizontalBar, _verticalBar, OffsetMoved);
        _corner = new ScrollCorner { Visible = false };
        AddPart(_viewport, above: false);
        AddPart(_verticalBar, above: true);
        AddPart(_horizontalBar, above: true);
        AddPart(_corner, above: true);
    }

    internal override string? DescribeScrollCopy() => _viewport.DescribeScrollCopy();

    private Scroll Scroller => _viewport.Scroller;

    internal int HorizontalScrollRevision { get; private set; }
    internal int VerticalScrollRevision { get; private set; }
    internal int ScrollOffsetRevision { get; private set; }

    internal bool HasScrollGeometry => Scroller.HasGeometry;
    internal bool IsHorizontalBarShown => _horizontalBar.Visible;
    internal bool IsVerticalBarShown => _verticalBar.Visible;
    internal SizeF ScrollTravel => Scroller.Travel;

    /// <summary>Occurs when <see cref="ScrollOffset"/> changes, by the user, from code or because layout clamped it.</summary>
    /// <remarks>A value-entry event (section 8); a change made by layout is reported as its own turn after the frame.</remarks>
    public event UIHandler<EventArgs>? ScrollOffsetChanged
    {
        add => _scrollOffsetChanged.Add(value);
        remove => _scrollOffsetChanged.Remove(value);
    }

    /// <summary>Gets or sets the control shown and scrolled.</summary>
    /// <remarks>Set from a callback during a change, the latest content wins; content removed or disposed elsewhere is gone.</remarks>
    /// <exception cref="InvalidOperationException">Set to a control that already has another parent.</exception>
    /// <exception cref="ObjectDisposedException">The scroll view or the control is disposed.</exception>
    public Control? Content
    {
        get => _viewport.Content;
        set
        {
            VerifyMutable();
            _viewport.Content = value;
        }
    }

    /// <summary>Gets the scroll view's design-time content, placement requests and events.</summary>
    public static new DesignTable<ScrollView> DesignInfo { get; } = DesignTable.Extend<ScrollView>(
            Control.DesignInfo, static () => new ScrollView())
        .Slot(nameof(Content), static view => view.Content, static (view, value) => view.Content = value)
        .Value(nameof(HorizontalScroll), static view => view.HorizontalScroll, static (view, value) => view.HorizontalScroll = value,
            static (ScrollView view, out ScrollMode value) => (value = view._horizontalScroll) != ScrollMode.Disabled,
            static view => view.HorizontalScroll = ScrollMode.Disabled, static (_, value) => $"global::SoloUI.ScrollMode.{value}")
        .Value(nameof(VerticalScroll), static view => view.VerticalScroll, static (view, value) => view.VerticalScroll = value,
            static (ScrollView view, out ScrollMode value) => (value = view._verticalScroll) != ScrollMode.Auto,
            static view => view.VerticalScroll = ScrollMode.Auto, static (_, value) => $"global::SoloUI.ScrollMode.{value}")
        .Value(nameof(ScrollOffset), static view => view.ScrollOffset, static (view, value) => view.ScrollOffset = value,
            static (ScrollView view, out PointF value) => view.TryGetRequestedOffset(out value),
            static view => view.ResetScrollOffset(), CodeWriters.Point)
        .Event<EventArgs>(nameof(ScrollOffsetChanged), static (view, handler) => view.ScrollOffsetChanged += handler,
            static (view, handler) => view.ScrollOffsetChanged -= handler, isDefault: false)
        .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Gets or sets whether the view scrolls horizontally. Disabled by default.</summary>
    public ScrollMode HorizontalScroll
    {
        get => _horizontalScroll;
        set
        {
            if (Set(ref _horizontalScroll, KnownMode(value), Affects.Measure | Affects.Paint))
            {
                _hasDecision = false;
                HorizontalScrollRevision++;
                NotifyDesignRequestChanged();
            }
        }
    }

    /// <summary>Gets or sets whether the view scrolls vertically. Auto by default.</summary>
    public ScrollMode VerticalScroll
    {
        get => _verticalScroll;
        set
        {
            if (Set(ref _verticalScroll, KnownMode(value), Affects.Measure | Affects.Paint))
            {
                _hasDecision = false;
                VerticalScrollRevision++;
                NotifyDesignRequestChanged();
            }
        }
    }

    /// <summary>Gets or sets how far the content is scrolled, from its top-left corner, in logical units.</summary>
    /// <remarks>
    /// The offset is kept within the scrollable extent and on whole physical pixels, so content edges stay on pixels and
    /// every scroll moves whole pixels.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The scroll view is disposed.</exception>
    public PointF ScrollOffset
    {
        get { ObservePosition("read ScrollOffset during paint"); return Scroller.Rendered; }
        set
        {
            VerifyMutable();
            Scroll.Validate(value);
            SetRequestedOffset(value);
        }
    }

    private void ResetScrollOffset()
    {
        VerifyMutable();
        SetRequestedOffset(null);
    }

    private void SetRequestedOffset(PointF? value)
    {
        bool changed = _requestedOffset != value;
        if (changed)
        {
            _requestedOffset = value;
            ScrollOffsetRevision++;
        }
        Scroller.Set(value ?? PointF.Empty);
        if (changed) { NotifyDesignRequestChanged(); }
    }

    private void NotifyDesignRequestChanged() =>
        Window?.ActiveDesignSurface?.ScrollViewRequestChanged?.Invoke(this);

    private bool TryGetRequestedOffset(out PointF offset)
    {
        offset = _requestedOffset.GetValueOrDefault();
        return _requestedOffset.HasValue;
    }

    /// <summary>Gets the size of the content as laid out, at least the viewport along axes that do not scroll.</summary>
    public SizeF ExtentSize => Scroller.Extent;

    /// <summary>Gets the size of the visible area, without the scroll bars.</summary>
    public SizeF ViewportSize => Scroller.Viewport;

    /// <summary>Scrolls the least distance that shows <paramref name="control"/>, a descendant of the content.</summary>
    /// <param name="control">The control to show.</param>
    /// <exception cref="ArgumentException"><paramref name="control"/> is not inside the content.</exception>
    /// <exception cref="ObjectDisposedException">The scroll view is disposed.</exception>
    public void ScrollIntoView(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        VerifyMutable();
        if (Content is not { } content || !IsInside(control, content))
        {
            throw new ArgumentException("The control is not inside the scroll view's content.", nameof(control));
        }

        var origin = content.LayoutPhysicalOrigin;
        var at = control.LayoutPhysicalOrigin;
        double left = (double)((Int128)at.X - origin.X) / Scroller.Scale;
        double top = (double)((Int128)at.Y - origin.Y) / Scroller.Scale;
        var viewport = Scroller.Viewport;
        double x = Reveal(Scroller.RenderedX, viewport.Width, left, left + control.Bounds.Width);
        double y = Reveal(Scroller.RenderedY, viewport.Height, top, top + control.Bounds.Height);
        Scroller.Reveal(x, y);
    }

    /// <summary>Scrolls by the wheel, leaving what it cannot scroll to the scrolling controls above.</summary>
    /// <param name="e">The event arguments.</param>
    /// <returns>A completed task.</returns>
    /// <remarks>
    /// The exact offset takes every amount, so small touchpad movements add up to whole pixels; only movement past the
    /// view's end passes on, in the same direction.
    /// </remarks>
    protected override ValueTask OnWheel(WheelEventArgs e)
    {
        ConsumeViewportWheel(e);
        return default;
    }

    internal void ConsumeViewportWheel(WheelEventArgs e) =>
        Scroller.ConsumeWheel(e, Metrics.RowHeight, _horizontalScroll != ScrollMode.Disabled, _verticalScroll != ScrollMode.Disabled);

    /// <inheritdoc/>
    protected override TouchGestures SupportedTouchGestures => TouchGestures.Pan;

    internal override bool SupportsTouchPanMomentum => true;

    internal override PointF ConsumeTouchPan(PointF amount) =>
        Scroller.ConsumeTouchPan(amount, _horizontalScroll != ScrollMode.Disabled, _verticalScroll != ScrollMode.Disabled);

    internal Rectangle ViewportClip => WindowFrame.ClipOf(_viewport);

    internal bool OwnsViewportBar(ScrollBar bar) => HasScrollGeometry && (bar.Orientation switch
    {
        Orientation.Horizontal => ReferenceEquals(bar, _horizontalBar) && _horizontalScroll != ScrollMode.Disabled,
        Orientation.Vertical => ReferenceEquals(bar, _verticalBar) && _verticalScroll != ScrollMode.Disabled,
        _ => false,
    });

    /// <summary>Gets whether this is a plain scroll view, which paints nothing but its background.</summary>
    internal override bool IsPlainPainter => UsesBasePaint;

    /// <summary>
    /// Returns the backdrop colour: the ancestors' backgrounds composited exactly as the frame paints them, from the nearest
    /// opaque one, at the latest the window's, up to the parent, so a scroll view looks unchanged over windows, cards and
    /// panels and is opaque (section 14).
    /// </summary>
    /// <param name="theme">The theme in effect.</param>
    /// <returns>
    /// The opaque backdrop; or Empty, leaving the view transparent so what is really behind it shows, when an ancestor on
    /// the way may paint more than its background, a control painted earlier overlaps the view, or nothing opaque lies
    /// under it. Colours are read on every call; which earlier controls overlap is decided from arranged bounds, again only
    /// after they change.
    /// </returns>
    protected override Color DefaultBackColor(Theme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        Span<byte> pixel = stackalloc byte[4];
        pixel.Clear();
        if (!Compose(this, 0, OverlapDepth(), pixel) || pixel[3] != 255)
        {
            return Color.Empty;
        }

        // An opaque premultiplied pixel is its straight colour.
        return Color.FromArgb(255, pixel[2], pixel[1], pixel[0]);
    }

    // Paints, into one stored pixel, every ancestor background the frame paints under the view, farthest first, with the
    // frame's own blending. False when that is not all that lies under the view.
    private static bool Compose(Control current, int level, int overlapDepth, Span<byte> pixel)
    {
        if (current.Parent is not { } parent)
        {
            return true;
        }

        if (level == overlapDepth || !parent.TryGetUniformBackground(out Color color))
        {
            return false;
        }

        if (color.A != 255 && !Compose(parent, level + 1, overlapDepth, pixel))
        {
            return false;
        }

        if (!color.IsEmpty)
        {
            PixelOperations.Fill(pixel, PixelOperations.Premultiply(color));
        }

        return true;
    }

    // The number of steps up from the view to the first ancestor holding an earlier child that overlaps the view, or -1
    // when there is none; recomputed only when some arranged bounds or the tree changed since, so a read in the middle
    // of a layout pass never keeps bounds that pass later replaces.
    private int OverlapDepth()
    {
        var geometry = Surface?.GeometryVersion ?? -1;
        if (geometry != _overlapGeometry || Attachment != _overlapAttachment)
        {
            _overlapDepth = FindOverlap();
            _overlapGeometry = geometry;
            _overlapAttachment = Attachment;
        }

        return _overlapDepth;
    }

    private int FindOverlap()
    {
        var area = PhysicalBounds;
        var level = 0;
        for (Control current = this; current.Parent is { } parent; current = parent, level++)
        {
            if (current.HasEarlierSiblingOverlap(area)) { return level; }
        }

        return -1;
    }

    private ThemeMetrics Metrics => EffectiveTheme.Metrics;

    private static ScrollMode KnownMode(ScrollMode mode) =>
        Enum.IsDefined(mode) ? mode : throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown scroll mode.");

    private static bool IsInside(Control control, Control root)
    {
        for (Control? current = control; current is not null; current = current.Parent)
        {
            if (current == root)
            {
                return true;
            }
        }

        return false;
    }

    // The least move that brings [start, end) into [offset, offset + view); a span larger than the view shows its start.
    private static double Reveal(double offset, double view, double start, double end)
    {
        if (start < offset || end - start > view)
        {
            return start;
        }

        return end > offset + view ? end - view : offset;
    }

    private void OffsetMoved(bool fromLayout)
    {
        if (fromLayout)
        {
            // Layout runs inside a frame, so the change is reported as its own turn afterwards.
            Application.Current?.Posts.Post(new PostedWork(_raiseOffsetChanged));
            return;
        }

        RaiseOffsetChanged();
    }

    private void RaiseOffsetChanged()
    {
        if (CanDeliverOwnedEvent) { _scrollOffsetChanged.Raise(EventArgs.Empty); }
    }
}
