using System.Drawing;

namespace SoloUI.Text;

internal sealed partial class TextGeometry
{
    internal int CaretLine(int offset, TextAffinity affinity) => CaretAt(offset, affinity).Line;

    internal int LineAtHeight(float y) =>
        LocateLine<LineStops>(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_lines), new(0, y)).Index;

    internal (int Start, int End)? VisibleSlice(int index, float left, float right)
    {
        var line = _lines[index];
        int first = line.First;
        int last = first + line.Count - 1;
        if (line.IsTrimmed && _stops[last].Index > line.Start + line.VisibleLength) { last--; }
        if (right <= line.X || left > _stops[last].X) { return null; }
        int low = first, high = last;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (_stops[mid + 1].X <= left) { low = mid + 1; }
            else { high = mid; }
        }
        first = low;
        high = last;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (_stops[mid].X < right) { low = mid + 1; }
            else { high = mid; }
        }
        int end = !line.IsTrimmed && right > _stops[last].X ? line.Start + line.ConsumedLength : _stops[low].Index;
        return (_stops[first].Index, end);
    }

    internal int CopySelectionRectangles(int start, int length, Span<RectangleF> destination)
    {
        if ((uint)start > (uint)_textLength) { throw new ArgumentOutOfRangeException(nameof(start)); }
        if (length < 0 || length > _textLength - start) { throw new ArgumentOutOfRangeException(nameof(length)); }
        if (length == 0) { return 0; }
        int end = start + length;
        int first = FirstSelectedLine(start);
        int count = 0;
        for (int lineIndex = first; lineIndex < _lines.Count && _lines[lineIndex].Start < end; lineIndex++)
        {
            if (start < _lines[lineIndex].Start + _lines[lineIndex].ConsumedLength) { count++; }
        }

        if (destination.IsEmpty) { return count; }
        if (destination.Length < count) { throw new ArgumentException("The selection destination is too short.", nameof(destination)); }
        int written = 0;
        for (int lineIndex = first; lineIndex < _lines.Count && _lines[lineIndex].Start < end; lineIndex++)
        {
            LineStops line = _lines[lineIndex];
            if (start >= line.Start + line.ConsumedLength) { continue; }
            destination[written++] = SelectionRectangle(lineIndex, start, end);
        }

        return written;
    }

    internal RectangleF SelectionRectangle(int lineIndex, int start, int end, bool includeEllipsis = true)
    {
        LineStops line = _lines[lineIndex];
        if (start >= line.Start + line.ConsumedLength || end <= line.Start) { return RectangleF.Empty; }
        double left = SelectedEdge(line, start, false, includeEllipsis);
        double right = SelectedEdge(line, end, true, includeEllipsis);
        return new((float)left, (float)line.Y, (float)Math.Max(0, right - left), (float)line.Height);
    }

    internal int FirstSelectedLine(int index)
    {
        int low = 0;
        int high = _lines.Count;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            LineStops line = _lines[middle];
            if (line.Start + line.ConsumedLength <= index) { low = middle + 1; }
            else { high = middle; }
        }

        return low;
    }

    private double SelectedEdge(LineStops line, int index, bool end, bool includeEllipsis)
    {
        int visibleEnd = line.Start + line.VisibleLength;
        if (line.IsTrimmed && index >= visibleEnd)
        {
            return end && includeEllipsis ? line.X + line.Width : VisibleEndX(line, visibleEnd);
        }

        if (index <= line.Start) { return line.X; }
        if (index >= line.Start + line.Length) { return line.X + line.Width; }
        CaretStop previous = _stops[line.First];
        for (int offset = 1; offset < line.Count; offset++)
        {
            CaretStop current = _stops[line.First + offset];
            if (current.Index >= index) { return current.Index == index || end ? current.X : previous.X; }
            previous = current;
        }

        return line.X + line.Width;
    }

    private double VisibleEndX(LineStops line, int visibleEnd)
    {
        for (int offset = 0; offset < line.Count; offset++)
        {
            CaretStop stop = _stops[line.First + offset];
            if (stop.Index == visibleEnd) { return stop.X; }
        }

        return line.X;
    }
}
