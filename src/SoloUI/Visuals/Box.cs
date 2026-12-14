using System.Drawing;

namespace SoloUI.Visuals;

/// <summary>A filled rectangle with an optional themed border, drawn through the common Canvas.</summary>
public sealed class Box() : VisualPart(typeof(Box)), IProjectedLeafVisual
{
    private RectangleF _bounds;

    /// <summary>Gets the explicit fill, or Empty to use the owning control's effective background.</summary>
    public Color Fill { get; init; }

    /// <summary>Gets whether to draw the theme's border.</summary>
    public bool Border { get; init; }

    /// <summary>Gets whether the fill uses the owning control's interaction-state mix.</summary>
    public bool TintWithState { get; init; }

    /// <summary>Gets the optional corner radius. Null uses the theme, and zero draws square corners.</summary>
    public float? CornerRadius
    {
        get;
        init
        {
            if (value is { } radius && (!float.IsFinite(radius) || radius < 0))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            field = value;
        }
    }

    // Resolve against the arranged logical bounds before Canvas snaps their edges.
    internal bool UseHalfShortSideRadius { get; init; }

    internal Func<Theme, Color>? ThemeFill { get; init; }

    // The logical strip starts before Canvas snaps either edge.
    internal bool UseBottomBorderHeight { get; init; }

    /// <inheritdoc/>
    public override SizeF Measure(SizeF available) => SizeF.Empty;

    /// <inheritdoc/>
    public override void Arrange(RectangleF bounds) => _bounds = bounds;

    /// <inheritdoc/>
    public override void Paint(in PaintContext context) => PaintIn(context, _bounds);

    void IProjectedLeafVisual.PaintProjected(in PaintContext context, in RectangleF bounds) => PaintIn(in context, bounds);

    internal void PaintIn(in PaintContext context, RectangleF bounds)
    {
        var owner = Owner ?? throw new InvalidOperationException("Adopt a box before painting it.");
        var theme = context.Theme;
        Color fill = ResolveFill(owner, theme);
        if (UseBottomBorderHeight)
        {
            float thickness = MathF.Min(bounds.Height, theme.Metrics.BorderWidth);
            bounds = new RectangleF(bounds.X, bounds.Bottom - thickness, bounds.Width, thickness);
        }

        float radius = UseHalfShortSideRadius
            ? MathF.Min(bounds.Width, bounds.Height) / 2
            : CornerRadius ?? context.Theme.Metrics.CornerRadius;
        if (!fill.IsEmpty)
        {
            context.Canvas.FillRoundedRectangle(bounds, radius, TintWithState ? context.StateColor(fill) : fill);
        }
        if (Border)
        {
            context.Canvas.DrawRoundedRectangle(bounds, radius, context.Theme.Border, context.Theme.Metrics.BorderWidth);
        }
    }

    internal bool TryGetSolidFill(Control owner, out Color fill)
    {
        var theme = owner.EffectiveTheme;
        fill = ResolveFill(owner, theme);
        if (UseBottomBorderHeight || UseHalfShortSideRadius || (CornerRadius ?? theme.Metrics.CornerRadius) != 0 || Border)
        {
            return false;
        }
        if (TintWithState && !fill.IsEmpty) { fill = theme.StateColor(fill, owner.VisualState); }
        return true;
    }

    private Color ResolveFill(Control owner, Theme theme) => Fill.IsEmpty ? ThemeFill?.Invoke(theme) ?? owner.BackColor : Fill;
}
