using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Drawing;

/// <summary>Persistent transparent pixels painted over a <see cref="PaintBox"/> background.</summary>
/// <remarks>
/// The first stroke fixes the pixel density. Resizing reveals or clips pixels without discarding them.
/// A change of display scale resamples the layer for display. A stroke blends its ink only once at overlaps.
/// Undo keeps up to 32 operations and approximately 32 MiB of previous tiles, plus the latest operation.
/// </remarks>
public sealed class DrawingSurface
{
    private const int _side = 64;
    private const int _pixels = _side * _side;
    private const int _tileBudget = 32 * 1024 * 1024 / (_pixels * 4);
    private readonly PaintBox _owner;
    private readonly Dictionary<Point, Bitmap> _tiles = [];
    private readonly Dictionary<Point, byte[]> _masks = [];
    private readonly Stack<byte[]> _available = [];
    private readonly LinkedList<Dictionary<Point, Bitmap?>> _history = [];
    private Dictionary<Point, Bitmap?>? _stroke;
    private int _saved;
    private PointF _last;
    private float _scale;
    private double _radius;
    private uint _ink;

    internal DrawingSurface(PaintBox owner) => _owner = owner;

    /// <summary>Gets whether the layer contains no painted tiles.</summary>
    public bool IsEmpty => _tiles.Count == 0;

    /// <summary>Gets whether a stroke or clear can be undone.</summary>
    public bool CanUndo => _history.Count != 0;

    /// <summary>Starts a round brush stroke with a dot, in local logical coordinates.</summary>
    public void BeginStroke(PointF point, Color color, float width)
    {
        _owner.VerifyPartOwnerAccess();
        Validate(point);
        if (!float.IsFinite(width) || width <= 0) { throw new ArgumentOutOfRangeException(nameof(width)); }
        uint ink = PixelOperations.Premultiply(color);
        EndStroke();
        if (_scale == 0) { _scale = _owner.Surface?.Scale ?? 1; }
        _last = point;
        _ink = ink;
        _radius = (double)width * _scale / 2;
        _stroke = [];
        Draw(point, point);
    }

    /// <summary>Extends the current stroke without replaying any previous segment.</summary>
    public void LineTo(PointF point)
    {
        _owner.VerifyPartOwnerAccess();
        Validate(point);
        if (_stroke is null) { throw new InvalidOperationException("Begin a stroke before extending it."); }
        if (point == _last) { return; }
        Draw(_last, point);
        _last = point;
    }

    /// <summary>Finishes the current stroke as one undoable operation.</summary>
    public void EndStroke()
    {
        _owner.VerifyPartOwnerAccess();
        if (_stroke is null) { return; }
        _stroke = null;
        foreach (var mask in _masks.Values)
        {
            if (_available.Count == 128) { break; }
            _available.Push(mask);
        }
        _masks.Clear();
        Trim();
    }

    /// <summary>Clears all retained pixels, including any outside the current bounds.</summary>
    public void Clear()
    {
        EndStroke();
        if (IsEmpty) { return; }
        Dictionary<Point, Bitmap?> previous = [];
        foreach (var tile in _tiles) { previous.Add(tile.Key, tile.Value); }
        _history.AddLast(previous);
        _saved += previous.Count;
        _tiles.Clear();
        Trim();
        _owner.RequestRepaint();
    }

    /// <summary>Reverses the last stroke or clear. Returns false when there is nothing to undo.</summary>
    public bool Undo()
    {
        EndStroke();
        if (_history.Last is not { } last) { return false; }
        foreach (var (key, original) in last.Value)
        {
            if (_tiles.Remove(key, out var current)) { current.Dispose(); }
            if (original is not null) { _tiles.Add(key, original); }
        }
        _saved -= last.Value.Count;
        _history.RemoveLast();
        _owner.RequestRepaint();
        return true;
    }

