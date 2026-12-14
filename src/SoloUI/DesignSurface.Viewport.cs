using System.Drawing;

namespace SoloUI;

public sealed partial class DesignSurface
{
    internal readonly record struct Viewport(float Zoom, PointF Offset)
    {
        internal bool IsZoomed => Zoom > 1;

        internal Rectangle Target(Size pixels, float scale) => IsZoomed
            ? new(LayoutRounding.PhysicalEdge(Offset.X, scale), LayoutRounding.PhysicalEdge(Offset.Y, scale),
                LayoutRounding.RoundPhysical(pixels.Width * (double)Zoom), LayoutRounding.RoundPhysical(pixels.Height * (double)Zoom))
            : new(Point.Empty, pixels);

        internal PointF ToContent(PointF point, Size pixels, float scale)
        {
            if (!IsZoomed || pixels.Width <= 0 || pixels.Height <= 0) { return point; }
            var destination = Target(pixels, scale);
            return new((point.X - destination.X / scale) * pixels.Width / destination.Width,
                (point.Y - destination.Y / scale) * pixels.Height / destination.Height);
        }

        internal PointF ToView(PointF point, Size pixels, float scale)
        {
            if (!IsZoomed || pixels.Width <= 0 || pixels.Height <= 0) { return point; }
            var destination = Target(pixels, scale);
            return new(point.X * destination.Width / pixels.Width + destination.X / scale,
                point.Y * destination.Height / pixels.Height + destination.Y / scale);
        }
    }

    internal Viewport View { get; private set; }

    internal PointF ToContent(PointF point) => _window.Host is { } host
        ? View.ToContent(point, host.Configuration.PixelSize, host.Root.Scale) : point;

    internal PointF ToView(PointF point) => _window.Host is { } host
        ? View.ToView(point, host.Configuration.PixelSize, host.Root.Scale) : point;

    internal RectangleF ToView(RectangleF rect)
    {
        var start = ToView(rect.Location);
        var end = ToView(new PointF(rect.Right, rect.Bottom));
        return RectangleF.FromLTRB(start.X, start.Y, end.X, end.Y);
    }

    internal void PanAndZoom(float zoom, PointF contentAnchor, PointF viewAnchor)
    {
        if (_disposed || _window.Host is not { IsRetiring: false } host) { return; }
        zoom = Math.Clamp(zoom, 1, 4);
        var size = host.Configuration.Size;
        var offset = new PointF(Math.Clamp(viewAnchor.X - contentAnchor.X * zoom, size.Width * (1 - zoom), 0),
            Math.Clamp(viewAnchor.Y - contentAnchor.Y * zoom, size.Height * (1 - zoom), 0));
        var next = zoom > 1 ? new Viewport(zoom, offset) : default;
        if (next == View) { return; }
        var previous = View;
        View = next;
        host.Root.Router.ReframeDesignerPointer(previous, next, host.Configuration.PixelSize, host.Root.Scale);
        host.Frame.InvalidateDesignerView();
    }

    internal void ResetView() => PanAndZoom(1, PointF.Empty, PointF.Empty);
}
