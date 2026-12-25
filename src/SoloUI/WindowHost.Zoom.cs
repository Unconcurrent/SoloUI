using System.Drawing;

using SoloUI.Platform;

namespace SoloUI;

// The backend measures a surface in the system's logical pixels, and everything inside the surface in those of its content. They
// differ by the zoom, and only the host converts one into the other, so the pixels of both stay the same.
internal sealed partial class WindowHost
{
    private SurfaceConfiguration? _systemConfiguration;

    /// <summary>Gets how many logical pixels of the system one of the content covers.</summary>
    public float Zoom { get; internal set; } = 1f;

    internal void ChangeZoom(float zoom)
    {
        if (Zoom == zoom) { return; }
        Zoom = zoom;
        if (_systemConfiguration is not { } system) { return; }
        Configured(system);
        _application.Wake();
    }

    internal SizeF ToSystem(SizeF content) => Zoom == 1 ? content : new(content.Width * Zoom, content.Height * Zoom);
    internal PointF ToSystem(PointF content) => Zoom == 1 ? content : new(content.X * Zoom, content.Y * Zoom);
    internal RectangleF ToSystem(RectangleF content) => Zoom == 1 ? content : new(ToSystem(content.Location), ToSystem(content.Size));

    private SizeF ToContent(SizeF system) => Zoom == 1 ? system : new(system.Width / Zoom, system.Height / Zoom);
    private PointF ToContent(PointF system) => Zoom == 1 ? system : new(system.X / Zoom, system.Y / Zoom);
    private RectangleF ToContent(RectangleF system) => Zoom == 1 ? system : new(ToContent(system.Location), ToContent(system.Size));

    private SurfaceConfiguration ToContent(in SurfaceConfiguration system)
    {
        if (Zoom == 1) { return system; }
        var caption = system.NativeCaption;
        var insets = caption.VisibleInsets;
        return system with
        {
            Size = ToContent(system.Size),
            Scale = system.Scale * Zoom,
            SuggestedBounds = ToContent(system.SuggestedBounds),
            NativeCaption = caption with
            {
                VisibleInsets = new(insets.Left / Zoom, insets.Top / Zoom, insets.Right / Zoom, insets.Bottom / Zoom),
                Leading = caption.Leading / Zoom,
                Trailing = caption.Trailing / Zoom,
                Height = caption.Height / Zoom,
                RightPaintOutset = caption.RightPaintOutset / Zoom,
            },
        };
    }
}
