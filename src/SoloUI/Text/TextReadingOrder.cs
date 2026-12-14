using OneFont;
using SoloUI.Input;

namespace SoloUI.Text;

// Composition traversal supplies this order. Member identity survives arrangement and does not come from pixel geometry.
internal sealed class TextReadingOrder
{
    private readonly List<TextSelectionMember> _members = [];

    internal int Count => _members.Count;
    internal TextSelectionMember this[int index] => _members[index];

    internal void Clear()
    {
        foreach (TextSelectionMember member in _members) { member.Detach(this); }
        _members.Clear();
    }

    internal void Add(TextSelectionMember member, Control scope, string separator)
    {
        member.Attach(this, _members.Count, scope, separator);
        _members.Add(member);
    }

    internal bool Contains(TextSelectionMember member) => ReferenceEquals(member.Order, this);
}

// A presentation of a source has its own identity. Two views of the same document are distinct reading-order members.
internal sealed class TextSelectionMember(Control control, Visuals.Text part, TextSource source) : IDragCandidate
{
    private byte[] _graphemes = [];
    private byte[] _words = [];
    private long _segmentedRevision = -1;
    private int _segmentedStart;
    private int _segmentedEnd;
    private long _wordRevision = -1;

    internal Control Control { get; } = control;
    internal Visuals.Text Part { get; } = part;
    internal object Identity { get; } = new();
    internal TextSource Source { get; private set; } = source;
    internal TextReadingOrder? Order { get; private set; }
    internal Control? Scope { get; private set; }
    internal int Index { get; private set; }
    internal string Separator { get; private set; } = "";
    internal bool IsCopyable { get; set; } = true;
    internal bool PlacesCaretOnPress { get; set; }
    internal int LastCaret { get; private set; }
    private long _caretRevision;
    private TextAffinity _caretAffinity;
    internal Action<TextInputDeliverySequence?>? EditorCaretMoved { get; set; }
    internal TextSelectionGesture? Gesture { get; set; }

    Control IDragCandidate.Owner => Control;
    DragCandidateKind IDragCandidate.Kind => DragCandidateKind.Selection;
    bool IDragCandidate.OfferMove(PointerEventArgs args) => Gesture?.OfferMove(this, args) == true;
    void IDragCandidate.CandidateEnded() => Gesture?.CandidateEnded(this);

    internal void SetSource(TextSource source)
    {
        Source = source;
        _segmentedRevision = _wordRevision = -1;
        RememberCaret(0);
    }

    internal void RememberCaret(int offset, TextAffinity affinity = TextAffinity.Forward)
    {
        LastCaret = Math.Min(offset, Source.Length);
        _caretAffinity = affinity;
        _caretRevision = Source.Revision;
    }

    internal void RebaseRememberedCaret(TextChange change)
    {
        if (_caretRevision >= change.Revision) { return; }
        int previousLength = Source.Length - change.Inserted + change.Removed;
        var affinity = change.Rotation.HasValue ? _caretAffinity : TextAffinity.Forward;
        var previous = new TextPosition(this, Math.Min(LastCaret, previousLength), affinity);
        LastCaret = SurfaceTextSelection.Transform(previous, change).Offset;
        _caretRevision = change.Revision;
    }

    private char[] _segmentScratch = [];

    internal int Align(int offset, TextAffinity affinity)
    {
        using var read = Source.Read();
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, read.Length);
        if (offset == 0 || offset == read.Length) { return offset; }
        if (Source is TextDocument plain && plain.At(offset - 1) is >= ' ' and <= '~' &&
            plain.At(offset) is >= ' ' and <= '~') { return offset; }

        if (_segmentedRevision != read.Revision || offset < _segmentedStart || offset >= _segmentedEnd)
        {
            // A hard break ends a grapheme cluster. Include the entire separator so
            // offsets inside a CRLF pair still respect affinity in both directions.
            int start = 0;
            int end = read.Length;
            if (Source is TextDocument { HasHardBreaks: true } document)
            {
                var lines = document.Lines;
                int line = lines.LineAt(offset);
                start = lines[line];
                if (line + 1 < lines.Count) { end = lines[line + 1]; }
            }
            int count = checked(end - start + 1);
            if (_graphemes.Length < count)
            {
                int growth = _graphemes.Length <= Array.MaxLength / 2 ? _graphemes.Length * 2 : count;
                Array.Resize(ref _graphemes, Math.Max(Math.Max(64, growth), count));
            }

            var slice = Source is TextDocument source
                ? source.Range(start, end - start, ref _segmentScratch) : read.Span[start..end];
            TextSegmentation.FillGraphemeStarts(slice, _graphemes);
            _segmentedStart = start;
            _segmentedEnd = end;
            _segmentedRevision = read.Revision;
        }

        if (affinity == TextAffinity.Forward)
        {
            while (offset < _segmentedEnd && _graphemes[offset - _segmentedStart] == 0) { offset++; }
        }
        else
        {
            while (offset > _segmentedStart && _graphemes[offset - _segmentedStart] == 0) { offset--; }
        }
        return offset;
    }

    internal (int Start, int Length) WordAt(int offset, TextAffinity affinity)
    {
        using var read = Source.Read();
        if (_wordRevision != read.Revision)
        {
            int count = checked(read.Length + 1);
            if (_words.Length < count)
            {
                int growth = _words.Length <= Array.MaxLength / 2 ? _words.Length * 2 : count;
                Array.Resize(ref _words, Math.Max(Math.Max(64, growth), count));
            }
            TextSegmentation.FillWordStarts(read.Span, _words);
            _wordRevision = read.Revision;
        }
        int start = offset == read.Length || affinity == TextAffinity.Backward ? Math.Max(0, offset - 1) : offset;
        int end = Math.Min(start + 1, read.Length);
        while (start > 0 && _words[start] == 0) { start--; }
        while (end < read.Length && _words[end] == 0) { end++; }
        int first = Align(start, TextAffinity.Backward);
        return (first, Align(end, TextAffinity.Forward) - first);
    }

    internal void Attach(TextReadingOrder order, int index, Control scope, string separator)
    {
        if (Order is not null) { throw new InvalidOperationException("The text member already belongs to a reading order."); }
        Order = order;
        Index = index;
        Scope = scope;
        Separator = separator;
    }

    internal void Detach(TextReadingOrder order)
    {
        if (!ReferenceEquals(Order, order)) { throw new InvalidOperationException("The text member belongs to another reading order."); }
        Order = null;
        Scope = null;
        Index = -1;
        Separator = "";
    }
}

internal readonly record struct TextPosition(TextSelectionMember Member, int Offset, TextAffinity Affinity)
{
    internal bool IsBefore(TextPosition other)
        => Member.Index < other.Member.Index || (ReferenceEquals(Member, other.Member) && Offset < other.Offset);
}
