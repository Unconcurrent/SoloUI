using System.Drawing;

namespace SoloUI.Drawing;

internal sealed partial class PathRasterizer
{
    // Fractional scales can give each marker in a series a different phase. Reuse coverage
    // across frames, independently of destination, color and clipping. Limit both keys and bytes.
    private const int _ellipseLimit = 32;
    private readonly Dictionary<(double X, double Y, double Width, double Height), int> _ellipses = [];
    private byte[] _ellipseMasks = [];
    private int _ellipseBytes;

    private bool TryFillSmallEllipse(Canvas canvas, RectangleF bounds, uint color, Rectangle clip)
    {
        var origin = canvas.PhysicalOrigin;
        double scale = canvas.Scale;
        double width = bounds.Width * scale, height = bounds.Height * scale;
        if (width <= 0 || height <= 0 || width > _ellipseLimit || height > _ellipseLimit || origin.IsWide) { return false; }
        double x = bounds.X * scale, y = bounds.Y * scale;
        if (x < -int.MaxValue || x > int.MaxValue || y < -int.MaxValue || y > int.MaxValue) { return false; }
        long ix = (long)Math.Floor(x), iy = (long)Math.Floor(y);
        long left = ix + origin.X, top = iy + origin.Y;
        double dx = x - ix, dy = y - iy;
        int columns = (int)Math.Ceiling(dx + width), rows = (int)Math.Ceiling(dy + height);
        if (columns > _ellipseLimit || rows > _ellipseLimit) { return false; }
        if (left >= clip.Right || top >= clip.Bottom || left + columns <= clip.Left || top + rows <= clip.Top) { return true; }

        var key = (dx, dy, width, height);
        if (!_ellipses.TryGetValue(key, out int offset))
        {
            int length = columns * rows;
            if (_ellipses.Count >= 2048 || _ellipseBytes + length > 64 * 1024)
            {
                _ellipses.Clear();
                _ellipseBytes = 0;
            }
            offset = _ellipseBytes;
            if (_ellipseMasks.Length < offset + length)
            {
                Array.Resize(ref _ellipseMasks, Math.Min(65536, Math.Max(offset + length, Math.Max(256, _ellipseMasks.Length * 2))));
            }
            var mask = _ellipseMasks.AsSpan(offset, length);
            mask.Clear();
            _flattener.BuildEllipse(bounds, new(-ix, -iy), canvas.Scale, 0);
            Rasterize(new(0, 0, columns, rows), FillRule.NonZero, null, 0, mask, default);
            _ellipses.Add(key, offset);
            _ellipseBytes += length;
        }

        int start = (int)Math.Max(0, clip.Left - left);
        int count = (int)Math.Min(columns, clip.Right - left) - start;
        for (int row = (int)Math.Max(0, clip.Top - top); row < rows && top + row < clip.Bottom; row++)
        {
            var coverage = _ellipseMasks.AsSpan(offset + row * columns + start, count);
            canvas.BlendCoverageRow((int)(left + start), (int)(top + row), coverage, color);
        }
        return true;
    }
}
