using System.Drawing;

namespace SoloUI.Platform;

internal enum DesktopCoordinates { Windows = 1, X11, AppKit }

internal readonly record struct DesktopWindowPosition(DesktopCoordinates Coordinates, PointF Origin);

internal readonly record struct DesktopWindowPlacement(SizeF Size, DesktopWindowPosition? Position)
{
    internal static RectangleF Fit(RectangleF work, PointF origin, SizeF size)
    {
        var width = Math.Min(work.Width, size.Width);
        var height = Math.Min(work.Height, size.Height);
        return new(Math.Clamp(origin.X, work.Left, work.Right - width),
            Math.Clamp(origin.Y, work.Top, work.Bottom - height), width, height);
    }
}
