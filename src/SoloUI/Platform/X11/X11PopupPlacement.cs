using System.Drawing;

namespace SoloUI.Platform.X11;

internal static class X11PopupPlacement
{
    internal static Rectangle Place(in PopupPlacement placement, Point ownerOrigin, float scale, Rectangle available)
    {
        var anchor = placement.Anchor;
        var nativeAnchor = Rectangle.FromLTRB(ownerOrigin.X + LayoutRounding.PhysicalEdge(anchor.Left, scale),
            ownerOrigin.Y + LayoutRounding.PhysicalEdge(anchor.Top, scale),
            ownerOrigin.X + LayoutRounding.PhysicalEdge(anchor.Right, scale),
            ownerOrigin.Y + LayoutRounding.PhysicalEdge(anchor.Bottom, scale));
        Size size = X11Geometry.PixelSize(placement.Size, SizeF.Empty, SizeF.Empty, scale);
        var rectangle = Position(nativeAnchor, size, placement.Side, placement.Alignment);
        if ((placement.Adjustments & PopupAdjustments.Flip) != 0)
        {
            var opposite = Position(nativeAnchor, size, Opposite(placement.Side), placement.Alignment);
            if (Overflow(opposite, available) < Overflow(rectangle, available)) { rectangle = opposite; }
        }
        if ((placement.Adjustments & PopupAdjustments.Slide) != 0)
        {
            if (placement.Side is PopupSide.Below or PopupSide.Above)
            {
                rectangle.X = Math.Clamp(rectangle.X, available.Left, Math.Max(available.Left, available.Right - rectangle.Width));
            }
            else
            {
                rectangle.Y = Math.Clamp(rectangle.Y, available.Top, Math.Max(available.Top, available.Bottom - rectangle.Height));
            }
        }
        if ((placement.Adjustments & PopupAdjustments.Resize) != 0 && available.Width > 0 && available.Height > 0)
        {
            int x = Math.Clamp(rectangle.X, available.Left, available.Right - 1);
            int y = Math.Clamp(rectangle.Y, available.Top, available.Bottom - 1);
            int right = Math.Clamp(rectangle.Right, x + 1, available.Right);
            int bottom = Math.Clamp(rectangle.Bottom, y + 1, available.Bottom);
            rectangle = Rectangle.FromLTRB(x, y, right, bottom);
        }
        return rectangle;
    }

    private static Rectangle Position(Rectangle anchor, Size size, PopupSide side, PopupAlignment alignment) => side switch
    {
        PopupSide.Below => new(Align(anchor.Left, anchor.Width, size.Width, alignment), anchor.Bottom, size.Width, size.Height),
        PopupSide.Above => new(Align(anchor.Left, anchor.Width, size.Width, alignment), anchor.Top - size.Height, size.Width, size.Height),
        PopupSide.Right => new(anchor.Right, Align(anchor.Top, anchor.Height, size.Height, alignment), size.Width, size.Height),
        PopupSide.Left => new(anchor.Left - size.Width, Align(anchor.Top, anchor.Height, size.Height, alignment), size.Width, size.Height),
        _ => throw new ArgumentOutOfRangeException(nameof(side)),
    };

    private static int Align(int start, int anchor, int popup, PopupAlignment alignment) => alignment switch
    {
        PopupAlignment.Start => start,
        PopupAlignment.Center => start + (anchor - popup) / 2,
        PopupAlignment.End => start + anchor - popup,
        _ => throw new ArgumentOutOfRangeException(nameof(alignment)),
    };

    private static PopupSide Opposite(PopupSide side) => side switch
    {
        PopupSide.Below => PopupSide.Above,
        PopupSide.Above => PopupSide.Below,
        PopupSide.Right => PopupSide.Left,
        PopupSide.Left => PopupSide.Right,
        _ => throw new ArgumentOutOfRangeException(nameof(side)),
    };

    private static int Overflow(Rectangle rectangle, Rectangle available) =>
        Math.Max(0, available.Left - rectangle.Left) + Math.Max(0, rectangle.Right - available.Right) +
        Math.Max(0, available.Top - rectangle.Top) + Math.Max(0, rectangle.Bottom - available.Bottom);
}
