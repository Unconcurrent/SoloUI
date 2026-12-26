using SoloUI.Text;
using System.Drawing;
using System.Runtime.InteropServices;

namespace SoloUI.Drawing;

internal sealed partial class PathRasterizer
{
    private const int _samples = 16;
    private readonly PathFlattener _flattener = new();
    private int[] _active = [];
    private Crossing[] _crossings = [];
    private double[] _difference = [];
    private byte[] _mask = [];
    private int _firstColumn;
    private int _endColumn;

    internal void Fill(Canvas canvas, DrawingPath path, uint color, FillRule rule, TextCoverage.Plane? transfer = default,
        GradientSampler? gradient = null)
    {
        Rectangle clip = canvas.RasterBounds;
        if (clip.Width <= 0 || clip.Height <= 0) { return; }
        if (canvas.ExportTarget is { } capture && canvas.ExportBounds is { Width: > 0, Height: > 0 } captured)
        {
            if (gradient is not null) { capture.CannotRecord("The export target does not support this gradient."); }
            else { capture.Path(captured, path, ExportTransform(canvas), color, rule); }
            if (canvas.ExportCapture is not null) { return; }
        }
        _flattener.Build(path, canvas.PhysicalOrigin, canvas.Scale);
        Rasterize(clip, rule, canvas, color, default, transfer, gradient);
    }

    internal void Stroke(Canvas canvas, DrawingPath path, PhysicalPoint origin, float scale,
        uint color, double width, LineCap cap, LineJoin join)
    {
        Rectangle clip = canvas.RasterBounds;
        if (clip.Width <= 0 || clip.Height <= 0) { return; }
        if (canvas.ExportTarget is { } capture && canvas.ExportBounds is { Width: > 0, Height: > 0 } captured)
        {
            var transform = new DeviceTransform(scale, 0, 0, scale, origin.X, origin.Y);
            capture.Path(captured, path, transform, color, FillRule.NonZero, width / scale, cap, join);
            if (canvas.ExportCapture is not null) { return; }
        }
        _flattener.BuildStroke(path, origin, scale, width, cap, join);
        Rasterize(clip, FillRule.NonZero, canvas, color, default, default);
    }

    internal void StrokeLine(Canvas canvas, DevicePoint start, DevicePoint end, uint color, double width)
    {
        Rectangle clip = canvas.RasterBounds;
        if (clip.Width <= 0 || clip.Height <= 0) { return; }
        if (canvas.ExportTarget is { } capture && canvas.ExportBounds is { Width: > 0, Height: > 0 } captured)
        {
            capture.StrokeLine(captured, canvas.PhysicalOrigin.Add(start), canvas.PhysicalOrigin.Add(end), color, width);
            if (canvas.ExportCapture is not null) { return; }
        }
        _flattener.BuildLine(start, end, canvas.PhysicalOrigin, width);
        Rasterize(clip, FillRule.NonZero, canvas, color, default, default);
    }

    internal void FillMask(DrawingPath path, Point origin, float scale, int width, int height, Span<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        if (!float.IsFinite(scale) || scale <= 0) { throw new ArgumentOutOfRangeException(nameof(scale)); }
        long length = (long)width * height;
        if (length > destination.Length) { throw new ArgumentException("The coverage destination is too short.", nameof(destination)); }
        Span<byte> mask = destination[..(int)length];
        mask.Clear();
        if (width == 0 || height == 0) { return; }
        _flattener.Build(path, new PhysicalPoint(origin.X, origin.Y), scale);
        Rasterize(new(0, 0, width, height), FillRule.NonZero, null, 0, mask, default);
    }

    internal void FillGlyph(Canvas canvas, DrawingPath path, DevicePoint origin, double unit,
        uint color, TextCoverage.Plane? transfer)
    {
        Rectangle clip = canvas.RasterBounds;
        if (clip.Width <= 0 || clip.Height <= 0) { return; }
        _flattener.Build(path, origin, unit, true);
        Rasterize(clip, FillRule.NonZero, canvas, color, default, transfer);
    }

    internal void FillRounded(Canvas canvas, RoundedRectangleGeometry shape, uint color, GradientSampler? gradient = null)
    {
        Rectangle clip = canvas.RasterBounds;
        if (clip.Width <= 0 || clip.Height <= 0 || shape.Right <= clip.Left || shape.Left >= clip.Right
            || shape.Bottom <= clip.Top || shape.Top >= clip.Bottom) { return; }
        if (canvas.ExportTarget is { } capture && canvas.ExportBounds is { Width: > 0, Height: > 0 } captured)
        {
            if (gradient is not null) { capture.CannotRecord("The export target does not support this gradient."); }
            else { capture.Rounded(captured, shape, color); }
            if (canvas.ExportCapture is not null) { return; }
        }
        _flattener.BuildRounded(shape);
        Rasterize(clip, FillRule.EvenOdd, canvas, color, default, default, gradient, shape);
    }

