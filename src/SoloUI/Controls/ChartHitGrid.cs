using System.Drawing;

namespace SoloUI.Controls;

// A fixed tile grid bounds the index itself and narrows repeated hover to geometry in one tile.
internal sealed class ChartHitGrid
{
    private const int _side = 16;
    private readonly List<Hit>?[] _tiles = new List<Hit>[_side * _side];
    private RectangleF _bounds;

    internal void Reset(in RectangleF bounds)
    {
        _bounds = bounds;
        foreach (var tile in _tiles) { tile?.Clear(); }
    }

    internal void AddBar(in RectangleF bounds, int point) =>
        Add(in bounds, new(point, -1, default, default, 0, bounds, ChartMarker.None));

    internal void AddMarker(in PointF position, float radius, ChartMarker marker, int point) =>
        Add(Around(in position, in position, Math.Max(4, radius)), new(point, -1, position, position, radius, default, marker));

    internal void AddSegment(in PointF first, in PointF last, float radius, int firstPoint, int lastPoint)
    {
        if (firstPoint < 0 && lastPoint < 0) { return; }
        Add(Around(in first, in last, Math.Max(4, radius)), new(firstPoint, lastPoint, first, last, radius, default, ChartMarker.None));
    }

    internal int Find(in PointF position, List<ChartMark> points)
    {
        var tile = _tiles[(TileY(position.Y) * _side) + TileX(position.X)];
        if (tile is null) { return -1; }
        int selected = -1;
        double best = double.PositiveInfinity;
        for (int index = tile.Count - 1; index >= 0; index--)
        {
            var hit = tile[index];
            double distance = hit.Distance(in position);
            if (distance >= best) { continue; }
            selected = hit.PointAt(in position, points);
            best = distance;
        }
        return selected;
    }

    internal static bool Clip(in RectangleF bounds, ref PointF first, ref PointF last)
    {
        double dx = (double)last.X - first.X;
        double dy = (double)last.Y - first.Y;
        double from = 0;
        double to = 1;
        if (!ClipEdge(-dx, (double)first.X - bounds.Left, ref from, ref to)
            || !ClipEdge(dx, (double)bounds.Right - first.X, ref from, ref to)
            || !ClipEdge(-dy, (double)first.Y - bounds.Top, ref from, ref to)
            || !ClipEdge(dy, (double)bounds.Bottom - first.Y, ref from, ref to))
        {
            return false;
        }
        last = new((float)(first.X + (dx * to)), (float)(first.Y + (dy * to)));
        first = new((float)(first.X + (dx * from)), (float)(first.Y + (dy * from)));
        return true;
    }

    private static bool ClipEdge(double slope, double distance, ref double from, ref double to)
    {
        if (slope == 0) { return distance >= 0; }
        double boundary = distance / slope;
        if (slope < 0) { from = Math.Max(from, boundary); }
        else { to = Math.Min(to, boundary); }
        return from <= to;
    }

    private void Add(in RectangleF bounds, in Hit hit)
    {
        int first = TileX(bounds.Left);
        int last = TileX(bounds.Right);
        int bottom = TileY(bounds.Bottom);
        for (int y = TileY(bounds.Top); y <= bottom; y++)
        {
            for (int x = first; x <= last; x++) { (_tiles[(y * _side) + x] ??= []).Add(hit); }
        }
    }

    private int TileX(float x) => Tile(x, _bounds.Left, _bounds.Width);
    private int TileY(float y) => Tile(y, _bounds.Top, _bounds.Height);

    private static int Tile(float value, float origin, float length) =>
        (int)Math.Clamp(((value - (double)origin) / length) * _side, 0, _side - 1);

    private static RectangleF Around(in PointF first, in PointF last, float radius) => RectangleF.FromLTRB(
        Math.Min(first.X, last.X) - radius, Math.Min(first.Y, last.Y) - radius,
        Math.Max(first.X, last.X) + radius, Math.Max(first.Y, last.Y) + radius);

    private readonly record struct Hit(int First, int Last, PointF Start, PointF End, float Radius, RectangleF Bar, ChartMarker Marker)
    {
        internal double Distance(in PointF position)
        {
            if (!Bar.IsEmpty) { return Bar.Contains(position) ? 0 : double.PositiveInfinity; }
            if (Marker != ChartMarker.None)
            {
                double markerDistance = ChartMarkShape.MarkerDistanceSquared(in position, Start, Radius, Marker);
                if (markerDistance == 0) { return 0; }
                return Radius < 4 && ChartMarkShape.SquaredDistance(in position, Start) <= 16
                    ? markerDistance : double.PositiveInfinity;
            }
            double distance = ChartMarkShape.SegmentDistanceSquared(in position, Start, End);
            if (distance <= (double)Radius * Radius) { return 0; }
            return distance <= 16 ? distance : double.PositiveInfinity;
        }

        internal int PointAt(in PointF position, List<ChartMark> points)
        {
            if (First < 0 || Last < 0) { return Math.Max(First, Last); }
            return ChartMarkShape.SquaredDistance(in position, points[First].Anchor)
                <= ChartMarkShape.SquaredDistance(in position, points[Last].Anchor)
                ? First : Last;
        }
    }
}
