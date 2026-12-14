using OneFont;

namespace SoloUI.Text;

internal sealed partial class TextLayoutBuilder
{
    private readonly TextRunCache _runs;
    private readonly TextRunBuffer _scratchLine = new();
    private readonly TextRunBuffer _candidateLine = new();
    private readonly TextRunBuffer _trimmed = new();
    private TextRunBuffer? _transientParagraph;
    private TextLayoutBuffer? _output;
    private byte[] _breaks = [];

    internal TextLayoutBuilder(FontRegistry registry) : this(new TextRunCache(registry, 8192, 16 * 1024 * 1024)) { }
    internal TextLayoutBuilder(TextRunCache runs) => _runs = runs;

    internal TextLayout Build(string text, Font font, TextLayoutOptions options)
    {
        TextLayoutBuffer result = new();
        BuildInto(text, font, options, result);
        return result.Snapshot();
    }

    private TextLayoutBuffer Output => _output ?? throw new InvalidOperationException("No layout is being prepared.");

    internal void BuildInto(string text, Font font, TextLayoutOptions options, TextLayoutBuffer destination)
    {
        ArgumentNullException.ThrowIfNull(text);
        BuildInto(new TextInput(text), font, options, destination);
    }

    internal void BuildInto(scoped TextInput input, Font font, TextLayoutOptions options, TextLayoutBuffer destination)
    {
        ArgumentNullException.ThrowIfNull(font);
        input = new TextInput(input.Key, input.Revision, input.Characters, input.Styles,
            options.TabularDigits, input.RowBatch, input.Transient);
        ReadOnlySpan<char> text = input.Characters;
        TextShaping.ThrowIfTooLong(text);
        if (_breaks.Length < text.Length + 1) { Array.Resize(ref _breaks, Math.Max(text.Length + 1, Math.Max(64, _breaks.Length * 2))); }
        TextSegmentation.FillLineBreakOpportunities(text, _breaks);
        destination.StoreText(input);
        long generation;
        do
        {
            generation = _runs.Generation;
            BuildAttempt(input, font, options, destination);
        }
        while (generation != _runs.Generation);
    }

    private void BuildAttempt(scoped TextInput input, Font font, TextLayoutOptions options, TextLayoutBuffer destination)
    {
        ReadOnlySpan<char> text = input.Characters;
        int maximum = options.MaximumLineCount ?? int.MaxValue;
        _output = destination;
        destination.Reset(font, options);
        try
        {
            int start = 0;
            bool more = true;
            while (more && Output.Count < maximum)
            {
                int end = HardLineBreak.Find(text, start, out int breakLength);
                int reached = AddParagraph(input, font, options, start, end, maximum);
                if (reached != end) { break; }
                if (breakLength == 0) { more = false; }
                else
                {
                    BufferLine last = Output.Get(Output.Count - 1);
                    Output.Set(Output.Count - 1, last with { ConsumedLength = last.ConsumedLength + breakLength });
                    start = end + breakLength;
                }
            }

            if (more && options.Trimming == TextTrimming.CharacterEllipsis)
            {
                BufferLine last = Output.Get(Output.Count - 1);
                Output.Set(Output.Count - 1,
                    Trim(input, font, options, last) with { ConsumedLength = text.Length - last.Start });
            }

            Finish(options);
        }
        finally
        {
            _output = null;
        }
    }

    private int AddParagraph(scoped TextInput input, Font font, TextLayoutOptions options, int start, int end, int maximum)
    {
        if (input.Transient)
        {
            var paragraph = _transientParagraph ??= new();
            _runs.BuildInto(input, start, end - start, font, paragraph);
            return AddParagraph(input, font, options, start, end, maximum, paragraph);
        }
        using var paragraphLease = _runs.Acquire(input, start, end - start, font);
        return AddParagraph(input, font, options, start, end, maximum, paragraphLease.Value);
    }

    private int AddParagraph(scoped TextInput input, Font font, TextLayoutOptions options, int start, int end, int maximum,
        TextRunBuffer paragraph)
    {
        ReadOnlySpan<char> text = input.Characters;
        if (start == end)
        {
            Output.Add(new(start, 0, 0, 0, paragraph, 0, 0, 0, 0, 0, false));
            return end;
        }

        int position = start;
        while (position < end && Output.Count < maximum)
        {
            bool wrap = options.Wrapping == TextWrapping.Wrap && float.IsFinite(options.MaximumWidth);
            int first = position + TextSegmentation.GetGraphemeLength(text.Slice(position, end - position));
            int next = wrap ? FindEnd(text, paragraph, start, position, end, options.MaximumWidth) : end;
            TextRunBuffer run = _scratchLine;
            if (position == start && next == end) { paragraph.CopyTo(run); }
            else { ShapeInto(input, position, next - position, font, run); }
            double width = FitWidth(text, position, next, end, run);
            while (wrap && width > options.MaximumWidth && next > first)
            {
                next = PreviousEnd(text, position, next, preferWord: false);
                ShapeInto(input, position, next - position, font, run);
                width = FitWidth(text, position, next, end, run);
            }

            while (wrap && next < end)
            {
                int probe = next + TextSegmentation.GetGraphemeLength(text.Slice(next, end - next));
                ShapeInto(input, position, probe - position, font, _candidateLine);
                double probeWidth = FitWidth(text, position, probe, end, _candidateLine);
                if (probeWidth > options.MaximumWidth) { break; }
                next = probe;
                width = probeWidth;
                _candidateLine.CopyTo(run);
            }

            int preferred = wrap && next < end ? PreferredEnd(text, position, next) : next;
            if (preferred != next)
            {
                next = preferred;
                ShapeInto(input, position, next - position, font, run);
                width = FitWidth(text, position, next, end, run);
            }

            while (wrap && width > options.MaximumWidth && next > first)
            {
                next = PreviousEnd(text, position, next, preferWord: true);
                ShapeInto(input, position, next - position, font, run);
                width = FitWidth(text, position, next, end, run);
            }

            BufferLine line = new(position, next - position, next - position, next - position, run, width, 0, 0, 0, 0, false);
            if (width > options.MaximumWidth && options.Trimming == TextTrimming.CharacterEllipsis)
            {
                line = Trim(input, font, options, line);
            }

            Output.Add(line);
            position = next;
        }

        return position;
    }

    private void Finish(TextLayoutOptions options)
    {
        double width = 0;
        foreach (BufferLine line in Output.Lines) { width = Math.Max(width, line.Width); }
        double top = 0;
        for (int index = 0; index < Output.Count; index++)
        {
            BufferLine line = Output.Get(index);
            double x = options.HorizontalAlignment switch
            {
                Alignment.Center => (width - line.Width) / 2,
                Alignment.End => width - line.Width,
                _ => 0,
            };
            double height = options.LineHeight ?? line.Run.NaturalLineHeight;
            double baseline = top + ((height - line.Run.Ascent - line.Run.Descent) / 2) + line.Run.Ascent;
            Output.Set(index, line with { X = x, Y = top, Height = height, Baseline = baseline });
            top += height;
        }

        Output.Width = width;
        Output.Height = top;
    }

    private void ShapeInto(scoped TextInput input, int start, int length, Font font, TextRunBuffer destination, char suffix = '\0')
    {
        if (input.Transient)
        {
            _runs.BuildInto(input, start, length, font, destination, suffix);
            return;
        }
        using var lease = _runs.Acquire(input, start, length, font, suffix);
        lease.Value.CopyTo(destination);
    }

}
