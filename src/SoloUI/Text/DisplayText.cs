using System.Drawing;

namespace SoloUI.Text;

// A prefix that fills the available rectangle determines the visible layout.
// Reuse its immutable key across document revisions and across controls.
internal sealed class DisplayText
{
    private readonly string?[] _recent = new string?[32];
    private int _next;

    internal static bool CanClip(TextLayoutOptions options, float height) =>
        float.IsFinite(options.MaximumWidth) && options.LineHeight > 0 &&
        (options.HorizontalAlignment == Alignment.Start || options.Trimming == TextTrimming.CharacterEllipsis) &&
        (options.Wrapping == TextWrapping.NoWrap || float.IsFinite(height));

    internal TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease Prepare(TextRenderer renderer,
        ReadOnlySpan<char> text, Font font, TextLayoutOptions options, float height)
    {
        bool wrap = options.Wrapping == TextWrapping.Wrap;
        double lineHeight = options.LineHeight ?? throw new InvalidOperationException();
        int rows = wrap ? (int)Math.Clamp(Math.Ceiling(height / lineHeight), 1, int.MaxValue) : 1;
        rows = Math.Min(rows, options.MaximumLineCount ?? int.MaxValue);
        if (wrap) { options = options with { MaximumLineCount = rows }; }
        int count = (int)Math.Clamp(Math.Ceiling(options.MaximumWidth / (0.5 * font.Size) + 8), 32, text.Length);
        while (true)
        {
            int end = SingleLineViewport.Boundary(text, count);
            var lease = renderer.Prepare(Intern(text[..end]), font, options);
            var result = lease.Value;
            var last = result.Lines[^1];
            if (end == text.Length || last.IsTrimmed ||
                (wrap ? result.Count == rows && last.Start + last.ConsumedLength < end : result.Width > options.MaximumWidth))
            {
                return lease;
            }
            lease.Dispose();
            count = (int)Math.Min(text.Length, 2L * end);
        }
    }

    private string Intern(ReadOnlySpan<char> chars)
    {
        foreach (var key in _recent)
        {
            if (key is not null && chars.SequenceEqual(key)) { return key; }
        }
        var value = new string(chars);
        if (value.Length <= 8192) { _recent[_next++ & 31] = value; }
        return value;
    }
}

// Unconstrained auto sizing needs the full advance. Store prefix sums at
// whitespace boundaries. An append only reshapes the final incomplete word group.
internal sealed class IntrinsicAdvance
{
    private readonly List<(int End, double Advance)> _prefix = [];
    private TextDocument? _source;
    private Font? _font;
    private object? _renderer;
    private long _generation;
    private long _revision;
    private bool _tabular;

    internal SizeF Measure(TextRenderer renderer, TextDocument source, Font font, TextLayoutOptions options)
    {
        EnsureThrough(renderer, source, font, options, double.PositiveInfinity);
        return new(_prefix.Count == 0 ? 0 : (float)_prefix[^1].Advance, options.LineHeight ?? throw new InvalidOperationException());
    }

    internal (int Start, int End, double Left) Visible(TextRenderer renderer, TextDocument source, Font font,
        TextLayoutOptions options, double left, double right)
    {
        double bleed = 2 * font.Size;
        EnsureThrough(renderer, source, font, options, right + bleed);
        int first = Find(left - bleed);
        int last = Find(right + bleed);
        var (start, x) = first == 0 ? (0, 0d) : _prefix[first - 1];
        return (start, _prefix[last].End, x);
    }

    private int Find(double x)
    {
        int low = 0, high = _prefix.Count - 1;
        while (low < high)
        {
            int mid = low + ((high - low) / 2);
            if (_prefix[mid].Advance < x) { low = mid + 1; }
            else { high = mid; }
        }
        return low;
    }

    private char[] _scratch = [];

    private void EnsureThrough(TextRenderer renderer, TextDocument source, Font font, TextLayoutOptions options, double right)
    {
        if (_source != source || _font != font || _renderer != renderer.RowCacheIdentity ||
            _generation != renderer.FontGeneration || options.TabularDigits != _tabular || source.Revision > _revision + 1)
        {
            _prefix.Clear();
            _source = source;
            _font = font;
            _renderer = renderer.RowCacheIdentity;
            _generation = renderer.FontGeneration;
            _tabular = options.TabularDigits;
        }
        else if (_revision != source.Revision)
        {
            while (_prefix.Count > 0 && _prefix[^1].End >= source.LastChangeStart) { _prefix.RemoveAt(_prefix.Count - 1); }
        }
        _revision = source.Revision;
        using var read = source.Read();
        (int start, double width) = _prefix.Count == 0 ? (0, 0d) : _prefix[^1];
        while (start < read.Length && width < right)
        {
            int length = Math.Min(read.Length - start, 256);
            ReadOnlySpan<char> chars;
            int cut;
            while (true)
            {
                chars = source.Range(start, length, ref _scratch);
                cut = SingleLineViewport.Break(chars, 128, length);
                if (cut < length || length == read.Length - start) { break; }
                length = (int)Math.Min(read.Length - start, 2L * length);
            }
            int end = start + cut;
            using var part = renderer.Prepare(new string(chars[..cut]), font, options);
            width += part.Value.Width;
            _prefix.Add((end, width));
            start = end;
        }
    }
}