    /// <summary>Copies the layer inside the current box at its original pixel density. The caller owns the result.</summary>
    public Bitmap Snapshot()
    {
        _owner.VerifyPartOwnerAccess();
        var size = SizeInPixels();
        var image = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height));
        foreach (var (key, tile) in _tiles)
        {
            int width = Math.Min(_side, size.Width - key.X);
            int height = Math.Min(_side, size.Height - key.Y);
            if (width <= 0) { continue; }
            for (int row = 0; row < height; row++)
            {
                tile.Pixels.Slice(row * tile.Stride, width * 4)
                    .CopyTo(image.WritablePixels[((key.Y + row) * image.Stride + key.X * 4)..]);
            }
        }
        return image;
    }

    private Size SizeInPixels()
    {
        float scale = _scale > 0 ? _scale : _owner.Surface?.Scale ?? 1;
        var area = _owner.LocalBounds;
        return new(checked((int)Math.Ceiling(area.Width * scale)), checked((int)Math.Ceiling(area.Height * scale)));
    }

    internal void Paint(Canvas canvas)
    {
        if (IsEmpty) { return; }
        var clip = canvas.RasterBounds;
        var origin = canvas.PhysicalOrigin;
        double factor = _scale / canvas.Scale;
        var size = SizeInPixels();
        int left = (int)Math.Clamp(Math.Floor((clip.Left - origin.X) * factor) - 1, 0, size.Width);
        int top = (int)Math.Clamp(Math.Floor((clip.Top - origin.Y) * factor) - 1, 0, size.Height);
        int right = (int)Math.Clamp(Math.Ceiling((clip.Right - origin.X) * factor) + 1, 0, size.Width);
        int bottom = (int)Math.Clamp(Math.Ceiling((clip.Bottom - origin.Y) * factor) + 1, 0, size.Height);
        for (int y = top / _side * _side; y < bottom; y += _side)
        {
            for (int x = left / _side * _side; x < right; x += _side)
            {
                if (_tiles.TryGetValue(new(x, y), out var tile))
                {
                    canvas.DrawImage(tile, new(x / _scale, y / _scale, _side / _scale, _side / _scale));
                }
            }
        }
    }

    internal void Release()
    {
        foreach (var image in _tiles.Values) { image.Dispose(); }
        _tiles.Clear();
        foreach (var step in _history) { Discard(step); }
        _history.Clear();
        _masks.Clear();
        _available.Clear();
        _stroke = null;
    }

    private void Trim()
    {
        while (_history.Count > 1 && (_saved > _tileBudget || _history.Count > 32))
        {
            var first = _history.First ?? throw new InvalidOperationException();
            Discard(first.Value);
            _saved -= first.Value.Count;
            _history.RemoveFirst();
        }
    }

    private static void Discard(Dictionary<Point, Bitmap?> step)
    {
        foreach (var image in step.Values) { image?.Dispose(); }
    }

    private static void Validate(PointF point)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) { throw new ArgumentOutOfRangeException(nameof(point)); }
    }

    private void Draw(PointF a, PointF b)
    {
        if (_ink >> 24 == 0) { return; }
        var size = SizeInPixels();
        double x = (double)a.X * _scale, y = (double)a.Y * _scale;
        double u = (double)b.X * _scale, v = (double)b.Y * _scale;
        double dx = u - x, dy = v - y;
        double extent = _radius + 0.5;
        int left = (int)Math.Clamp(Math.Floor(Math.Min(x, u) - extent), 0, size.Width);
        int right = (int)Math.Clamp(Math.Ceiling(Math.Max(x, u) + extent), 0, size.Width);
        int top = (int)Math.Clamp(Math.Floor(Math.Min(y, v) - extent), 0, size.Height);
        int bottom = (int)Math.Clamp(Math.Ceiling(Math.Max(y, v) + extent), 0, size.Height);
        if (left >= right || top >= bottom) { return; }
        bool empty = IsEmpty;
        double squared = dx * dx + dy * dy;
        double inverse = squared == 0 ? 0 : 1 / squared;
        double band = dy == 0 ? right - left : extent * (1 + Math.Abs(dx / dy));
        for (int row = top; row < bottom; row++)
        {
            double ry = row + 0.5 - y;
            double mid = dy == 0 ? left : x + dx * Math.Clamp(ry / dy, 0, 1);
            int first = (int)Math.Clamp(Math.Floor(mid - band), left, right);
            int last = (int)Math.Clamp(Math.Ceiling(mid + band), left, right);
            for (int col = first; col < last;)
            {
                var key = new Point(col / _side * _side, row / _side * _side);
                int end = Math.Min(last, key.X + _side);
                PaintSpan(key, col, row, end, x, ry, dx, dy, inverse, extent);
                col = end;
            }
        }
        if (empty && !IsEmpty) { _owner.RequestRepaint(); }
        else { _owner.RequestRepaint(new(left / _scale, top / _scale, (right - left) / _scale, (bottom - top) / _scale)); }
    }

    private void PaintSpan(Point key, int first, int row, int end, double x, double ry, double dx, double dy,
        double inverse, double extent)
    {
        var stroke = _stroke ?? throw new InvalidOperationException();
        if (!_masks.TryGetValue(key, out var mask))
        {
            if (!_available.TryPop(out mask)) { mask = new byte[_pixels]; }
            else { Array.Clear(mask); }
            _masks.Add(key, mask);
            if (stroke.Count == 0) { _history.AddLast(stroke); }
            var tile = new Bitmap(_side, _side);
            if (_tiles.TryGetValue(key, out var original)) { original.CopyPixelsTo(tile.WritablePixels); }
            stroke.Add(key, original);
            _tiles[key] = tile;
            _saved++;
        }
        int offset = (row - key.Y) * _side + (first - key.X);
        var coverage = mask.AsSpan(offset, end - first);
        for (int i = 0; i < coverage.Length; i++)
        {
            if (coverage[i] == 255) { continue; }
            double rx = first + i + 0.5 - x;
            double t = Math.Clamp((rx * dx + ry * dy) * inverse, 0, 1);
            double sx = rx - t * dx, sy = ry - t * dy;
            double weight = Math.Clamp(extent - Math.Sqrt(sx * sx + sy * sy), 0, 1);
            coverage[i] = Math.Max(coverage[i], (byte)(weight * 255 + 0.5));
        }
        var pixels = _tiles[key].WritablePixels.Slice(offset * 4, coverage.Length * 4);
        if (stroke[key] is { } prior) { prior.Pixels.Slice(offset * 4, pixels.Length).CopyTo(pixels); }
        else { pixels.Clear(); }
        PixelOperations.BlendCoverage(pixels, coverage, _ink);
    }
}
