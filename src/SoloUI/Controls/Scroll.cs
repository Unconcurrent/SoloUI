using System.Drawing;
using System.Runtime.CompilerServices;
using SoloUI.Input;

namespace SoloUI.Controls;

/// <summary>Owns scrolling and its bars for a control with a custom clipped viewport.</summary>
/// <remarks>The owner lays out the viewport and bars, and paints using the rendered offset.</remarks>
public sealed class Scroll : ControlPart
{
    private readonly ScrollBar? _horizontal;
    private readonly ScrollBar? _vertical;
    private readonly Action<Point?, bool> _moved;
    private readonly bool _validateBars;
    private ScrollPosition _x, _y;
    private (long X, long Y) _pixels;
    private (long X, long Y) _pixelLimit;
    private bool _syncingBars;

    /// <summary>Connects bars that are direct children of the control adopting this part.</summary>
    /// <param name="horizontal">The horizontal bar, or null for no horizontal scrolling.</param>
    /// <param name="vertical">The vertical bar, or null for no vertical scrolling.</param>
    /// <param name="positionChanged">Invalidates the owner's content when its rendered offset changes.</param>
    /// <remarks>Remove the part from its owner's composition before transferring either bar.</remarks>
    public Scroll(ScrollBar? horizontal, ScrollBar? vertical, Action positionChanged)
    {
        ArgumentNullException.ThrowIfNull(positionChanged);
        _horizontal = horizontal;
        _vertical = vertical;
        _moved = (_, _) => positionChanged();
        _validateBars = true;
    }

    internal Scroll(ScrollBar? horizontal, ScrollBar? vertical, Action<Point?, bool> moved)
    {
        _horizontal = horizontal;
        _vertical = vertical;
        _moved = moved;
    }

    /// <summary>Gets the current offset in logical units, snapped to physical pixels.</summary>
    public PointF Offset => Rendered;

    internal PointF Rendered => new(FiniteFloat(RenderedX), FiniteFloat(RenderedY));
    internal double RenderedX => HasGeometry ? _pixels.X / (double)Scale : _x.Value;
    internal double RenderedY => HasGeometry ? _pixels.Y / (double)Scale : _y.Value;
    internal long PixelX => _pixels.X;
    internal long PixelY => _pixels.Y;

    internal double RelativePixelsY(double logical)
    {
        double physical = logical * Scale;
        return LayoutRounding.SubtractPhysical(physical, _pixels.Y) + Math.FusedMultiplyAdd(logical, Scale, -physical);
    }
    internal SizeF Extent { get; private set; }
    internal SizeF Viewport { get; private set; }
    /// <summary>Gets the largest reachable offset in each dimension, in logical units.</summary>
    public SizeF Travel => new(FiniteFloat(MaximumX), FiniteFloat(MaximumY));
    internal float Scale { get; private set; } = 1;
    internal bool HasGeometry { get; private set; }

    internal override void Adopted()
    {
        if (_validateBars)
        {
            ValidateBar(_horizontal, Orientation.Horizontal);
            ValidateBar(_vertical, Orientation.Vertical);
        }
        Track(_horizontal, true);
        Track(_vertical, true);
    }

    internal override void Released()
    {
        Track(_horizontal, false);
        Track(_vertical, false);
    }

    private void ValidateBar(ScrollBar? bar, Orientation orientation)
    {
        if (bar is not null && (bar.Parent != Owner || bar.Orientation != orientation || bar.InternalValueChanged is not null))
        {
            throw new InvalidOperationException("Each scroll bar must belong to the owner, match its axis and be unbound.");
        }
    }

    private void Track(ScrollBar? bar, bool enabled)
    {
        if (bar is null) { return; }
        if (!enabled && bar.InternalValueChanged != BarMoved) { return; }
        bar.InternalValueChanged = enabled ? BarMoved : null;
        bar.WheelHandledByOwner = enabled;
    }

    /// <summary>Sets the content and viewport sizes in logical units, using the owner's current scale.</summary>
    public void Configure(SizeF extent, SizeF viewport)
    {
        var owner = VerifyOwner();
        ValidateSize(extent);
        ValidateSize(viewport);
        SetGeometry(extent, viewport, owner.Surface?.Scale ?? 1);
    }

    /// <summary>Requests a finite logical offset, clamped to the current travel.</summary>
    public void SetOffset(PointF offset)
    {
        _ = VerifyOwner();
        Set(offset);
    }

