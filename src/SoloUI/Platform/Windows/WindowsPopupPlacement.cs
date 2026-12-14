using System.Drawing;

namespace SoloUI.Platform.Windows;

internal static class WindowsPopupPlacement
{
    internal static Rectangle Place(PopupPlacement placement, Rectangle anchor, Size size, Rectangle work)
    {
        var across = placement.Side is PopupSide.Left or PopupSide.Right;
        var before = placement.Side is PopupSide.Left or PopupSide.Above;
        var mainStart = across ? anchor.Left : anchor.Top;
        var mainEnd = across ? anchor.Right : anchor.Bottom;
        var workStart = across ? work.Left : work.Top;
        var workEnd = across ? work.Right : work.Bottom;
        var length = across ? size.Width : size.Height;
        var crossLength = across ? size.Height : size.Width;
        var crossStart = across ? anchor.Top : anchor.Left;
        var crossSpan = across ? anchor.Height : anchor.Width;
        var workCrossStart = across ? work.Top : work.Left;
        var workCrossEnd = across ? work.Bottom : work.Right;
        var adjust = placement.Adjustments;
        var roomBefore = mainStart - workStart;
        var roomAfter = workEnd - mainEnd;
        if ((adjust & PopupAdjustments.Flip) != 0 &&
            (before ? roomBefore < length && roomAfter > roomBefore : roomAfter < length && roomBefore > roomAfter))
        {
            before = !before;
        }

        if ((adjust & PopupAdjustments.Resize) != 0)
        {
            length = Math.Clamp(before ? roomBefore : roomAfter, 1, length);
            crossLength = Math.Clamp(workCrossEnd - workCrossStart, 1, crossLength);
        }

        var main = before ? mainStart - length : mainEnd;
        var cross = crossStart + (placement.Alignment switch
        {
            PopupAlignment.Center => (crossSpan - crossLength) / 2,
            PopupAlignment.End => crossSpan - crossLength,
            _ => 0,
        });
        if ((adjust & PopupAdjustments.Slide) != 0)
        {
            cross = Math.Clamp(cross, workCrossStart, Math.Max(workCrossStart, workCrossEnd - crossLength));
        }
        else if ((adjust & PopupAdjustments.Resize) != 0)
        {
            var end = Math.Min(workCrossEnd, cross + crossLength);
            cross = Math.Max(workCrossStart, cross);
            crossLength = Math.Max(1, end - cross);
        }

        return across ? new(main, cross, length, crossLength) : new(cross, main, crossLength, length);
    }
}
