using SoloUI.Drawing;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    private ulong? _paintedToolboxPopupRevision;

    internal ulong? PresentedToolboxPopupRevision { get; private set; }

    private void PaintToolboxPopup(SurfaceRoot window, Canvas canvas, float scale)
    {
        if (window.Owner.ActiveDesignSurface?.ToolboxPopupPaint is not { } paint ||
            paint.Host != _host || !window.Damage.Intersects(paint.Bounds)) { return; }

        canvas.BeginPaint(System.Drawing.Point.Empty, scale, window.Damage.Rectangles);
        try
        {
            paint.Paint(new PaintContext(canvas, paint.Bounds, window.EffectiveTheme, default, window.Root.Font));
            canvas.EndPaint();
            _paintedToolboxPopupRevision = paint.Revision;
        }
        finally { canvas.AbortPaint(); }
    }
}
