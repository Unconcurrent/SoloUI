using System.Drawing;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsWindow
{
    public bool SupportsTouchWindowInteraction => true;

    public IWindowTouchInteraction? BeginTouchWindowInteraction(in TouchInput down, Edges edges)
    {
        if (down.ScreenPixel is not { } origin || ConfirmedState != WindowState.Normal ||
            !Platform.HasOrigin(this, down.Origin) || Win32.GetWindowRect(Handle, out var outer) == 0 ||
            Win32.GetClientRect(Handle, out var client) == 0)
        {
            return null;
        }
        return new TouchWindowDrag(this, origin, edges, outer, new(client.Width, client.Height), Dpi);
    }

    private sealed class TouchWindowDrag(WindowsWindow window, Point origin, Edges edges, Win32.Rect outer, Size client, uint initialDpi)
        : IWindowTouchInteraction
    {
        public void Move(in TouchInput input)
        {
            if (input.ScreenPixel is not { } point || window.Handle == 0 || window.ConfirmedState != WindowState.Normal) { return; }
            int dx = point.X - origin.X;
            int dy = point.Y - origin.Y;
            if (edges == Edges.None)
            {
                _ = Win32.SetWindowPos(window.Handle, 0, outer.Left + dx, outer.Top + dy, 0, 0, Win32.PositionOnly);
                return;
            }

            var dpi = window.Dpi;
            var scale = dpi / 96f;
            bool left = (edges & Edges.Left) != 0, top = (edges & Edges.Top) != 0;
            int widthChange = left ? -dx : (edges & Edges.Right) != 0 ? dx : 0;
            int heightChange = top ? -dy : (edges & Edges.Bottom) != 0 ? dy : 0;
            var target = window.ClampClientSize(new((client.Width + widthChange) / scale, (client.Height + heightChange) / scale), dpi);
            var decorated = dpi == initialDpi
                ? new Size(target.Width + outer.Width - client.Width, target.Height + outer.Height - client.Height)
                : window.AddFrame(target, dpi);
            int x = left ? outer.Right - decorated.Width : outer.Left;
            int y = top ? outer.Bottom - decorated.Height : outer.Top;
            _ = Win32.SetWindowPos(window.Handle, 0, x, y, decorated.Width, decorated.Height, Win32.NoActivateOrOrder);
        }
    }
}
