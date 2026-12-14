using OneFont;

namespace SoloUI.Text;

internal sealed partial class TextLayoutBuilder
{
    private static int FindEnd(ReadOnlySpan<char> text, TextRunBuffer paragraph, int paragraphStart, int start, int end,
        double maximumWidth)
    {
        double origin = PositionAt(paragraph, start - paragraphStart);
        int fitted = start;
        for (int position = start; position < end;)
        {
            int next = position + TextSegmentation.GetGraphemeLength(text.Slice(position, end - position));
            double width = PositionAt(paragraph, next - paragraphStart) - origin;
            bool whitespace = IsBreakableSpace(text[position]);
            if (width > maximumWidth && !whitespace && fitted > start) { break; }
            fitted = next;
            position = next;
            if (width > maximumWidth && !whitespace) { break; }
        }

        return fitted;
    }

    private int PreferredEnd(ReadOnlySpan<char> text, int start, int end)
    {
        int allowed = start;
        for (int position = start; position < end;)
        {
            int next = position + TextSegmentation.GetGraphemeLength(text.Slice(position, end - position));
            if (_breaks[next] != 0) { allowed = next; }
            position = next;
        }

        return allowed > start ? allowed : end;
    }

    private int PreviousEnd(ReadOnlySpan<char> text, int start, int end, bool preferWord)
    {
        int previous = start;
        int allowed = start;
        for (int position = start; position < end;)
        {
            int next = position + TextSegmentation.GetGraphemeLength(text.Slice(position, end - position));
            if (next == end) { break; }
            previous = next;
            if (_breaks[next] != 0) { allowed = next; }
            position = next;
        }

        return preferWord && allowed > start ? allowed : previous;
    }

    private static double FitWidth(ReadOnlySpan<char> text, int start, int end, int paragraphEnd, TextRunBuffer run)
    {
        if (end == paragraphEnd) { return run.Width; }
        int visibleEnd = end;
        while (visibleEnd > start && IsBreakableSpace(text[visibleEnd - 1])) { visibleEnd--; }
        return PositionAt(run, visibleEnd - start);
    }

    private static bool IsBreakableSpace(char value) => char.IsWhiteSpace(value) && value is not ('\u00a0' or '\u2007' or '\u202f');

    private static double PositionAt(TextRunBuffer run, int position)
    {
        if (position <= 0) { return 0; }
        if (position >= run.Length) { return run.Width; }
        ReadOnlySpan<TextRunCluster> clusters = run.Clusters;
        int low = 0;
        int high = clusters.Length - 1;
        while (low <= high)
        {
            int middle = low + ((high - low) / 2);
            TextRunCluster cluster = clusters[middle];
            if (position < cluster.Start) { high = middle - 1; }
            else if (position > cluster.Start + cluster.Length) { low = middle + 1; }
            else { return cluster.X + (cluster.Advance * (position - cluster.Start) / cluster.Length); }
        }

        return run.Width;
    }
}
