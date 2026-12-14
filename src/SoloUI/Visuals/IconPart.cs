using System.Drawing;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Visuals;

/// <summary>Shows immutable icon artwork using the shared raster cache.</summary>
public sealed class IconPart : VisualPart
{
    private RectangleF _bounds;
    private float _size;

    /// <summary>Creates a visual for an icon imported before paint.</summary>
    public IconPart(Icon icon) : base(typeof(IconPart))
    {
        ArgumentNullException.ThrowIfNull(icon);
        Icon = icon;
    }

    /// <summary>Gets the immutable artwork shared by this presentation.</summary>
    public Icon Icon { get; private set; }

    internal void SetArtwork(Icon icon)
    {
        Owner?.VerifyPartOwnerAccess();
        if (Icon == icon) { return; }
        Icon = icon;
        Owner?.Invalidate(Affects.Paint);
    }

    /// <summary>Gets the explicit requested side length or null to use the theme icon size.</summary>
    public float? Size
    {
        get;
        init
        {
            if (value is { } size && (size < 0 || !float.IsFinite(size)))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            field = value;
        }
    }

    /// <summary>Gets the tint for currentColor, or Empty to use the owner's effective foreground.</summary>
    public Color Color { get; init; }

    internal bool UseSmallSize { get; init; }

    /// <inheritdoc/>
    public override void Prepare(PreparationContext context)
        => _size = ReadSize(context.Theme.Metrics);

    private float ReadSize(ThemeMetrics metrics) => Size ?? (UseSmallSize ? metrics.SmallIconSize : metrics.IconSize);

    /// <inheritdoc/>
    public override SizeF Measure(SizeF available) => new(_size, _size);

    /// <inheritdoc/>
    public override void Arrange(RectangleF bounds) => _bounds = bounds;

    /// <inheritdoc/>
    public override void Paint(in PaintContext context) => PaintIn(context, _bounds, _size);

    internal void PaintIn(in PaintContext context, RectangleF bounds) => PaintIn(context, bounds, ReadSize(context.Theme.Metrics));

    private void PaintIn(in PaintContext context, RectangleF bounds, float desired)
    {
        var owner = Owner ?? throw new InvalidOperationException("Adopt an icon presentation before painting it.");
        float size = MathF.Min(desired, MathF.Min(bounds.Width, bounds.Height));
        RectangleF box = new(bounds.X + ((bounds.Width - size) / 2), bounds.Y + ((bounds.Height - size) / 2), size, size);
        context.Canvas.DrawIcon(Icon, box, context.StateTextColor(Color.IsEmpty ? owner.ForeColor : Color));
    }
}
