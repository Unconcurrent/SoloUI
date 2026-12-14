using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Visuals;

internal static class ToolboxCardPrimitives
{
    internal const float Padding = 8;

    internal static void Paint(Canvas canvas, RectangleF bounds, Theme theme, string title, string emptyText)
    {
        var face = RectangleF.Inflate(bounds, -theme.Metrics.BorderWidth, -theme.Metrics.BorderWidth);
        var text = RectangleF.Inflate(bounds, -Padding, -Padding);
        var fills = new RectangleFills(new(bounds, theme.Border),
            face.Width > 0 && face.Height > 0 ? new(face, theme.Popover) : default);
        if (text.Width <= 0 || text.Height <= 0)
        {
            fills.Paint(canvas);
            return;
        }
        var measured = canvas.MeasureString(title, theme.SectionHeaderFont, text.Size);
        float height = Math.Min(text.Height, measured.Height);
        var titleRun = new RectangleF(text.X, text.Y, text.Width, height);
        var emptyRun = new RectangleF(text.X, text.Y + height, text.Width, text.Height - height);
        fills.Paint(canvas);
        canvas.DrawString(title, theme.SectionHeaderFont, titleRun, theme.PopoverForeground);
        canvas.DrawString(emptyText, theme.Font, emptyRun, theme.MutedForeground);
    }
}
