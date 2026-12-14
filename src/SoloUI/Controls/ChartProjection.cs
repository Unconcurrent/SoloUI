using System.Drawing;

namespace SoloUI.Controls;

internal readonly record struct ChartProjection(RectangleF Bounds, ChartAxis Domain, ChartAxis Value,
    ChartViewport Viewport, bool Horizontal)
{
    internal PointF Point(ChartPosition domain, double value) =>
        Project(Domain.Normalize(domain), Value.Normalize(new(value)));

    internal PointF Project(double domain, double value)
    {
        float x = Fraction(domain, Viewport.DomainStart, Viewport.DomainEnd, Domain.Reversed);
        float y = Fraction(value, Viewport.ValueStart, Viewport.ValueEnd, Value.Reversed);
        return Horizontal ? new(Bounds.Left + y * Bounds.Width, Bounds.Top + x * Bounds.Height)
            : new(Bounds.Left + x * Bounds.Width, Bounds.Bottom - y * Bounds.Height);
    }

    internal ChartPosition FirstDomain => Domain.At(Viewport.DomainStart);
    internal ChartPosition LastDomain => Domain.At(Viewport.DomainEnd);

    internal bool Contains(PointF point) =>
        point.X >= Bounds.Left && point.X <= Bounds.Right && point.Y >= Bounds.Top && point.Y <= Bounds.Bottom;

    private static float Fraction(double value, double start, double end, bool reversed)
    {
        double fraction = Math.Clamp((value - start) / (end - start), -1e7, 1e7);
        return (float)(reversed ? 1 - fraction : fraction);
    }
}

internal struct ChartExtent
{
    private ChartPosition _minimum;
    private ChartPosition _maximum;
    private bool _hasValue;

    internal void Include(ChartPosition position)
    {
        if (!_hasValue || position.CompareTo(_minimum) < 0) { _minimum = position; }
        if (!_hasValue || position.CompareTo(_maximum) > 0) { _maximum = position; }
        _hasValue = true;
    }

    internal readonly (ChartPosition Minimum, ChartPosition Maximum) Resolve(ChartDomainKind kind, ChartScale scale)
    {
        if (_hasValue) { return (_minimum, _maximum); }
        if (kind == ChartDomainKind.Calendar)
        {
            return (new(0, DateTime.UnixEpoch.Ticks), new(0, DateTime.UnixEpoch.Ticks + TimeSpan.TicksPerDay));
        }
        return scale == ChartScale.Logarithmic ? (new(1), new(10)) : (new(0), new(1));
    }
}
