using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Platform.Wayland;

internal readonly record struct WaylandPopupGeometry(
    Rectangle Anchor, Size Size, uint AnchorPoint, uint Gravity, uint Adjustments, Point Offset)
{
    internal static WaylandPopupGeometry Create(in PopupPlacement placement, Size parentSize)
    {
        PixelGeometry.Validate(placement.Anchor);
        WaylandWindowSizing.ValidateRequested(placement.Size);
        if ((placement.Adjustments & ~(PopupAdjustments.Flip | PopupAdjustments.Slide | PopupAdjustments.Resize)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(placement), "Unknown popup adjustment.");
        }

        bool horizontal = placement.Side is PopupSide.Left or PopupSide.Right;
        int along = placement.Alignment switch
        {
            PopupAlignment.Start => -1,
            PopupAlignment.Center => 0,
            PopupAlignment.End => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(placement), "Unknown popup alignment."),
        };
        int side = placement.Side switch
        {
            PopupSide.Above or PopupSide.Left => -1,
            PopupSide.Below or PopupSide.Right => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(placement), "Unknown popup side."),
        };
        uint gravity = horizontal ? Point(side, -along) : Point(-along, side);
        uint adjustments = ((placement.Adjustments & PopupAdjustments.Flip) != 0 ? horizontal ? 4u : 8u : 0u)
            | ((placement.Adjustments & PopupAdjustments.Slide) != 0 ? horizontal ? 2u : 1u : 0u)
            | ((placement.Adjustments & PopupAdjustments.Resize) != 0 ? 48u : 0u);
        Rectangle bounds = PixelGeometry.Snap(placement.Anchor, default, 1, parentSize.Width, parentSize.Height);
        var x = FitAnchorAxis(bounds.X, bounds.Width, parentSize.Width, horizontal ? side : along);
        var y = FitAnchorAxis(bounds.Y, bounds.Height, parentSize.Height, horizontal ? along : side);
        Size size = WaylandWindowSizing.Requested(placement.Size, SizeF.Empty, SizeF.Empty);
        return new(new(x.Start, y.Start, x.Length, y.Length), size, Point(x.Edge, y.Edge), gravity, adjustments,
            new(x.Offset, y.Offset));
    }

    private static (int Start, int Length, int Edge, int Offset) FitAnchorAxis(int start, int length, int limit, int edge)
    {
        if (length > 0) { return (start, length, edge, 0); }
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        if (limit == 1)
        {
            // The only positive interval has a half-unit center. Use the exact boundary instead.
            return (0, 1, start == 0 ? -1 : 1, 0);
        }

        // Use a whole-unit center that stays fixed when the compositor flips the gravity.
        int inner = Math.Clamp(start - 1, 0, limit - 2);
        return (inner, 2, 0, start - (inner + 1));
    }

    private static uint Point(int horizontal, int vertical) => (horizontal, vertical) switch
    {
        (0, -1) => 1,
        (0, 1) => 2,
        (-1, 0) => 3,
        (1, 0) => 4,
        (-1, -1) => 5,
        (-1, 1) => 6,
        (1, -1) => 7,
        (1, 1) => 8,
        _ => 0,
    };
}
