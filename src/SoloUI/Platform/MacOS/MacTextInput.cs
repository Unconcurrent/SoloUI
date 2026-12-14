using System.Drawing;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed class MacTextInput(MacSurface surface, ISurfaceEvents events)
{
    internal static readonly MacRange NotFound = new(nuint.MaxValue >> 1, 0);
    private char[] _surrounding = [];
    private TextInputState _state;
    private int _length;
    private string _marked = string.Empty;
    private MacRange _selectedMark;
    private TextInputDeliverySequence? _delivery;
    private bool _discarding;

    internal bool HasRecipient => _state.Enabled;
    internal bool AcceptsComposition => HasRecipient && _state.Purpose == TextInputPurpose.Normal && !_discarding;
    private TextInputSelection Selection => _state.DocumentSelection ?? new(_state.Caret, _state.SelectionAnchor);
    private int Start => Selection.Start;
    private int End => Selection.End;
    private int SnapshotStart => _state.SurroundingStart;
    private ReadOnlySpan<char> Surrounding => _surrounding.AsSpan(0, _length);
    internal MacRange MarkedRange => AcceptsComposition && _marked.Length != 0 ? new((nuint)Start, (nuint)_marked.Length) : NotFound;
    internal MacRange SelectedRange => !AcceptsComposition ? NotFound : _marked.Length == 0
        ? new((nuint)Start, (nuint)(End - Start)) : new((nuint)Start + _selectedMark.Location, _selectedMark.Length);

    internal void SetState(in TextInputState state, ReadOnlySpan<char> surrounding, nint view)
    {
        bool cancel = AcceptsComposition && (!state.Enabled || state.Purpose != TextInputPurpose.Normal ||
            _delivery is { Retired: true });
        bool moved = _state.CaretBounds != state.CaretBounds || _state.DocumentSelection != state.DocumentSelection;
        _state = state with { SurroundingText = string.Empty };
        if (_surrounding.Length < surrounding.Length) { _surrounding = new char[Math.Max(4000, surrounding.Length)]; }
        surrounding.CopyTo(_surrounding);
        _length = surrounding.Length;
        if (!cancel)
        {
            if (moved && AcceptsComposition) { Send(Get(view, Selector("inputContext")), Selector("invalidateCharacterCoordinates")); }
            return;
        }
        _marked = string.Empty;
        _delivery = null;
        _discarding = true;
        try { Send(Get(view, Selector("inputContext")), Selector("discardMarkedText")); }
        finally { _discarding = false; }
    }

    internal void Insert(nint nativeText, MacRange replacement)
    {
        if (!AcceptsComposition || nativeText == 0) { return; }
        nativeText = StringObject(nativeText);
        int length = checked((int)Get(nativeText, Selector("length")));
        Span<char> text = length <= 128 ? stackalloc char[length] : new char[length];
        MacServices.CopyText(nativeText, text);
        if (text.Length != 0 && char.IsControl(text[0])) { return; }
        if (replacement == NotFound)
        {
            if (text.IsEmpty && End != Start && _state.DocumentSelection.HasValue)
            {
                if (QueueRange(new(Start, End - Start), text, 0)) { _marked = string.Empty; }
            }
            else if (_marked.Length == 0) { events.KeyboardText(text); }
            else if (QueueText(new(0, 0, 0, 0, _state.Revision), text, [])) { _marked = string.Empty; }
            return;
        }
        InsertAtRange(replacement, text);
    }

    internal void Mark(nint nativeText, MacRange selection, MacRange replacement)
    {
        if (!AcceptsComposition || nativeText == 0) { return; }
        string text = MacServices.ReadString(StringObject(nativeText));
        int start = (int)Math.Min(selection.Location, (nuint)text.Length);
        int end = start + (int)Math.Min(selection.Length, (nuint)(text.Length - start));
        if (SplitsSurrogate(text, start)) { start--; }
        if (SplitsSurrogate(text, end)) { end = selection.Length == 0 ? start : end + 1; }
        if (_marked.Length != 0 && replacement != NotFound)
        {
            if (!TryRange(replacement, _marked, out var range)) { return; }
            text = string.Concat(_marked.AsSpan(0, range.Start), text, _marked.AsSpan(range.End));
            start += range.Start;
            end += range.Start;
        }

        if (QueueText(new(0, 0, start, end, _state.Revision), [], text))
        {
            _marked = text;
            _selectedMark = new((nuint)start, (nuint)(end - start));
        }
    }

    internal void Unmark()
    {
        if (!AcceptsComposition || _marked.Length == 0) { return; }
        if (QueueText(new(0, 0, 0, 0, _state.Revision), _marked, [])) { _marked = string.Empty; }
    }

    private bool QueueText(in TextInputChange change, ReadOnlySpan<char> committed, ReadOnlySpan<char> marked)
    {
        if (_delivery is null or { Retired: true }) { _delivery = events.OpenTextDelivery(_state.Revision); }
        if (_delivery is not { } delivery) { return false; }
        events.KeyboardCompositionSequence(delivery, change, committed, marked);
        return true;
    }

    private void InsertAtRange(MacRange requested, ReadOnlySpan<char> text)
    {
        if (_marked.Length == 0 && requested == SelectedRange)
        {
            _ = QueueRange(new(Start, End - Start), text, text.Length);
            return;
        }
        if (requested.Location < (nuint)SnapshotStart) { return; }
        var visible = _marked.Length == 0 ? Surrounding : ProjectedText().AsSpan();
        if (!TryRange(requested with { Location = requested.Location - (nuint)SnapshotStart }, visible, out var relative)) { return; }
        TextInputRange range = new(SnapshotStart + relative.Start, relative.Length);
        int caret = text.Length;
        if (_marked.Length != 0)
        {
            int start = Math.Min(Start, range.Start);
            int end = Math.Max(Start + _marked.Length, range.End);
            int prefixLength = range.Start - start;
            text = string.Concat(visible.Slice(start - SnapshotStart, prefixLength), text,
                visible.Slice(range.End - SnapshotStart, end - range.End));
            caret += prefixLength;
            range = new(start, end - start - _marked.Length + End - Start);
        }

        if (QueueRange(range, text, caret)) { _marked = string.Empty; }
    }

    private bool QueueRange(TextInputRange range, ReadOnlySpan<char> text, int caret)
    {
        if (_state.DocumentSelection.HasValue)
        {
            return QueueText(new(0, 0, 0, 0, _state.Revision, new TextInputReplacement(range, caret)), text, []);
        }

        return range.Start <= Start && range.End >= End && caret == text.Length &&
            QueueText(new(Start - range.Start, range.End - End, 0, 0, _state.Revision), text, []);
    }

    internal static bool TryRange(MacRange range, ReadOnlySpan<char> text, out TextInputRange result)
    {
        result = default;
        if (range.Location > (nuint)text.Length || range.Length > (nuint)text.Length - range.Location) { return false; }
        result = new((int)range.Location, (int)range.Length);
        return !SplitsSurrogate(text, result.Start) && !SplitsSurrogate(text, result.End);
    }

    private static bool SplitsSurrogate(ReadOnlySpan<char> text, int index) => index > 0 && index < text.Length
        && char.IsHighSurrogate(text[index - 1]) && char.IsLowSurrogate(text[index]);

    private static nint StringObject(nint nativeText) =>
        Boolean(nativeText, Selector("isKindOfClass:"), Class("NSAttributedString")) != 0
            ? Get(nativeText, Selector("string")) : nativeText;

    internal nint AttributedSubstring(MacRange requested, out MacRange actual)
    {
        actual = NotFound;
        if (!AcceptsComposition) { return 0; }
        var text = _marked.Length == 0 ? Surrounding : ProjectedText().AsSpan();
        nuint snapshotStart = (nuint)SnapshotStart;
        nuint start = Math.Max(requested.Location, snapshotStart);
        if (start - requested.Location >= requested.Length || start - snapshotStart >= (nuint)text.Length) { return 0; }
        int first = (int)(start - snapshotStart);
        int end = first + (int)Math.Min(requested.Length - (start - requested.Location), (nuint)(text.Length - first));
        if (SplitsSurrogate(text, first)) { first++; }
        if (SplitsSurrogate(text, end)) { end--; }
        if (end <= first) { return 0; }
        actual = new(snapshotStart + (nuint)first, (nuint)(end - first));
        using var content = new MacString(text[first..end]);
        nint attributed = Get(Get(Class("NSAttributedString"), Selector("alloc")), Selector("initWithString:"), content.Handle);
        return Get(attributed, Selector("autorelease"));
    }

    private string ProjectedText() => string.Concat(Surrounding[..Math.Min(_length, Start - SnapshotStart)], _marked,
        Surrounding[Math.Min(_length, End - SnapshotStart)..]);

    internal (MacRect Bounds, MacRange Covered) FirstRect(MacRange requested)
    {
        if (!AcceptsComposition) { return (default, NotFound); }
        int caret = _marked.Length != 0 ? Start + (int)_selectedMark.Location : Selection.Caret;
        if (requested == NotFound) { requested = new((nuint)caret, 0); }
        if (requested.Location > int.MaxValue || requested.Length > int.MaxValue - requested.Location) { return (default, NotFound); }
        TextInputRange range = new((int)requested.Location, (int)requested.Length);
        if (events.TryGetTextInputBounds(_state.Revision, range, _marked, out var covered, out var bounds))
        {
            return (OnScreen(bounds), new((nuint)covered.Start, (nuint)covered.Length));
        }

        int snapshotCaret = Selection.Caret;
        var caretBounds = _state.CaretBounds;
        caretBounds.Width = 0;
        return range.Start <= snapshotCaret && range.End >= snapshotCaret
            ? (OnScreen(caretBounds), new((nuint)snapshotCaret, 0)) : (default, NotFound);
    }

    private MacRect OnScreen(RectangleF bounds)
    {
        var content = surface.ContentOnScreen;
        return new(content.Origin.X + bounds.Left, content.Origin.Y + content.Size.Height - bounds.Bottom,
            bounds.Width, bounds.Height);
    }

    internal nuint CharacterIndex(MacPoint point)
    {
        if (!AcceptsComposition || !double.IsFinite(point.X) || !double.IsFinite(point.Y)) { return NotFound.Location; }
        var content = surface.ContentOnScreen;
        var local = new PointF((float)(point.X - content.Origin.X), (float)(content.Origin.Y + content.Size.Height - point.Y));
        return events.TryGetTextInputIndex(_state.Revision, local, _marked, out int index) ? (nuint)index : NotFound.Location;
    }
}