    internal void FillEllipse(Canvas canvas, RectangleF bounds, uint color, double width = 0, GradientSampler? gradient = null)
    {
        Rectangle clip = canvas.RasterBounds;
        if (clip.Width <= 0 || clip.Height <= 0) { return; }
        if (canvas.ExportTarget is { } capture && canvas.ExportBounds is { Width: > 0, Height: > 0 } captured)
        {
            double x = bounds.Width * (double)canvas.Scale / 2;
            double y = bounds.Height * (double)canvas.Scale / 2;
            if (gradient is not null) { capture.CannotRecord("The export target does not support this gradient."); }
            else if (x > 0 && y > 0)
            {
                var center = canvas.PhysicalOrigin.Add(new(bounds.X * (double)canvas.Scale + x, bounds.Y * (double)canvas.Scale + y));
                capture.Ellipse(captured, center, x, y, color, width);
            }
            if (canvas.ExportCapture is not null) { return; }
        }
        if (width == 0 && gradient is null && TryFillSmallEllipse(canvas, bounds, color, clip)) { return; }
        _flattener.BuildEllipse(bounds, canvas.PhysicalOrigin, canvas.Scale, width);
        Rasterize(clip, FillRule.NonZero, canvas, color, default, default, gradient);
    }

    private static DeviceTransform ExportTransform(Canvas canvas) =>
        new(canvas.Scale, 0, 0, canvas.Scale, canvas.PhysicalOrigin.X, canvas.PhysicalOrigin.Y);

    private void Rasterize(Rectangle clip, FillRule rule, Canvas? canvas, uint color,
        Span<byte> destination, TextCoverage.Plane? transfer, GradientSampler? gradient = null,
        RoundedRectangleGeometry rounded = default)
    {
        List<PathEdge> edges = _flattener.Edges;
        if (edges.Count == 0) { return; }
        double minimumX = double.PositiveInfinity;
        double maximumX = double.NegativeInfinity;
        double maximumY = double.NegativeInfinity;
        foreach (PathEdge edge in edges)
        {
            double endX = edge.X + ((edge.Bottom - edge.Top) * edge.Slope);
            minimumX = Math.Min(minimumX, Math.Min(edge.X, endX));
            maximumX = Math.Max(maximumX, Math.Max(edge.X, endX));
            maximumY = Math.Max(maximumY, edge.Bottom);
        }

        int left = (int)Math.Clamp(Math.Floor(minimumX), clip.Left, clip.Right);
        int right = (int)Math.Clamp(Math.Ceiling(maximumX), clip.Left, clip.Right);
        int top = (int)Math.Clamp(Math.Floor(edges[0].Top), clip.Top, clip.Bottom);
        int bottom = (int)Math.Clamp(Math.Ceiling(maximumY), clip.Top, clip.Bottom);
        int width = right - left;
        if (width <= 0 || bottom <= top) { return; }
        EnsureCapacity(edges.Count, width);
        // Between the corners both contours run vertically. Repeat the first complete
        // row of coverage there, retaining the same fractional stroke and per-row clips.
        double inset = Math.Max(rounded.Radius, rounded.StrokeWidth);
        int straight = (int)Math.Clamp(Math.Ceiling(rounded.Top + inset), top, bottom);
        int stop = (int)Math.Clamp(Math.Floor(rounded.Bottom - inset), top, bottom);
        int next = 0;
        int activeCount = 0;
        for (int y = top; y < bottom; y++)
        {
            // Sparse paths can cross a wide clip but cover just a few pixels per scanline.
            _firstColumn = width;
            _endColumn = 0;
            for (int sample = 0; sample < _samples; sample++)
            {
                double position = y + ((sample + 0.5) / _samples);
                while (next < edges.Count && edges[next].Top <= position)
                {
                    if (edges[next].Bottom > position) { _active[activeCount++] = next; }
                    next++;
                }

                int count = CollectCrossings(edges, position, ref activeCount);
                if (count == 2)
                {
                    // One interval needs neither a sort nor a winding walk.
                    var a = _crossings[0];
                    var b = _crossings[1];
                    if (rule == FillRule.EvenOdd || a.Winding + b.Winding == 0)
                    {
                        if (a.X < b.X) { AddSpan(a.X, b.X, left, width); }
                        else { AddSpan(b.X, a.X, left, width); }
                    }
                }
                else if (count > 2)
                {
                    SortCrossings(count);
                    AddCrossingSpans(count, left, width, rule);
                }
            }

            int first = _firstColumn, end = _endColumn;
            if (first >= end) { continue; }
            double coverage = 0;
            for (int x = first; x < end; x++)
            {
                coverage += _difference[x];
                _mask[x] = (byte)Math.Floor((Math.Clamp(coverage / _samples, 0, 1) * 255) + 0.5);
                if (end - x > 8 && _difference[x + 1] == 0)
                {
                    // Between edge contributions the accumulated coverage is constant, including full interiors.
                    var deltas = MemoryMarshal.Cast<double, long>(_difference.AsSpan(x + 1, end - x - 1));
                    int length = deltas.IndexOfAnyExcept(0L);
                    if (length < 0) { length = end - x - 1; }
                    _mask.AsSpan(x + 1, length).Fill(_mask[x]);
                    x += length;
                }
            }

            // AddPixel also changes the first difference just beyond the covered interval.
            _difference.AsSpan(first, end - first + 1).Clear();
            var row = _mask.AsSpan(first, end - first);
            int offset = left + first;
            if (canvas is null) { row.CopyTo(destination.Slice((y * clip.Width) + offset, row.Length)); }
            else if (y == straight && stop > y + 1)
            {
                BlendStraight(canvas, rounded, offset, y, stop, row, color, gradient);
                y = stop - 1;
            }
            else if (gradient is { } brush) { canvas.BlendGradientRow(offset, y, row, brush); }
            else { canvas.BlendCoverageRow(offset, y, row, color, transfer); }
        }
    }

