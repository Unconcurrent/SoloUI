using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Visuals;

/// <summary>A filled or stroked ellipse or path in a control's visual composition.</summary>
public sealed class Shape : VisualPart
{
    private readonly DrawingPath? _source;
    private readonly DrawingPath? _placed;
    private RectangleF _bounds;

    /// <summary>Creates an ellipse that fills its assigned bounds.</summary>
    public Shape() : base(typeof(Shape)) { }

    /// <summary>Copies path geometry in logical units relative to the part's arranged origin.</summary>
    /// <param name="path">The geometry to copy. Later changes to the caller's path are independent.</param>
    public Shape(DrawingPath path) : this()
    {
        ArgumentNullException.ThrowIfNull(path);
        _source = new();
        _source.Place(path, PointF.Empty);
        _placed = new();
    }

    /// <summary>Gets the explicit requested layout size. Empty lets the container assign the size.</summary>
    public SizeF DesiredSize
    {
        get;
        init
        {
            if (!float.IsFinite(value.Width) || !float.IsFinite(value.Height) || value.Width < 0 || value.Height < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            field = value;
        }
    }

    /// <summary>Gets the fill, with Empty using the owner's foreground and null skipping the fill.</summary>
    public Color? Fill { get; init; } = Color.Empty;

    /// <summary>Gets the optional stroke, with Empty using the owner's foreground.</summary>
    public Color? Stroke { get; init; }

    /// <summary>Gets the nonnegative finite stroke width in logical units.</summary>
    public float StrokeWidth
    {
        get;
        init
        {
            if (!float.IsFinite(value) || value < 0) { throw new ArgumentOutOfRangeException(nameof(value)); }
            field = value;
        }
    } = 1;

    /// <inheritdoc/>
    public override SizeF Measure(SizeF available) => DesiredSize;

    /// <inheritdoc/>
    public override void Arrange(RectangleF bounds)
    {
        if (_placed is { } placed && _source is { } source && (_bounds.Location != bounds.Location || placed.Segments.IsEmpty))
        {
            placed.Place(source, bounds.Location);
        }
        _bounds = bounds;
    }

    /// <inheritdoc/>
    public override void Paint(in PaintContext context)
    {
        var owner = Owner ?? throw new InvalidOperationException("Adopt a shape before painting it.");
        if (_placed is { } path)
        {
            if (Fill is { } fill) { context.Canvas.FillPath(path, fill.IsEmpty ? owner.ForeColor : fill); }
            if (Stroke is { } stroke) { context.Canvas.DrawPath(path, stroke.IsEmpty ? owner.ForeColor : stroke, StrokeWidth); }
        }
        else
        {
            if (Fill is { } fill) { context.Canvas.FillEllipse(_bounds, fill.IsEmpty ? owner.ForeColor : fill); }
            if (Stroke is { } stroke) { context.Canvas.DrawEllipse(_bounds, stroke.IsEmpty ? owner.ForeColor : stroke, StrokeWidth); }
        }
    }
}
