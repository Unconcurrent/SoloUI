using System.Drawing;

namespace SoloUI.Platform.MacOS;

internal static class MacPopupGeometry
{
    // Compute in top-left owner space. Convert to AppKit screen space only at the native boundary.
    internal static RectangleF Place(in PopupPlacement request, RectangleF available)
    {
        var placed = Position(request.Anchor, request.Size, request.Side, request.Alignment);
        if (available.Width <= 0 || available.Height <= 0) { return placed; }
        bool vertical = request.Side is PopupSide.Above or PopupSide.Below;
        if ((request.Adjustments & PopupAdjustments.Flip) != 0)
        {
            var other = Position(request.Anchor, request.Size, Opposite(request.Side), request.Alignment);
            if (Overflow(other, available) < Overflow(placed, available)) { placed = other; }
        }

        if ((request.Adjustments & PopupAdjustments.Slide) != 0)
        {
            if (vertical)
            {
                placed.X = Math.Clamp(placed.X, available.Left, Math.Max(available.Left, available.Right - placed.Width));
            }
            else
            {
                placed.Y = Math.Clamp(placed.Y, available.Top, Math.Max(available.Top, available.Bottom - placed.Height));
            }
        }

        if ((request.Adjustments & PopupAdjustments.Resize) == 0) { return placed; }
        float left = Math.Clamp(placed.Left, available.Left, available.Right - Math.Min(1, available.Width));
        float top = Math.Clamp(placed.Top, available.Top, available.Bottom - Math.Min(1, available.Height));
        float right = Math.Clamp(placed.Right, left + Math.Min(1, available.Right - left), available.Right);
        float bottom = Math.Clamp(placed.Bottom, top + Math.Min(1, available.Bottom - top), available.Bottom);
        return RectangleF.FromLTRB(left, top, right, bottom);
    }

    private static RectangleF Position(RectangleF anchor, SizeF size, PopupSide side, PopupAlignment alignment)
    {
        bool vertical = side is PopupSide.Above or PopupSide.Below;
        if (vertical)
        {
            return new(Align(anchor.Left, anchor.Width, size.Width, alignment),
                side == PopupSide.Above ? anchor.Top - size.Height : anchor.Bottom, size.Width, size.Height);
        }
        return new(side == PopupSide.Left ? anchor.Left - size.Width : anchor.Right,
            Align(anchor.Top, anchor.Height, size.Height, alignment), size.Width, size.Height);
    }

    private static float Align(float start, float extent, float size, PopupAlignment alignment) => alignment switch
    {
        PopupAlignment.Center => start + ((extent - size) / 2),
        PopupAlignment.End => start + extent - size,
        _ => start,
    };

    private static PopupSide Opposite(PopupSide side) => side switch
    {
        PopupSide.Above => PopupSide.Below,
        PopupSide.Below => PopupSide.Above,
        PopupSide.Left => PopupSide.Right,
        _ => PopupSide.Left,
    };

    private static float Overflow(RectangleF rect, RectangleF area) =>
        Math.Max(0, area.Left - rect.Left) + Math.Max(0, rect.Right - area.Right)
        + Math.Max(0, area.Top - rect.Top) + Math.Max(0, rect.Bottom - area.Bottom);
}