using System.Drawing;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsWindow
{
    protected override bool TracksDesktopPlacement => options.TrackDesktopPlacement;

    protected override DesktopWindowPosition? DesktopPosition =>
        TracksDesktopPlacement && ConfirmedState == WindowState.Normal && Win32.GetWindowRect(Handle, out var outer) != 0
            ? new(DesktopCoordinates.Windows, new(outer.Left, outer.Top)) : null;

    internal static Rectangle? StartupFrame(WindowOptions options, Size size)
    {
        if (options.StartupPlacement?.Position is not { Coordinates: DesktopCoordinates.Windows } position) { return null; }
        return VisibleFrame(position.Origin, size);
    }

    private static Rectangle VisibleFrame(PointF origin, Size size)
    {
        var frame = new Rectangle(Pixel(origin.X, 1), Pixel(origin.Y, 1), size.Width, size.Height);
        if (InWorkArea(frame.Left, frame.Top) && InWorkArea(frame.Right - 1, frame.Top) &&
            InWorkArea(frame.Left, frame.Bottom - 1) && InWorkArea(frame.Right - 1, frame.Bottom - 1))
        {
            return frame;
        }

        var proposed = new Win32.Rect { Left = frame.Left, Top = frame.Top, Right = frame.Right, Bottom = frame.Bottom };
        var work = Win32.GetMonitor(Win32.MonitorFromRect(in proposed, 2)).Work;
        return work.Width > 0 && work.Height > 0
            ? Rectangle.Round(DesktopWindowPlacement.Fit(new(work.Left, work.Top, work.Width, work.Height), origin, size))
            : frame;
    }

    private static bool InWorkArea(int x, int y)
    {
        var point = new Win32.Rect { Left = x, Top = y, Right = x + 1, Bottom = y + 1 };
        var work = Win32.GetMonitor(Win32.MonitorFromRect(in point, 0)).Work;
        return x >= work.Left && x < work.Right && y >= work.Top && y < work.Bottom;
    }

    internal void ApplyStartupPlacement(SizeF size)
    {
        if (options.StartupPlacement is null || Win32.GetWindowRect(Handle, out var current) == 0)
        {
            RequestSize(size);
            return;
        }
        var intended = AddFrame(ClampClientSize(size, Dpi), Dpi);
        var origin = options.StartupPlacement?.Position is { Coordinates: DesktopCoordinates.Windows } saved
            ? saved.Origin : new PointF(current.Left, current.Top);
        var fitted = VisibleFrame(origin, intended);
        if (Win32.SetWindowPos(Handle, 0, fitted.X, fitted.Y, fitted.Width, fitted.Height, Win32.NoActivateOrOrder) == 0)
        {
            RequestSize(size);
        }
        QueueConfiguration();
    }
}
