namespace SoloUI.Text;

// Soft breaks in one long paragraph. Each entry is an absolute UTF-16 offset.
// The last entry is either the end of the document or the next unmeasured row.
internal sealed class ParagraphViewport
{
    private readonly List<int> _starts = [0];
    private readonly TextLruCache<TextLayoutCache.Key, TextLayoutBuffer> _windows =
        new(4, 2 * 1024 * 1024, static () => new(), retainedSize: static b => b.CapacityBytes);
    private TextDocument? _source;
    private TextLayoutOptions _options;
    private Font? _font;
    private object? _surface;
    private long _generation;
    private long _revision;
    private int _length;
    private int _oldStart;
    private int _shift;
    private int _known;
    private char[] _scratch = [];
    private long _version;

    internal bool Matches(TextLayoutOptions options) => _options == options;

    internal TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease Prepare(TextRenderer renderer,
        TextDocument source, Font font, TextLayoutOptions options, float top, float height, int focus)
    {
        using var read = source.Read();
        Synchronize(renderer, source, font, options);
        double step = options.LineHeight ?? throw new InvalidOperationException();
        int first = (int)Math.Clamp(Math.Floor(top / step) - 1, 0, _length);
        int take = (int)Math.Clamp(Math.Ceiling(height / step) + 4, 4, _length);
        Ensure(renderer, first + take, focus);
        if (focus >= 0)
        {
            int row = Math.Min(IndexOf(focus), _known - 1);
            if (row < first || row >= first + take - 1) { first = Math.Max(0, row - 1); }
            Ensure(renderer, first + take, -1);
        }
        first = Math.Min(first, Math.Max(0, _known - take));
        int last = Math.Min(_known, first + take);
        int offset = _starts[first];
        int end = _starts[last];
        TextLayoutCache.Key key = new(new(null, this, offset, end - offset), font, options, _generation);
        if (_windows.TryAcquire(key, out var cached, _version)) { return cached; }
        var lease = _windows.AcquireForBuild(key);
        try
        {
            var output = lease.Value;
            output.Reset(font, options);
            output.StoreWindow(source.Range(offset, end - offset, ref _scratch), offset, _length);
            for (int i = first; i < last; i++)
            {
                int start = _starts[i], count = _starts[i + 1] - start;
                string text = new(source.Range(start, count, ref _scratch));
                using var prepared = renderer.Prepare(text, font, options with { Wrapping = TextWrapping.NoWrap });
                var line = prepared.Value.Lines[0];
                output.Add(line with { Start = start, Y = i * step, Baseline = line.Baseline + (i * step) });
                output.Width = Math.Max(output.Width, line.Width);
            }
            double rows = _known + Math.Ceiling((_length - _starts[_known]) * (double)_known / _starts[_known]);
            output.Height = rows * step;
            _windows.Publish(key, lease, output.CapacityBytes, _version);
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private void Synchronize(TextRenderer renderer, TextDocument source, Font font, TextLayoutOptions options)
    {
        if (_source != source || _font != font || _options != options || _surface != renderer.RowCacheIdentity ||
            _generation != renderer.FontGeneration || source.Revision > _revision + 1)
        {
            _source = source;
            _font = font;
            _options = options;
            _surface = renderer.RowCacheIdentity;
            _generation = renderer.FontGeneration;
            _known = 0;
            _oldStart = 0;
            _version++;
        }
        else if (_revision != source.Revision)
        {
            _shift = source.Length - _length;
            _oldStart = _known;
            _known = Math.Max(0, IndexOf(source.LastChangeStart) - 1);
            _version++;
        }
        _length = source.Length;
        _revision = source.Revision;
    }

    private int IndexOf(int offset)
    {
        int i = _starts.BinarySearch(0, _known + 1, offset, null);
        return i < 0 ? ~i - 1 : i;
    }

    private void Ensure(TextRenderer renderer, int last, int focus)
    {
        var source = _source ?? throw new InvalidOperationException();
        var font = _font ?? throw new InvalidOperationException();
        int chunk = 512;
        while (_starts[_known] < _length && (_known < last || _starts[_known] <= focus))
        {
            int start = _starts[_known];
            int length = Math.Min(chunk, _length - start);
            var chars = source.Range(start, length, ref _scratch);
            if (length < _length - start) { chars = chars[..SingleLineViewport.Boundary(chars, length - 64)]; }
            using var layout = renderer.Prepare(new string(chars), font, _options);
            // The incomplete line and the preceding wrap can both change when
            // the next word or directional run is complete.
            int count = layout.Value.Count - (start + chars.Length < _length ? 2 : 0);
            if (count <= 0)
            {
                chunk = (int)Math.Min(_length, 2L * chunk);
                continue;
            }
            foreach (var line in layout.Value.Lines[..count])
            {
                int end = start + line.Start + line.ConsumedLength;
                if (end <= _starts[_known]) { throw new InvalidOperationException("Wrapping did not advance."); }
                if (Reconnect(source, end)) { break; }
                if (++_known == _starts.Count) { _starts.Add(end); }
                else { _starts[_known] = end; }
                if (_known >= last && end > focus) { break; }
            }
            _version++;
        }
    }

    private bool Reconnect(TextDocument source, int end)
    {
        if (_known >= _oldStart || end < source.LastChangeEnd) { return false; }
        int prior = _starts.BinarySearch(_known + 1, _oldStart - _known, end - _shift, null);
        if (prior < 0) { return false; }
        for (int i = prior; i <= _oldStart; i++) { _starts[++_known] = _starts[i] + _shift; }
        _oldStart = 0;
        return true;
    }
}