    private static void BlendStraight(Canvas canvas, RoundedRectangleGeometry shape, int x, int top, int bottom,
        ReadOnlySpan<byte> row, uint color, GradientSampler? gradient)
    {
        // A border leaves the middle untouched. Zero coverage can span most of a large window.
        int leftEnd = row.Length, rightStart = row.Length;
        if (shape.StrokeWidth > 0)
        {
            leftEnd = (int)Math.Clamp(Math.Ceiling(shape.Left + shape.StrokeWidth) - x, 0, row.Length);
            rightStart = (int)Math.Clamp(Math.Floor(shape.Right - shape.StrokeWidth) - x, leftEnd, row.Length);
        }
        for (int y = top; y < bottom; y++)
        {
            if (leftEnd != 0) Blend(x, y, row[..leftEnd]);
            if (rightStart != row.Length) Blend(x + rightStart, y, row[rightStart..]);
        }

        void Blend(int at, int y, ReadOnlySpan<byte> coverage)
        {
            if (gradient is { } brush) { canvas.BlendGradientRow(at, y, coverage, brush); }
            else { canvas.BlendCoverageRow(at, y, coverage, color); }
        }
    }

    private int CollectCrossings(List<PathEdge> edges, double position, ref int activeCount)
    {
        int count = 0;
        int i = 0;
        while (i < activeCount)
        {
            PathEdge edge = edges[_active[i]];
            if (edge.Bottom <= position)
            {
                _active[i] = _active[--activeCount];
                continue;
            }

            _crossings[count++] = new(edge.X + ((position - edge.Top) * edge.Slope), edge.Winding);
            i++;
        }

        return count;
    }

    private void AddCrossingSpans(int count, int left, int width, FillRule rule)
    {
        int winding = 0;
        double start = 0;
        for (int i = 0; i < count; i++)
        {
            bool inside = winding != 0;
            winding = rule == FillRule.EvenOdd ? winding ^ 1 : winding + _crossings[i].Winding;
            if (!inside && winding != 0) { start = _crossings[i].X; }
            else if (inside && winding == 0) { AddSpan(start, _crossings[i].X, left, width); }
        }
    }

    private void AddSpan(double start, double end, int left, int width)
    {
        start = Math.Clamp(start - left, 0, width);
        end = Math.Clamp(end - left, 0, width);
        if (end <= start) { return; }
        int first = (int)Math.Floor(start);
        int last = (int)Math.Floor(end);
        _firstColumn = Math.Min(_firstColumn, first);
        _endColumn = Math.Max(_endColumn, Math.Min(last + 1, width));
        if (first == last)
        {
            AddPixel(first, end - start);
            return;
        }

        AddPixel(first, 1 - (start - first));
        _difference[first + 1] += 1;
        _difference[last] -= 1;
        if (last < width) { AddPixel(last, end - last); }
    }

    private void AddPixel(int x, double coverage)
    {
        _difference[x] += coverage;
        _difference[x + 1] -= coverage;
    }

    private void EnsureCapacity(int edges, int width)
    {
        if (_active.Length < edges)
        {
            Array.Resize(ref _active, edges);
            Array.Resize(ref _crossings, edges);
        }

        if (_mask.Length < width)
        {
            Array.Resize(ref _mask, width);
            Array.Resize(ref _difference, width + 1);
        }
    }

    private readonly record struct Crossing(double X, int Winding);

    // Most subpixel rows cross only two or four edges. Keep comparisons concrete even on
    // WebAssembly, where the generic array sort can enter the interpreter for every row.
    private void SortCrossings(int count)
    {
        if (count > 32)
        {
            for (int i = (count / 2) - 1; i >= 0; i--) { Sift(i, count); }
            while (--count > 0)
            {
                (_crossings[0], _crossings[count]) = (_crossings[count], _crossings[0]);
                Sift(0, count);
            }
            return;
        }
        for (int i = 1; i < count; i++)
        {
            var entry = _crossings[i];
            int j = i;
            while (j > 0 && _crossings[j - 1].X > entry.X)
            {
                _crossings[j] = _crossings[j - 1];
                j--;
            }
            _crossings[j] = entry;
        }
    }

    private void Sift(int index, int count)
    {
        var entry = _crossings[index];
        while (index < count / 2)
        {
            int child = (2 * index) + 1;
            if (child + 1 < count && _crossings[child + 1].X > _crossings[child].X) { child++; }
            if (_crossings[child].X <= entry.X) { break; }
            _crossings[index] = _crossings[child];
            index = child;
        }
        _crossings[index] = entry;
    }
}
