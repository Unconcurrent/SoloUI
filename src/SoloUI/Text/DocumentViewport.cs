namespace SoloUI.Text;

// A scrollable document needs exact glyph geometry near the viewport and the input
// caret. Unvisited paragraphs occupy one line until their actual wrap count is known.
internal sealed class DocumentViewport
{
    private readonly TextLruCache<TextLayoutCache.Key, TextLayoutBuffer> _windows =
        new(4, 2 * 1024 * 1024, static () => new(), retainedSize: static b => b.CapacityBytes);
    private readonly string?[] _recent = new string?[128];
    private readonly Dictionary<int, int> _measured = [];
    private DocumentLines? _lines;
    private TextLayoutOptions _options;
    private Font? _font;
    private long _generation;
    private object? _surface;
    private int[] _extra = [];
    private double _width;
    private char[] _scratch = [];
    private long _version;
    private long _revision = -1;

    internal TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease Prepare(TextRenderer renderer,
        TextDocument document, Font font, TextLayoutOptions options, float scroll, float height, int focus)
    {
        var lines = document.Lines;
        if (_lines != lines || _font != font || _options != options || _generation != renderer.FontGeneration ||
            _surface != renderer.RowCacheIdentity)
        {
            _lines = lines;
            _font = font;
            _options = options;
            _generation = renderer.FontGeneration;
            _surface = renderer.RowCacheIdentity;
            _measured.Clear();
            _extra = [];
            _width = 0;
            _version++;
        }
        if (_revision != document.Revision)
        {
            _revision = document.Revision;
            _version++;
        }
        double step = options.LineHeight ?? throw new InvalidOperationException("A document viewport requires a uniform line height.");
        int first = Math.Max(0, FindLine(lines.Count, scroll / step) - 1);
        int take = Math.Min(lines.Count, 4 + (int)Math.Ceiling(Math.Max(0, height) / step));
        if (lines.Count <= take) { first = 0; }
        else if (focus >= 0)
        {
            int row = lines.LineAt(focus);
            if (row <= first || row >= first + take - 1) { first = Math.Max(0, row - 1); }
        }
        int last = Math.Min(lines.Count, first + take);
        TextLayoutCache.Key key = new(new(null, this, first, last - first), font, options, _generation);
        if (_windows.TryAcquire(key, out var cached, _version)) { return cached; }
        var lease = _windows.AcquireForBuild(key);
        try
        {
            using var read = document.Read();
            int total = read.Length;
            var output = lease.Value;
            output.Reset(font, options);
            int offset = lines[first];
            int end = last == lines.Count ? total : lines[last];
            var characters = document.Range(offset, end - offset, ref _scratch);
            output.StoreWindow(characters, offset, total);
            for (int i = first; i < last; i++)
            {
                int start = lines[i];
                int next = i + 1 == lines.Count ? total : lines[i + 1];
                int length = next - start;
                if (i + 1 < lines.Count)
                {
                    length--;
                    if (length > 0 && characters[next - offset - 1] == '\n' && characters[next - offset - 2] == '\r') { length--; }
                }
                var content = characters.Slice(start - offset, length);
                ref var text = ref _recent[i % _recent.Length];
                if (text is null || !content.SequenceEqual(text)) { text = new string(content); }
                using var paragraph = renderer.Prepare(text, font, options);
                var part = paragraph.Value;
                double top = Position(i) * step;
                int j = 0;
                foreach (var line in part.Lines)
                {
                    int suffix = ++j == part.Count ? next - start - length : 0;
                    output.Add(line with
                    {
                        Start = start + line.Start,
                        ConsumedLength = line.ConsumedLength + suffix,
                        Y = top + line.Y,
                        Baseline = top + line.Baseline,
                    });
                }
                Measure(i, part.Count - 1, lines.Count);
                _width = Math.Max(_width, part.Width);
            }
            output.Width = _width;
            output.Height = Position(lines.Count) * step;
            _windows.Publish(key, lease, output.CapacityBytes, _version);
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private void Measure(int line, int extra, int count)
    {
        int change = extra - _measured.GetValueOrDefault(line);
        if (change == 0) { return; }
        if (_extra.Length == 0) { _extra = new int[count + 1]; }
        _measured[line] = extra;
        for (int i = line + 1; i <= count; i += i & -i) { _extra[i] += change; }
        _version++;
    }

    private int Position(int line)
    {
        int row = line;
        if (_extra.Length != 0)
        {
            for (int i = line; i > 0; i -= i & -i) { row += _extra[i]; }
        }
        return row;
    }

    private int FindLine(int count, double row)
    {
        int low = 0;
        int high = count;
        while (low + 1 < high)
        {
            int mid = low + ((high - low) / 2);
            if (Position(mid) <= row) { low = mid; }
            else { high = mid; }
        }
        return low;
    }
}
