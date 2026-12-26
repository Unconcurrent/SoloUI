using System.Drawing;

namespace SoloUI;

/// <content>Desired size and constrained measurement, including the confirmed surface offer.</content>
public abstract partial class Control
{
    private SizeF _desiredSize;
    private SizeF _lastAvailable = new(float.NaN, float.NaN);
    private bool _measuredAtSurfaceSize;
    private bool _measureDirty = true;

    /// <summary>Returns the greatest whole-pixel length that fits in the available logical length.</summary>
    /// <param name="available">The space left for a child, in logical units.</param>
    /// <returns>The fitted length in logical units. Nonpositive and unbounded lengths pass through unchanged.</returns>
    /// <remarks>Uses the surface scale including window zoom, or 1 before attachment. Use this for a bounded
    /// share of remaining space. Content still measures upward so it is never clipped.</remarks>
    protected float FitToPixels(float available) => LayoutRounding.FloorSize(available, _surface?.Scale ?? 1f);

    /// <summary>Measures the control within <paramref name="available"/>, applying the framework sizing rules.</summary>
    /// <param name="available">The room the parent offers, margin included; infinite along an axis that is not limited.</param>
    /// <returns>The desired size, margin included.</returns>
    /// <remarks>The framework applies the margin, the size limits and an explicit size; MeasureCore measures the content.</remarks>
    public SizeF Measure(SizeF available) => Measure(available, atSurfaceSize: false);

    internal void MeasureSurface(SizeF available) => _ = Measure(available, atSurfaceSize: true);

    internal bool HasSurfaceMeasure(SizeF size) => _measuredAtSurfaceSize && !_measureDirty && size == _lastAvailable;

    private SizeF Measure(SizeF available, bool atSurfaceSize)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_measureDirty && available == _lastAvailable && atSurfaceSize == _measuredAtSurfaceSize)
        {
            return _desiredSize;
        }

        _lastAvailable = available;
        _measuredAtSurfaceSize = atSurfaceSize;
        _measureDirty = false;
        if (!Visible)
        {
            _desiredSize = SizeF.Empty;
            return _desiredSize;
        }

        var margin = Margin;
        var content = MeasureContent(MeasureRoom(available, margin, Size, atSurfaceSize));
        _desiredSize = MeasureResult(content, margin, _surface?.Scale ?? 1f, Size);
        _desiredSize.Height = HeightForAlignedWidth(0, available.Width, _desiredSize);
        return _desiredSize;
    }

    private SizeF MeasureRoom(SizeF available, Thickness margin, SizeF size, bool atSurfaceSize = false)
    {
        var inner = new SizeF(
            MathF.Max(0, available.Width - margin.Horizontal), MathF.Max(0, available.Height - margin.Vertical));
        if (atSurfaceSize) { return inner; }
        // Keep the width declaration for MeasureResult. Auto-height content measures at the width that fits this offer.
        float width = size.Width <= 0 ? inner.Width : size.Height <= 0 ? MathF.Min(size.Width, inner.Width) : size.Width;
        var room = new SizeF(width, size.Height > 0 ? size.Height : inner.Height);
        return Constrain(room);
    }

    private SizeF MeasureResult(SizeF content, Thickness margin, float scale, SizeF explicitSize)
    {
        var size = Constrain(new SizeF(explicitSize.Width > 0 ? explicitSize.Width : content.Width,
            explicitSize.Height > 0 ? explicitSize.Height : content.Height));
        size = new SizeF(LayoutRounding.CeilingSize(size.Width, scale), LayoutRounding.CeilingSize(size.Height, scale));
        return new SizeF(size.Width + margin.Horizontal, size.Height + margin.Vertical);
    }

    internal SizeF SettledMeasureRoom => MeasureRoom(_lastAvailable, Margin, Size, _measuredAtSurfaceSize);

    internal bool KeepsMeasuredSize(SizeF projectedContent) =>
        ProjectedDesiredSize(projectedContent) == _desiredSize;

    internal SizeF ProjectedDesiredSize(SizeF content) => MeasureResult(content, Margin, _surface?.Scale ?? 1f, Size);
}
