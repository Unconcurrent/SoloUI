using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Text;

namespace SoloUI.Visuals;

public partial class Text
{
    private float _trailingSide;
    private float _trailingWidth;

    internal Icon? TrailingIcon { get; set; }

    private void PrepareTrailingIcon(ThemeMetrics metrics, float fontSize, float width)
    {
        _trailingSide = _trailingWidth = 0;
        if (TrailingIcon is null || LayoutSource.Length == 0) { return; }

        float side = Math.Min(metrics.SmallIconSize, fontSize);
        float reserve = side + metrics.IconGap;
        if (width <= reserve) { return; }

        _trailingSide = side;
        _trailingWidth = reserve;
    }

    private void PaintTrailingIcon(Canvas canvas, TextLayoutBuffer layout, RectangleF bounds, DevicePoint origin, Color ink)
    {
        if (TrailingIcon is not { } icon || _trailingSide <= 0) { return; }
        var lines = layout.Lines;
        for (int index = lines.Length - 1; index >= 0; index--)
        {
            var line = lines[index];
            if (line.Run.Glyphs.IsEmpty) { continue; }

            var side = (float)Math.Min(_trailingSide, line.Height);
            float left = (float)(origin.X + line.X + line.Width) + (_trailingWidth - _trailingSide);
            float top = (float)(origin.Y + line.Y + (line.Height - side) / 2);
            if (left + side <= bounds.Right + 0.001f)
            {
                using var clip = canvas.Clip(bounds);
                canvas.DrawIcon(icon, new RectangleF(left, top, side, side), ink);
            }
            return;
        }
    }
}
