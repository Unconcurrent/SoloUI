namespace SoloUI.Text;

internal sealed class TextLayoutBuffer
{
    private BufferLine[] _lines = [];
    private TextRunBuffer?[] _runs = [];
    private string? _immutableText;
    private char[] _characters = [];
    private int _textLength;
    private int _count;
    private Font? _font;
    private TextGeometry? _geometry;
    private (double Left, double Right)? _horizontalInk;

    internal string? ImmutableText => _immutableText;
    internal ReadOnlySpan<char> Characters => _immutableText is { } text ? text : _characters.AsSpan(0, _textLength);
    internal Font Font => _font ?? throw new InvalidOperationException("The layout is not prepared.");
    internal TextLayoutOptions Options { get; private set; }
    internal ReadOnlySpan<BufferLine> Lines => _lines.AsSpan(0, _count);
    internal double Width { get; set; }
    internal double Height { get; set; }
    internal int Count => _count;

    internal (double Left, double Right) HorizontalInk()
    {
        if (_horizontalInk is { } cached) { return cached; }
        double left = double.PositiveInfinity;
        double right = double.NegativeInfinity;
        foreach (var line in Lines)
        {
            foreach (var glyph in line.Run.Glyphs)
            {
                var outline = glyph.Face.GetOutline(glyph.GlyphId);
                if (outline.IsEmpty) { continue; }
                var box = outline.ControlBox();
                double unit = (double)glyph.FontSize / glyph.Face.UnitsPerEm;
                double x = line.X + glyph.X;
                left = Math.Min(left, x + (box.MinX * unit));
                right = Math.Max(right, x + (box.MaxX * unit));
            }
        }
        var result = left <= right ? (left, right) : (0, 0);
        _horizontalInk = result;
        return result;
    }

    internal TextGeometry Geometry
    {
        get
        {
            TextGeometry geometry = _geometry ??= new();
            geometry.Prepare(Characters, new TextLineView(Lines), CharacterOffset, DocumentLength);
            return geometry;
        }
    }

    internal long CapacityBytes
    {
        get
        {
            long bytes = 256 + ((long)(_immutableText?.Length ?? 0) * 2) + ((long)_characters.Length * 2)
                + ((long)_lines.Length * 96) + ((long)_runs.Length * 8);
            foreach (TextRunBuffer? run in _runs) { if (run is not null) { bytes += run.CapacityBytes; } }
            return bytes + (_geometry?.CapacityBytes ?? 0);
        }
    }

    internal int CharacterOffset { get; private set; }
    internal int DocumentLength { get; private set; }

    internal void StoreWindow(scoped ReadOnlySpan<char> text, int offset, int documentLength)
    {
        StoreText(new TextInput(default, 0, text));
        CharacterOffset = offset;
        DocumentLength = documentLength;
    }

    internal void StoreText(scoped TextInput input)
    {
        CharacterOffset = 0;
        DocumentLength = input.Characters.Length;
        ReadOnlySpan<char> text = input.Characters;
        _textLength = text.Length;
        _immutableText = input.Key.Start == 0 && input.Key.Text is { } immutable && immutable.Length == text.Length
            ? immutable : null;
        if (_immutableText is not null) { return; }
        if (_characters.Length < _textLength)
        {
            int growth = _characters.Length > Array.MaxLength / 2 ? _textLength : _characters.Length * 2;
            _characters = new char[Math.Max(_textLength, Math.Max(32, growth))];
        }

        // Geometry can be requested after the source changes or retires.
        text.CopyTo(_characters);
    }

    internal void Reset(Font font, TextLayoutOptions options)
    {
        _font = font;
        Options = options;
        Width = 0;
        Height = 0;
        _count = 0;
        _horizontalInk = null;
        _geometry?.Invalidate();
    }

    internal void Add(BufferLine line)
    {
        Ensure(_count + 1);
        TextRunBuffer owned = _runs[_count] ?? new();
        _runs[_count] = owned;
        line.Run.CopyTo(owned);
        _lines[_count++] = line with { Run = owned };
    }

    internal BufferLine Get(int index) => _lines[index];

    internal void Set(int index, BufferLine line)
    {
        TextRunBuffer owned = _runs[index] ?? throw new InvalidOperationException("The line is not prepared.");
        if (!ReferenceEquals(owned, line.Run)) { line.Run.CopyTo(owned); }
        _lines[index] = line with { Run = owned };
    }

    internal TextLayout Snapshot()
    {
        LayoutLine[] lines = new LayoutLine[_count];
        for (int index = 0; index < lines.Length; index++)
        {
            BufferLine line = _lines[index];
            lines[index] = new(line.Start, line.Length, line.ConsumedLength, line.VisibleLength, line.Run.Snapshot(),
                line.Width, line.X, line.Y, line.Height, line.Baseline, line.IsTrimmed);
        }

        return new(_immutableText ?? new string(Characters), Font, Options, lines, Width, Height);
    }

    private void Ensure(int count)
    {
        if (_lines.Length >= count) { return; }
        int capacity = Math.Max(count, Math.Max(4, _lines.Length * 2));
        Array.Resize(ref _lines, capacity);
        Array.Resize(ref _runs, capacity);
    }
}

internal readonly record struct BufferLine(int Start, int Length, int ConsumedLength, int VisibleLength, TextRunBuffer Run,
    double Width, double X, double Y, double Height, double Baseline, bool IsTrimmed) : TextGeometry.ILineBounds;
