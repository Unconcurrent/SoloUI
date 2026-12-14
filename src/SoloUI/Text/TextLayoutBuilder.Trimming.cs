using OneFont;

namespace SoloUI.Text;

internal sealed partial class TextLayoutBuilder
{
    private BufferLine Trim(scoped TextInput input, Font font, TextLayoutOptions options, BufferLine line)
    {
        if (line.IsTrimmed) { return line; }
        ReadOnlySpan<char> text = input.Characters;
        double ellipsisWidth = EllipsisWidth(input, line.Start, font);
        double maximum = options.MaximumWidth;
        if (ellipsisWidth > maximum)
        {
            ShapeInto(input, line.Start, 0, font, _trimmed);
            return line with { VisibleLength = 0, Run = _trimmed, Width = 0, IsTrimmed = true };
        }

        int prefix = 0;
        while (prefix < line.VisibleLength)
        {
            int next = prefix + TextSegmentation.GetGraphemeLength(text.Slice(line.Start + prefix, line.VisibleLength - prefix));
            if (PositionAt(line.Run, next) + ellipsisWidth > maximum) { break; }
            prefix = next;
        }

        TextRunBuffer result = _trimmed;
        while (true)
        {
            ShapeInto(input, line.Start, prefix, font, result, '\u2026');
            if (result.Width <= maximum || prefix == 0) { break; }
            prefix = PreviousEnd(text, line.Start, line.Start + prefix, preferWord: false) - line.Start;
        }

        while (prefix < line.VisibleLength)
        {
            int next = prefix + TextSegmentation.GetGraphemeLength(text.Slice(line.Start + prefix, line.VisibleLength - prefix));
            ShapeInto(input, line.Start, next, font, _candidateLine, '\u2026');
            if (_candidateLine.Width > maximum) { break; }
            prefix = next;
            _candidateLine.CopyTo(result);
        }

        return line with { VisibleLength = prefix, Run = result, Width = result.Width, IsTrimmed = true };
    }

    private double EllipsisWidth(scoped TextInput input, int start, Font font)
    {
        if (input.Transient)
        {
            _runs.BuildInto(input, start, 0, font, _candidateLine, '\u2026');
            return _candidateLine.Width;
        }
        using var marker = _runs.Acquire(input, start, 0, font, '\u2026');
        return marker.Value.Width;
    }
}
