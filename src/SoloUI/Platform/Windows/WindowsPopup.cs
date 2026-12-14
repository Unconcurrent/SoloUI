using System.Drawing;

namespace SoloUI.Platform.Windows;

internal sealed class WindowsPopup(
    WindowsPlatform platform, ISurfaceEvents events, WindowsSurface owner, PopupPlacement placement)
    : WindowsSurface(platform, events, owner), IPlatformPopup
{
    private PopupPlacement _placement = placement;
    private RectangleF? _placed;

    private WindowsSurface OwnerSurface => Owner ?? throw new InvalidOperationException();

    internal bool GrabsInput => _placement.GrabsInput;

    internal Result<PlatformException> Show()
    {
        if (!Place())
        {
            return new(new PlatformException("Windows refused the initial placement of the popup."));
        }

        SetVisible(true, 4); // SW_SHOWNOACTIVATE
        if (Win32.IsWindowVisible(Handle) == 0)
        {
            return new(new PlatformException("Windows refused to show the popup."));
        }

        return default;
    }

    public Result<PlatformException> Reposition(in PopupPlacement placement)
    {
        var previous = _placement;
        _placement = placement;
        if (Visible && !Place())
        {
            _placement = previous;
            return new(new PlatformException("Windows refused to change the placement of the popup."));
        }
        return default;
    }

    protected override void DpiChanged(Win32.Rect suggested) => _ = Place();

    private bool Place()
    {
        var start = OwnerSurface.ScreenPoint(_placement.Anchor.Location);
        var end = OwnerSurface.ScreenPoint(new PointF(_placement.Anchor.Right, _placement.Anchor.Bottom));
        var anchor = Rectangle.FromLTRB(start.X, start.Y, end.X, end.Y);
        var monitorRect = new Win32.Rect { Left = anchor.Left, Top = anchor.Top, Right = anchor.Right, Bottom = anchor.Bottom };
        var work = Win32.GetMonitor(Win32.MonitorFromRect(in monitorRect, 2)).Work;
        var size = new Size(Math.Max(1, Pixel(_placement.Size.Width, Scale)), Math.Max(1, Pixel(_placement.Size.Height, Scale)));
        var workArea = Rectangle.FromLTRB(work.Left, work.Top, work.Right, work.Bottom);
        var rectangle = WindowsPopupPlacement.Place(_placement, anchor, size, workArea);
        if (Win32.SetWindowPos(Handle, 0, rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, Win32.NoActivateOrOrder) == 0)
        {
            return false;
        }

        var origin = OwnerSurface.ScreenPoint(PointF.Empty);
        _placed = new RectangleF((rectangle.X - origin.X) / OwnerSurface.Scale, (rectangle.Y - origin.Y) / OwnerSurface.Scale,
            rectangle.Width / OwnerSurface.Scale, rectangle.Height / OwnerSurface.Scale);
        QueueConfiguration();
        return true;
    }

    internal override void PublishChanges()
    {
        base.PublishChanges();
        if (_placed is { } rectangle)
        {
            _placed = null;
            Events.Placed(rectangle);
        }

    }

    internal override nint Dispatch(uint message, nuint wParam, nint lParam) =>
        message == 0x0021 ? 3 : base.Dispatch(message, wParam, lParam); // WM_MOUSEACTIVATE / MA_NOACTIVATE
}
