using System.Drawing;
using System.Runtime.InteropServices;
using OneFont;

namespace SoloUI.Text;

internal sealed partial class TextGeometry
{
    private readonly List<CaretStop> _stops = [];
    private readonly List<LineStops> _lines = [];
    private int _textLength;
    private bool _prepared;

    internal long CapacityBytes => 128 + ((long)_stops.Capacity * 32) + ((long)_lines.Capacity * 64);

    internal void Invalidate() => _prepared = false;

    internal void Prepare(ReadOnlySpan<char> text, TextLineView view, int offset = 0, int? length = null)
    {
        if (_prepared) { return; }
        _stops.Clear();
        _lines.Clear();
        _textLength = length ?? text.Length;
        for (int lineIndex = 0; lineIndex < view.Count; lineIndex++)
        {
            GeometryLine line = view[lineIndex];
            int first = _stops.Count;
            _stops.Add(new(line.Start, lineIndex, line.X, line.Y, line.Height));
            foreach (TextRunCluster cluster in line.Clusters)
            {
                if (cluster.Start >= line.VisibleLength) { break; }
                int end = Math.Min(cluster.Start + cluster.Length, line.VisibleLength);
                int count = CountGraphemes(text.Slice(line.Start - offset + cluster.Start, end - cluster.Start));
                if (cluster.Start + cluster.Length > line.VisibleLength) { count++; }
                int ordinal = 0;
                for (int position = cluster.Start; position < end;)
                {
                    position += TextSegmentation.GetGraphemeLength(text.Slice(line.Start - offset + position, end - position));
                    double x = cluster.X + (cluster.Advance * ++ordinal / count);
                    _stops.Add(new(line.Start + position, lineIndex, line.X + Math.Min(line.Width, x), line.Y, line.Height));
                }
            }

            if (line.IsTrimmed && line.ConsumedLength > line.VisibleLength)
            {
                _stops.Add(new(line.Start + line.ConsumedLength, lineIndex, line.X + line.Width, line.Y, line.Height));
            }

            _lines.Add(new(line.Start, line.Length, line.ConsumedLength, line.VisibleLength, first, _stops.Count - first,
                line.X, line.Y, line.Width, line.Height, line.IsTrimmed));
        }

        _prepared = true;
    }

    internal RectangleF GetCaretBounds(int index, TextAffinity affinity = TextAffinity.Forward)
    {
        if ((uint)index > (uint)_textLength) { throw new ArgumentOutOfRangeException(nameof(index)); }
        if (affinity is not (TextAffinity.Forward or TextAffinity.Backward))
        {
            throw new ArgumentOutOfRangeException(nameof(affinity));
        }

        var stop = CaretAt(index, affinity);
        return new((float)stop.X, (float)stop.Y, 0, (float)stop.Height);
    }

    internal bool TryGetInputBounds(Platform.TextInputRange requested, out Platform.TextInputRange covered, out RectangleF bounds)
    {
        covered = default;
        bounds = default;
        if ((uint)requested.Start > (uint)_textLength || (uint)requested.Length > (uint)(_textLength - requested.Start) ||
            _stops.Count == 0) { return false; }

        var first = CaretAt(requested.Start, TextAffinity.Forward);
        var line = _lines[first.Line];
        int visibleEnd = line.Start + line.VisibleLength;
        var last = CaretAt(Math.Min(requested.End, visibleEnd), TextAffinity.Backward, nextBoundary: true);
        int end = requested.End > visibleEnd ? line.Start + line.ConsumedLength : last.Index;
        int length = requested.Length == 0 ? 0 : Math.Max(0, end - first.Index);
        covered = new(first.Index, length);
        bounds = new((float)first.X, (float)first.Y, length == 0 ? 0 : (float)Math.Max(0, last.X - first.X), (float)first.Height);
        return true;
    }

    private CaretStop CaretAt(int index, TextAffinity affinity, bool nextBoundary = false)
    {
        ReadOnlySpan<CaretStop> stops = CollectionsMarshal.AsSpan(_stops);
        int low = 0;
        int high = stops.Length;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (stops[middle].Index <= index) { low = middle + 1; }
            else { high = middle; }
        }

        int chosen = Math.Max(0, low - 1);
        if (nextBoundary && stops[chosen].Index < index && low < stops.Length) { chosen = low; }
        if (affinity == TextAffinity.Backward)
        {
            while (chosen > 0 && stops[chosen - 1].Index == stops[chosen].Index) { chosen--; }
        }

        return stops[chosen];
    }

    internal TextHitTest HitTest(PointF point)
    {
        var (index, inside) = LocateLine<LineStops>(CollectionsMarshal.AsSpan(_lines), point);
        LineStops line = _lines[index];
        ReadOnlySpan<CaretStop> stops = CollectionsMarshal.AsSpan(_stops).Slice(line.First, line.Count);
        if (point.X <= stops[0].X) { return new(stops[0].Index, index, inside, TextAffinity.Forward); }
        if (point.X >= stops[^1].X) { return new(stops[^1].Index, index, inside, TextAffinity.Backward); }
        int nearest = 0;
        double distance = double.PositiveInfinity;
        for (int stop = 0; stop < stops.Length; stop++)
        {
            double current = Math.Abs(point.X - stops[stop].X);
            if (current < distance) { nearest = stop; distance = current; }
        }

        return new(stops[nearest].Index, index, inside,
            point.X < stops[nearest].X ? TextAffinity.Backward : TextAffinity.Forward);
    }

    internal bool TryGetInputIndex(PointF point, out int index)
    {
        index = default;
        var (lineIndex, inside) = LocateLine<LineStops>(CollectionsMarshal.AsSpan(_lines), point);
        if (!inside) { return false; }
        var line = _lines[lineIndex];
        var stops = CollectionsMarshal.AsSpan(_stops).Slice(line.First, line.Count);
        for (int right = 1; right < stops.Length; right++)
        {
            if (point.X < stops[right - 1].X || point.X >= stops[right].X) { continue; }
            index = stops[right - 1].Index;
            return true;
        }

        return false;
    }

    internal static bool IsInsidePreparedLine(ReadOnlySpan<BufferLine> lines, PointF point)
        => LocateLine(lines, point).Inside;

    private static (int Index, bool Inside) LocateLine<T>(ReadOnlySpan<T> lines, PointF point) where T : struct, ILineBounds
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) { throw new ArgumentOutOfRangeException(nameof(point)); }
        int low = 0;
        int high = lines.Length;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (lines[middle].Y <= point.Y) { low = middle + 1; }
            else { high = middle; }
        }

        int index = Math.Max(0, low - 1);
        T line = lines[index];
        bool inside = point.X >= line.X && point.X <= line.X + line.Width && point.Y >= line.Y && point.Y < line.Y + line.Height;
        return (index, inside);
    }

    private static int CountGraphemes(ReadOnlySpan<char> text)
    {
        int count = 0;
        while (!text.IsEmpty) { text = text[TextSegmentation.GetGraphemeLength(text)..]; count++; }
        return count;
    }

    private readonly record struct CaretStop(int Index, int Line, double X, double Y, double Height);
    private readonly record struct LineStops(int Start, int Length, int ConsumedLength, int VisibleLength, int First, int Count,
        double X, double Y, double Width, double Height, bool IsTrimmed) : ILineBounds;

    internal interface ILineBounds
    {
        double X { get; }
        double Y { get; }
        double Width { get; }
        double Height { get; }
    }
}