    /// <summary>Consumes wheel or touchpad movement on the axes with bars, leaving movement past the ends to bubble.</summary>
    public void ConsumeWheel(WheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var owner = VerifyOwner();
        ConsumeWheel(e, owner.EffectiveTheme.Metrics.RowHeight, _horizontal is not null, _vertical is not null);
    }

    private Control VerifyOwner()
    {
        var owner = Owner ?? throw new InvalidOperationException("Adopt the scroll part before using it.");
        owner.VerifyPartOwnerAccess();
        return owner;
    }

    private static void ValidateSize(SizeF size)
    {
        if (!float.IsFinite(size.Width) || !float.IsFinite(size.Height) || size.Width < 0 || size.Height < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size));
        }
    }

    internal void SetGeometry(SizeF extent, SizeF viewport, float scale) =>
        SetGeometry(extent.Width, extent.Height, viewport, scale);

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void SetGeometry(double width, double height, SizeF viewport, float scale)
    {
        var before = (RenderedX, RenderedY);
        bool sameScale = HasGeometry && scale == Scale;
        Extent = new(FiniteFloat(width), FiniteFloat(height));
        Viewport = viewport;
        Scale = scale;
        _pixelLimit = PixelLimit(width, height, viewport, scale);
        HasGeometry = true;
        _x.Clamp(MaximumX);
        _y.Clamp(MaximumY);
        var previousPixels = sameScale ? _pixels : (Pixels(before.RenderedX), Pixels(before.RenderedY));
        PublishPosition(fromLayout: true, before, previousPixels);
    }

    internal PointF ProjectRendered(SizeF extent, SizeF viewport, float scale)
    {
        var (pixels, _) = ProjectGeometry(extent, viewport, scale);
        return new(FiniteFloat(pixels.X / (double)scale), FiniteFloat(pixels.Y / (double)scale));
    }

    internal ((long X, long Y) Pixels, (long X, long Y) Limit) ProjectGeometry(SizeF extent, SizeF viewport, float scale)
    {
        var limit = PixelLimit(extent.Width, extent.Height, viewport, scale);
        var (x, y) = (_x, _y);
        x.Clamp(limit.X / (double)scale);
        y.Clamp(limit.Y / (double)scale);
        return ((Math.Min(x.Pixels(scale), limit.X), Math.Min(y.Pixels(scale), limit.Y)), limit);
    }

    internal static float ProjectRequestedOffset(float request, long limit, float scale)
    {
        ScrollPosition position = default;
        position.Set(request, limit / (double)scale);
        return FiniteFloat(Math.Min(position.Pixels(scale), limit) / (double)scale);
    }

    private static (long X, long Y) PixelLimit(double width, double height, SizeF viewport, float scale) =>
        (Math.Max(0, Pixels(width, scale) - Pixels(viewport.Width, scale)),
            Math.Max(0, Pixels(height, scale) - Pixels(viewport.Height, scale)));

    internal void Set(PointF requested)
    {
        Validate(requested);
        Set(requested.X, requested.Y);
    }

    internal void Set(double x, double y) => SetPosition(x, y, fromLayout: false);

    internal void Reveal(double x, double y) =>
        SetPosition(x == RenderedX ? null : x, y == RenderedY ? null : y, fromLayout: false);

    internal void SetDuringLayout(double x, double y) =>
        SetPosition(x == RenderedX ? null : x, y == RenderedY ? null : y, fromLayout: true);

    private void SetPosition(double? x, double? y, bool fromLayout)
    {
        var before = (RenderedX, RenderedY);
        if (x is { } left) { _x.Set(left, MaximumX); }
        if (y is { } top) { _y.Set(top, MaximumY); }
        PublishPosition(fromLayout, before, _pixels);
    }

    internal void ConsumeWheel(WheelEventArgs e, float lineHeight, bool scrollsHorizontally, bool scrollsVertically)
    {
        float unitX = e.UnitSize(lineHeight, Viewport.Width);
        float unitY = e.UnitSize(lineHeight, Viewport.Height);
        double wantedX = scrollsHorizontally && unitX > 0 ? e.DeltaX * (double)unitX : 0;
        double wantedY = scrollsVertically && unitY > 0 ? e.DeltaY * (double)unitY : 0;
        if (wantedX == 0 && wantedY == 0) { return; }
        var consumed = MoveBy(wantedX, wantedY);
        e.ConsumeScroll(Remaining(e.DeltaX, wantedX, consumed.X, unitX), Remaining(e.DeltaY, wantedY, consumed.Y, unitY));
    }

    internal void ConsumeHorizontalWheel(WheelEventArgs e, float lineHeight)
    {
        bool horizontalInput = e.DeltaX != 0;
        if (!horizontalInput && e.Unit == WheelUnit.Pages) { return; }
        float unit = e.UnitSize(lineHeight, Viewport.Width);
        float delta = horizontalInput ? e.DeltaX : e.DeltaY;
        if (unit <= 0 || delta == 0) { return; }

        double wanted = delta * (double)unit;
        var consumed = MoveBy(wanted, 0);
        float remaining = Remaining(delta, wanted, consumed.X, unit);
        e.ConsumeScroll(horizontalInput ? remaining : e.DeltaX, horizontalInput ? e.DeltaY : remaining);
    }

    internal PointF ConsumeTouchPan(PointF amount, bool horizontal = true, bool vertical = true)
    {
        var moved = MoveBy(horizontal ? amount.X : 0, vertical ? amount.Y : 0);
        return new(remaining(amount.X, moved.X), remaining(amount.Y, moved.Y));

        static float remaining(float wanted, double moved) => Remaining(wanted, wanted, moved, 1);
    }

    private (double X, double Y) MoveBy(double x, double y)
    {
        var before = (RenderedX, RenderedY);
        var consumed = (X: _x.Move(x, MaximumX), Y: _y.Move(y, MaximumY));
        PublishPosition(fromLayout: false, before, _pixels);
        return consumed;
    }

    private double MaximumX => HasGeometry ? _pixelLimit.X / (double)Scale : float.MaxValue;
    private double MaximumY => HasGeometry ? _pixelLimit.Y / (double)Scale : float.MaxValue;

    private void PublishPosition(bool fromLayout, (double X, double Y) before, (long X, long Y) previousPixels)
    {
        _pixels = (_x.Pixels(Scale), _y.Pixels(Scale));
        if (HasGeometry) { _pixels = (Math.Min(_pixels.X, _pixelLimit.X), Math.Min(_pixels.Y, _pixelLimit.Y)); }
        bool changed = _pixels != previousPixels || RenderedX != before.X || RenderedY != before.Y;
        var displacement = Displacement(previousPixels.X - _pixels.X, previousPixels.Y - _pixels.Y);
        if (HasGeometry && (changed || fromLayout) && (_horizontal is not null || _vertical is not null)) { SyncBars(); }
        if (changed)
        {
            if (!fromLayout) { Owner?.Surface?.ScrollChanged(); }
            _moved(displacement, fromLayout);
        }
    }

    internal static Point? Displacement(long x, long y) =>
        x >= int.MinValue && x <= int.MaxValue && y >= int.MinValue && y <= int.MaxValue
            ? new Point((int)x, (int)y) : null;

    // Return the undispatched part in the event's original units, keeping direction and provenance.
    internal static float Remaining(float delta, double wanted, double moved, float unit) =>
        wanted == 0 ? delta : Math.Clamp((float)((wanted - moved) / unit), Math.Min(delta, 0), Math.Max(delta, 0));

    private void BarMoved(ScrollBar bar)
    {
        if (!_syncingBars && AcceptsBar(bar))
        {
            if (bar == _vertical) { SetPosition(null, bar.Value, fromLayout: false); }
            else { SetPosition(bar.Value, null, fromLayout: false); }
        }
    }

    private void SyncBars()
    {
        bool wasSyncing = _syncingBars;
        _syncingBars = true;
        try
        {
            if (_horizontal is not null && AcceptsBar(_horizontal))
            {
                Sync(_horizontal, Viewport.Width + MaximumX, Viewport.Width, RenderedX);
            }

            if (_vertical is not null && AcceptsBar(_vertical))
            {
                Sync(_vertical, Viewport.Height + MaximumY, Viewport.Height, RenderedY);
            }
        }
        finally
        {
            _syncingBars = wasSyncing;
        }
    }

    private bool AcceptsBar(ScrollBar bar) => !_validateBars || bar.Parent == Owner;

    private static void Sync(ScrollBar bar, double extent, float viewport, double offset) =>
        bar.SetScrollRange(FiniteFloat(extent), viewport, FiniteFloat(offset), bar.EffectiveTheme.Metrics.RowHeight);

    private static float FiniteFloat(double value) => (float)Math.Clamp(value, -float.MaxValue, float.MaxValue);

    private long Pixels(double logical) => Pixels(logical, Scale);

    private static long Pixels(double logical, float scale)
    {
        double rounded = LayoutRounding.NearestPhysical(logical * scale);
        return rounded >= long.MaxValue ? long.MaxValue : (long)rounded;
    }

    internal static void Validate(PointF offset)
    {
        if (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "The offset must be finite.");
        }
    }
}
