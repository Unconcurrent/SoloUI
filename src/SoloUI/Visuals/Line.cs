using System.Drawing;

namespace SoloUI.Visuals;

/// <summary>A line between two points relative to the assigned composition bounds.</summary>
public sealed class Line : VisualPart
{
    private PointF _origin;

    /// <summary>Creates a line with finite endpoints in logical units.</summary>
    public Line(PointF start, PointF end) : base(typeof(Line))
    {
        if (!float.IsFinite(start.X) || !float.IsFinite(start.Y)) { throw new ArgumentOutOfRangeException(nameof(start)); }
        if (!float.IsFinite(end.X) || !float.IsFinite(end.Y)) { throw new ArgumentOutOfRangeException(nameof(end)); }
        Start = start;
        End = end;
    }

    /// <summary>Gets the starting point relative to the part's arranged origin.</summary>
    public PointF Start { get; }

    /// <summary>Gets the ending point relative to the part's arranged origin.</summary>
    public PointF End { get; }

    /// <summary>Gets the stroke colour, with Empty using the owning control's foreground.</summary>
    public Color Color { get; init; }

    /// <summary>Gets the nonnegative finite stroke width in logical units.</summary>
    public float Width
    {
        get;
        init
        {
            if (!float.IsFinite(value) || value < 0) { throw new ArgumentOutOfRangeException(nameof(value)); }
            field = value;
        }
    } = 1;

    /// <inheritdoc/>
    public override SizeF Measure(SizeF available) => new(Math.Max(0, Math.Max(Start.X, End.X)), Math.Max(0, Math.Max(Start.Y, End.Y)));

    /// <inheritdoc/>
    public override void Arrange(RectangleF bounds) => _origin = bounds.Location;

    /// <inheritdoc/>
    public override void Paint(in PaintContext context)
    {
        var owner = Owner ?? throw new InvalidOperationException("Adopt a line before painting it.");
        context.Canvas.DrawLine(At(Start), At(End), Color.IsEmpty ? owner.ForeColor : Color, Width);
    }

    private PointF At(PointF local) => new(
        (float)Math.Clamp((double)_origin.X + local.X, -float.MaxValue, float.MaxValue),
        (float)Math.Clamp((double)_origin.Y + local.Y, -float.MaxValue, float.MaxValue));
}
