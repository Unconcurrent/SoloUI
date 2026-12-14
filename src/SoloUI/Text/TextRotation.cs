namespace SoloUI.Text;

// Adjacent committed UTF-16 spans exchange places. The same coordinates drive replay and view updates.
internal readonly record struct TextRotation(int Start, int Split, int End)
{
    internal TextRotation Inverse => new(Start, Start + (End - Split), End);

    internal void Apply(Span<char> text)
    {
        text[Start..Split].Reverse();
        text[Split..End].Reverse();
        text[Start..End].Reverse();
    }

    internal int MapCaret(int offset, TextAffinity affinity)
    {
        if (affinity == TextAffinity.Backward) { return offset == 0 ? 0 : MapUnit(offset - 1) + 1; }
        return MapUnit(offset);
    }

    private int MapUnit(int offset)
    {
        if (offset < Start || offset >= End) { return offset; }
        return offset < Split ? offset + (End - Split) : offset - (Split - Start);
    }

    internal bool Touches(int start, int end) => start < End && end > Start && start < end;

    internal bool TryMapRange(int start, int end, out int first, out int last)
    {
        first = MapUnit(start);
        last = first;
        if (start == end) { return true; }
        int minimum = int.MaxValue;
        int maximum = 0;
        Include(start, Math.Min(end, Start), 0);
        Include(Math.Max(start, Start), Math.Min(end, Split), End - Split);
        Include(Math.Max(start, Split), Math.Min(end, End), Start - Split);
        Include(Math.Max(start, End), end, 0);
        first = minimum;
        last = maximum;
        return last - first == end - start;

        void Include(int begin, int finish, int delta)
        {
            if (finish <= begin) { return; }
            minimum = Math.Min(minimum, begin + delta);
            maximum = Math.Max(maximum, finish + delta);
        }
    }
}
