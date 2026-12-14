using OneFont;

namespace SoloUI.Text;

// Keep a horizontal strip of shaped text. Its measured coordinates stay fixed
// while scrolling through it. Only a jump into unseen text needs an estimate.
internal sealed class SingleLineViewport
{
    private const int _step = 128;
    private readonly TextLruCache<TextLayoutCache.Key, TextLayoutBuffer> _windows =
        new(4, 2 * 1024 * 1024, static () => new(), retainedSize: static b => b.CapacityBytes);
    private readonly string?[] _chunks = new string?[32];
    private readonly TextRunBuffer _joined = new();
    private TextDocument? _document;
    private object? _renderer;
    private Font? _font;
    private long _generation;
    private char[] _scratch = [];
    private int _start;
    private int _end;
    private double _left;
    private double _right;
    private double _extent;

    internal TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease Prepare(TextRenderer renderer,
        TextDocument document, Font font, TextLayoutOptions options, float scroll, float width, int focus,
        IntrinsicAdvance? index = null)
    {
        if (_document != document || _renderer != renderer.RowCacheIdentity || _font != font ||
            _generation != renderer.FontGeneration)
        {
            _document = document;
            _renderer = renderer.RowCacheIdentity;
            _font = font;
            _generation = renderer.FontGeneration;
            _start = _end = 0;
            _left = _right = _extent = 0;
        }
        using var read = document.Read();
        var text = document;
        double advance = Math.Max(1, font.Size * 0.53);
        double visible = Math.Max(1, width);
        var clip = index?.Visible(renderer, document, font, options, scroll, scroll + visible);
        var (start, end) = clip is { } range ? (range.Start, range.End) : SelectWindow(text, focus, scroll, visible, advance);
        TextLayoutCache.Key key = new(new(null, document, start, end - start), font, options, _generation);
        if (_windows.TryAcquire(key, out var cached, document.Revision))
        {
            Remember(cached.Value);
            return cached;
        }
        var lease = _windows.AcquireForBuild(key);
        try
        {
            var output = lease.Value;
            output.Reset(font, options);
            double left;
            if (clip is { } strip)
            {
                left = strip.Left;
                using var part = renderer.Prepare(new string(text.Range(start, end - start, ref _scratch)), font, options);
                part.Value.Lines[0].Run.CopyTo(_joined);
            }
            else { left = Join(renderer, font, options, text, start, end, advance); }
            double height = options.LineHeight ?? _joined.NaturalLineHeight;
            double baseline = (height + _joined.Ascent - _joined.Descent) / 2;
            output.StoreWindow(text.Range(start, end - start, ref _scratch), start, text.Length);
            output.Add(new(start, end - start, end - start, end - start, _joined, _joined.Width, left, 0, height, baseline, false));
            output.Width = left + _joined.Width + (text.Length - end) * advance;
            output.Height = height;
            Remember(output);
            _windows.Publish(key, lease, output.CapacityBytes, document.Revision);
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private bool CanReuse(int length, int focus, double scroll, double visible) => _end > 0 && _start < length && (focus >= 0
            ? (focus >= _start + 32 || _start == 0) && (focus <= _end - 32 || _end >= length - 1)
            : (scroll >= _left || _start == 0) && (scroll + visible <= _right || _end >= length));

    private (int Start, int End) SelectWindow(TextDocument text, int focus, double scroll, double visible, double advance)
    {
        int center = focus >= 0 ? Math.Min(focus, text.Length) :
            (int)Math.Clamp((scroll + (visible / 2)) / advance, 0, text.Length);
        bool reuse = CanReuse(text.Length, focus, scroll, visible);
        if (!reuse && focus < 0 && _end > 0)
        {
            if (scroll <= 0) { center = 0; }
            else if (scroll + visible >= _extent - 1) { center = text.Length; }
            else if (Math.Abs(scroll - _left) < visible) { center = _start; }
            else if (Math.Abs(scroll + visible - _right) < visible) { center = _end; }
        }
        int margin = Math.Clamp((int)Math.Ceiling(visible / advance * 4), _step, 65536);
        int start = reuse ? _start : Boundary(text, Math.Max(0, center - margin) / _step * _step);
        int end = reuse ? Math.Min(_end, text.Length) :
            Boundary(text, (int)Math.Min(text.Length, ((long)center + margin + _step - 1) / _step * _step));
        if (reuse && _end >= text.Length - 1) { end = text.Length; }
        if (end <= start) { start = Boundary(text, Math.Max(0, end - (2 * _step))); }
        return (start, end);
    }

    private double Join(TextRenderer renderer, Font font, TextLayoutOptions options, TextDocument text,
        int start, int end, double advance)
    {
        double left = start == _start ? _left : start * advance;
        int position = start;
        while (position < end)
        {
            int target = ((position / _step) + 1) * _step;
            var remaining = text.Range(position, end - position, ref _scratch);
            int next = target >= end ? end : position + Break(remaining, target - position, remaining.Length);
            var chars = remaining[..(next - position)];
            ref var chunk = ref _chunks[(position / _step) % _chunks.Length];
            if (chunk is null || !chars.SequenceEqual(chunk)) { chunk = new string(chars); }
            using var prepared = renderer.Prepare(chunk, font, options);
            var run = prepared.Value.Lines[0].Run;
            if (position == start) { run.CopyTo(_joined); }
            else { _joined.Append(run); }
            if (next == _start && start > 0) { left = Math.Max(0, _left - _joined.Width); }
            if (next == _end && start > _start) { left = Math.Max(0, _right - _joined.Width); }
            position = next;
        }
        return left;
    }

    private void Remember(TextLayoutBuffer layout)
    {
        var line = layout.Lines[0];
        _start = line.Start;
        _end = line.Start + line.Length;
        _left = line.X;
        _right = _left + line.Width;
        _extent = layout.Width;
    }

    internal static int Break(ReadOnlySpan<char> text, int target, int end)
    {
        // Keep joining scripts, combining sequences and ligatures together.
        // Without a word break shape the entire remaining strip as one run.
        for (int i = target; i < end; i++)
        {
            if (text[i - 1] == ' ' && char.IsLetterOrDigit(text[i])) { return i; }
        }
        return end;
    }

    private int Boundary(TextDocument text, int target)
    {
        if (target <= 0 || target >= text.Length) { return Math.Clamp(target, 0, text.Length); }
        int start = Math.Max(target - 34, 0);
        int length = Math.Min(text.Length - start, 96);
        return start + Boundary(text.Range(start, length, ref _scratch), target - start);
    }

    internal static int Boundary(ReadOnlySpan<char> text, int target)
    {
        if (target <= 0 || target >= text.Length) { return Math.Clamp(target, 0, text.Length); }
        int cut = Break(text, target, Math.Min(text.Length, target + 48));
        if (cut < target + 48) { return cut; }
        int i = Math.Max(0, target - 32);
        if (i > 0 && char.IsLowSurrogate(text[i])) { i--; }
        while (i < target) { i += TextSegmentation.GetGraphemeLength(text[i..]); }
        return i;
    }
}
