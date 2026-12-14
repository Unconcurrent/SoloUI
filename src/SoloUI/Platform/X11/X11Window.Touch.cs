using System.Drawing;

namespace SoloUI.Platform.X11;

internal sealed partial class X11Window
{
    public bool SupportsTouchWindowInteraction => Capabilities.ProgrammaticPositioning;

    public IWindowTouchInteraction? BeginTouchWindowInteraction(in TouchInput down, Edges edges)
    {
        if (!Mapped || IsDisposed || Platform.HasPopupGrab || down.ScreenPixel is not { } pointer ||
            !Platform.Origins.TryGet(this, down.Origin, X11InputAuthority.Activation, out var origin) || origin.Button != 0)
        {
            return null;
        }
        var source = X11Coordinates.Translate(Connection, Window, Connection.Screen.Root, Point.Empty);
        if (!source.IsSuccess) { return null; }
        return new TouchWindowDrag(this, edges, pointer, new(source.Value, Configuration.PixelSize));
    }

    private sealed class TouchWindowDrag(X11Window window, Edges edges, Point pointer, Rectangle original) : IWindowTouchInteraction
    {
        public void Move(in TouchInput input)
        {
            if (!window.Mapped || window.IsDisposed || input.ScreenPixel is not { } point) { return; }
            int dx = point.X - pointer.X;
            int dy = point.Y - pointer.Y;
            bool left = (edges & Edges.Left) != 0, top = (edges & Edges.Top) != 0;
            int dw = left ? -dx : (edges & Edges.Right) != 0 ? dx : 0;
            int dh = top ? -dy : (edges & Edges.Bottom) != 0 ? dy : 0;
            var scale = window._scale;
            var wanted = new SizeF((original.Width + dw) / scale, (original.Height + dh) / scale);
            var size = X11Geometry.PixelSize(wanted, window._minimum, window._maximum, scale);
            int x = (left ? original.Right - size.Width : original.X) + (edges == Edges.None ? dx : 0);
            int y = (top ? original.Bottom - size.Height : original.Y) + (edges == Edges.None ? dy : 0);
            const uint position = 10 | (1 << 8) | (1 << 9) | (1 << 12);
            uint flags = edges == Edges.None ? position : position | (1 << 10) | (1 << 11);
            _ = window.Platform.Desktop.WindowManager.SendRequest(window.Window, "_NET_MOVERESIZE_WINDOW", flags,
                unchecked((uint)x), unchecked((uint)y), (uint)size.Width, (uint)size.Height);
        }
    }
}
