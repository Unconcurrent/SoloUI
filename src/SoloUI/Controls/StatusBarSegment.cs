using System.Drawing;
using SoloUI.Text;

namespace SoloUI.Controls;

/// <summary>A selectable small-text status segment with vertical centring and ellipsis trimming.</summary>
public class StatusBarSegment : Label
{
    /// <summary>Gets the status segment design table, extending the label's editable values and events.</summary>
    public static new DesignTable<StatusBarSegment> DesignInfo { get; } =
        DesignTable.Extend<StatusBarSegment>(Label.DesignInfo, static () => new StatusBarSegment()).Build();

    /// <inheritdoc/>
    public override DesignTable Design => DesignInfo;

    /// <summary>Creates an empty segment without a Tab stop or padding.</summary>
    public StatusBarSegment()
    {
        VerticalTextAlignment = Alignment.Center;
        VerticalAlignment = Alignment.Stretch;
        Trimming = TextTrimming.CharacterEllipsis;
    }

    /// <summary>Uses the current small font unless an explicit font is inherited.</summary>
    protected override Font? DefaultFont(Theme theme) => theme.SmallFont;

    /// <summary>Uses the status text colour unless ForeColor is set.</summary>
    protected override Color DefaultForeColor(Theme theme) => theme.MutedForeground;

    /// <summary>Keeps the status row's own spacing rather than Label's vertical padding.</summary>
    protected override Thickness DefaultPadding(ThemeMetrics metrics) => Thickness.Zero;

    internal override Alignment DefaultVerticalTextAlignment => Alignment.Center;
    internal override TextTrimming DefaultTrimming => TextTrimming.CharacterEllipsis;
}
