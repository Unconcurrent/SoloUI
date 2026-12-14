using System.Drawing;
using OneFont;
using SoloUI.Drawing;

namespace SoloUI.Text;

internal sealed class GlyphPathSink(DrawingPath path) : IOutlineSink
{
    public void MoveTo(float x, float y) => path.MoveTo(new PointF(x, y));

    public void LineTo(float x, float y) => path.LineTo(new PointF(x, y));

    public void QuadTo(float cx, float cy, float x, float y) => path.QuadraticTo(new PointF(cx, cy), new PointF(x, y));

    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) =>
        path.CubicTo(new PointF(c1x, c1y), new PointF(c2x, c2y), new PointF(x, y));

    public void Close() => path.Close();
}
