// Design: Separator.
// Look: A 1 px Border line. Horizontal fills the width with 4 above and below; vertical fills the height. In a Toolbar
//   it is 16 long, vertical, with 4 on each side; in a Menu it is horizontal with 4 above and below and spans the full
//   popup width. SPECIFICATION.md wins on any conflict; sizes are logical units, colours are theme roles.

using System.Drawing;
using SoloUI.Visuals;

namespace SoloUI.Controls;

/// <summary>A theme Border line separating neighbouring content.</summary>
public partial class Separator : Control
{
    private Orientation _orientation;

    /// <summary>Gets the immutable separator design table.</summary>
    public static new DesignTable<Separator> DesignInfo { get; } =
        DesignTable.Extend<Separator>(Control.DesignInfo, static () => new Separator())
            .Value(nameof(Orientation), static separator => separator.Orientation,
                static (separator, value) => separator.Orientation = value,
                static (Separator separator, out Orientation value) => (value = separator.Orientation) != Orientation.Horizontal,
                static separator => separator.Orientation = Orientation.Horizontal,
                static (_, value) => $"global::SoloUI.Orientation.{value}")
            .Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Creates a horizontal separator with automatic size and theme-derived spacing.</summary>
    public Separator() => Composition.Add(new PreparedLine(ResolveRule, MeasureRule), CompositionLayer.Content);

    /// <summary>Gets or sets the line direction, Horizontal by default.</summary>
    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            ThrowIfTerminal();
            if (value is not (Orientation.Horizontal or Orientation.Vertical)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            SetPlacement(ref _orientation, value);
        }
    }

    /// <inheritdoc/>
    protected override Alignment DefaultHorizontalAlignment() => IsVertical ? Alignment.Start : Alignment.Stretch;

    /// <inheritdoc/>
    protected override Alignment DefaultVerticalAlignment() => IsVertical ? Alignment.Stretch : Alignment.Start;

    /// <summary>Uses the Border colour unless ForeColor is set.</summary>
    protected override Color DefaultForeColor(Theme theme) => theme.Border;

    /// <summary>Uses one spacing unit on either side of the line.</summary>
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => IsVertical
        ? new(metrics.SpacingUnit, 0) : new(0, metrics.SpacingUnit);

    internal Orientation? HostOrientation => Parent switch
    {
        Toolbar => Orientation.Vertical,
        Menu => Orientation.Horizontal,
        _ => null,
    };

    private bool IsVertical => (HostOrientation ?? _orientation) == Orientation.Vertical;

    private SizeF MeasureRule()
    {
        float width = EffectiveTheme.Metrics.BorderWidth;
        return IsVertical ? new(width, 16) : new(0, width);
    }

    private LineStroke ResolveRule(in RectangleF bounds, in PaintContext context)
    {
        float width = context.Theme.Metrics.BorderWidth;
        bool horizontal = !IsVertical;
        PointF start = horizontal
            ? new(bounds.X, bounds.Y + (width / 2)) : new(bounds.X + (width / 2), bounds.Y);
        PointF end = horizontal ? new(bounds.Right, start.Y) : new(start.X, bounds.Bottom);
        Color ink = context.State == VisualState.Disabled
            ? context.Theme.StateColor(ForeColor, VisualState.Disabled) : ForeColor;
        return new(start, end, ink, width);
    }
}
