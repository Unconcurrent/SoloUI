using System.Drawing;

namespace SoloUI.Drawing;

internal sealed partial class PathRasterizer
{
    internal void DrawSvg(Canvas canvas, DrawingPath path, DeviceTransform transform, uint color, FillRule rule,
        double width, LineCap cap, LineJoin join, bool recordOnly = false)
    {
        Rectangle clip = canvas.RasterBounds;
        if (clip.Width <= 0 || clip.Height <= 0 || color >> 24 == 0) { return; }
        if (canvas.ExportTarget is { } capture)
        {
            capture.Path(canvas.ExportBounds, path, transform, color, rule, width, cap, join);
            if (recordOnly || canvas.ExportCapture is not null) { return; }
        }
        if (width > 0) { _flattener.BuildStroke(path, default, 1, width, cap, join, transform); }
        else { _flattener.Build(path, default(DevicePoint), 1, false, transform); }
        Rasterize(clip, rule, canvas, color, default, default);
    }
}
