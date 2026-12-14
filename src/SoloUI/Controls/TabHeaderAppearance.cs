using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Controls;

/// <summary>Paints tab faces and indicators within the tab strip's existing header allocations.</summary>
public sealed record TabHeaderAppearance
{
    /// <summary>Gets the fill of an unselected header.</summary>
    public required RelativeLinearGradient Inactive { get; init; }

    /// <summary>Gets the fill of an unselected header under the pointer.</summary>
    public required RelativeLinearGradient Hovered { get; init; }

    /// <summary>Gets the fill of the selected header.</summary>
    public required RelativeLinearGradient Selected { get; init; }

    /// <summary>Gets the optional outline colour of a header face.</summary>
    public Color Outline { get; init; }

    /// <summary>Gets the top corner radius of the face in logical units.</summary>
    public float CornerRadius { get; init => field = Extent(value); }

    /// <summary>Gets the vertical space above the face in logical units.</summary>
    public float TopInset { get; init => field = Extent(value); }

    /// <summary>Gets the space on each side of the face in logical units.</summary>
    public float SideInset { get; init => field = Extent(value); }

    /// <summary>Gets the size of the selection line in logical units.</summary>
    public float SelectionLineHeight { get; init => field = Extent(value); } = 1;

    /// <summary>Places the selection line at the bottom of the face when set.</summary>
    public bool SelectionLineAtBottom { get; init; }

    /// <summary>Gets the selection line colour. An empty value uses the primary theme role.</summary>
    public Color SelectionLineColor { get; init; }

    /// <summary>Gets the maximum width of the running indicator, measured from the header's leading inset.</summary>
    public float RunningIndicatorWidth { get; init => field = Extent(value); } = float.MaxValue;

    private static float Extent(float value) => float.IsFinite(value) && value >= 0
        ? value : throw new ArgumentOutOfRangeException(nameof(value));
}
