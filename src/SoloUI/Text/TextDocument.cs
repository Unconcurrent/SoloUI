namespace SoloUI.Text;

/// <summary>Stores committed mutable text independently of its presenters, selections and input sessions.</summary>
/// <remarks>A document is accessed on its creating thread. Immutable strings can be shared with other threads.</remarks>
public sealed class TextDocument : TextSource
{
    private const int _maximumSharedKeyLength = 256;

    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly object _identity = new();
    private TextHistory? _history;
    private string? _snapshot;
    private char[]? _buffer;
    private int _length;
    private int _hardBreakCharacters;
    private long _revision;
    internal int LastChangeStart { get; private set; }
    private long _lastTicket;
    private long _firstRead;
    private long[] _nestedReads = [];
    private int _readCount;
    private TextDependencies? _dependencies;

    /// <summary>Creates a document with the supplied initial text.</summary>
    public TextDocument(string text = "")
    {
        ArgumentNullException.ThrowIfNull(text);
        _snapshot = text;
        _length = text.Length;
        _hardBreakCharacters = HardLineBreak.Count(text);
    }

    /// <inheritdoc/>
    public override int Length
    {
        get { VerifyAccess(); return _length; }
    }

    /// <inheritdoc/>
    public override long Revision
    {
        get { VerifyAccess(); return _revision; }
    }

    private DocumentLines? _lines;
    internal DocumentLines Lines => _lines ??= new(CurrentText);

    internal bool HasHardBreaks => _hardBreakCharacters != 0;

    /// <inheritdoc/>
    public override string GetText()
    {
        VerifyAccess();
        return _snapshot ??= new(CurrentText);
    }

    /// <summary>Replaces a range of committed text, using UTF-16 offsets.</summary>
    /// <exception cref="InvalidOperationException">The document belongs to a different thread or is borrowed.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The range is outside the current text.</exception>
    public void Replace(int start, int removedLength, ReadOnlySpan<char> insertedText)
        => ReplaceCore(start, removedLength, insertedText, default, null);

    // Whole assignments can keep their supplied storage until a range edit requires a writable buffer.
    internal void SetText(string text) => ReplaceCore(0, _length, text, default, null, _buffer is null ? text : null);

    internal bool ReplaceFromEditor(int start, int removedLength, ReadOnlySpan<char> insertedText, TextEditGroup edit,
        TextInputDeliverySequence? delivery = null, int? editorCaret = null, Action? committed = null, int? editorAnchor = null,
        object? selectionOwner = null) =>
        ReplaceCore(start, removedLength, insertedText, edit, null, delivery: delivery, requestedCaret: editorCaret,
            committed: committed, requestedAnchor: editorAnchor, selectionOwner: selectionOwner);

    internal bool CanReplay(bool redo)
    {
        VerifyAccess();
        return _history?.CanReplay(redo) == true;
    }

    internal bool Replay(bool redo, object origin)
    {
        VerifyAccess();
        return _history is { } history && history.TryReplay(redo, out int start, out int removedLength, out var inserted, out var move)
            && (move is { } rotation ? Rotate(rotation, null, 0, redo, null)
                : ReplaceCore(start, removedLength, inserted, new(origin, 0), redo));
    }

    internal bool RotateFromEditor(TextRotation rotation, object origin, int caret, Action committed)
        => Rotate(rotation, origin, caret, null, committed);

    private bool Rotate(TextRotation rotation, object? origin, int caret, bool? replay, Action? committed)
    {
        VerifyAccess();
        if (_readCount != 0) { throw new InvalidOperationException("The document cannot change while it is borrowed."); }
        if (rotation.Start < 0 || rotation.Start >= rotation.Split || rotation.Split >= rotation.End || rotation.End > _length)
        {
            throw new ArgumentOutOfRangeException(nameof(rotation));
        }

        long revision = checked(_revision + 1);
        char[] buffer = EnsureBuffer(_length);
        var history = _history ??= new();
        if (replay is { } redo) { history.Advance(redo); }
        else { history.RecordRotation(rotation); }

        _lines = null;
        rotation.Apply(buffer.AsSpan(0, _length));
        _buffer = buffer;
        _snapshot = null;
        LastChangeStart = 0;
        _revision = revision;
        committed?.Invoke();
        _dependencies?.Commit(new(this, _identity, revision, 0, 0, 0, origin, caret, Rotation: rotation));
        return true;
    }

    private bool ReplaceCore(int start, int removedLength, ReadOnlySpan<char> insertedText, TextEditGroup edit, bool? replay,
        string? initialText = null, TextInputDeliverySequence? delivery = null, int? requestedCaret = null,
        Action? committed = null, int? requestedAnchor = null, object? selectionOwner = null)
    {
        VerifyAccess();
        if (_readCount != 0) { throw new InvalidOperationException("The document cannot change while it is borrowed."); }
        if ((uint)start > (uint)_length) { throw new ArgumentOutOfRangeException(nameof(start)); }
        if (removedLength < 0 || removedLength > _length - start)
        {
            throw new ArgumentOutOfRangeException(nameof(removedLength));
        }

        int editorCaret = requestedCaret ?? (edit.Origin is not null ? checked(start + insertedText.Length) : 0);
        ReadOnlySpan<char> previous = CurrentText;
        NormalizeChange(previous.Slice(start, removedLength), ref start, ref removedLength, ref insertedText);
        if (removedLength == 0 && insertedText.IsEmpty) { return false; }
        int length = checked(_length - removedLength + insertedText.Length);
        long revision = checked(_revision + 1);
        char[]? destination = initialText is null ? EnsureBuffer(length) : null;
        if (replay is { } redo)
        {
            (_history ?? throw new InvalidOperationException("No text history is being replayed.")).Advance(redo);
        }
        else if (edit.Origin is not null || _history is not null)
        {
            (_history ??= new()).Record(start, previous.Slice(start, removedLength), insertedText, edit);
        }

        if (_lines is not null && !_lines.Update(previous, start, removedLength, insertedText)) { _lines = null; }
        int oldEnd = start + removedLength;
        _hardBreakCharacters += HardLineBreak.Count(insertedText) - HardLineBreak.Count(previous.Slice(start, removedLength));
        if (destination is not null)
        {
            previous[oldEnd..].CopyTo(destination.AsSpan(start + insertedText.Length));
            insertedText.CopyTo(destination.AsSpan(start));
        }
        _buffer = destination;
        _length = length;
        _revision = revision;
        _snapshot = initialText;
        LastChangeStart = start;
        // A stock drop owes native acknowledgment once the edit exists, even if a notification later fails.
        committed?.Invoke();
        _dependencies?.Commit(new(this, _identity, revision, start, removedLength, insertedText.Length,
            edit.Origin, editorCaret, delivery, EditorAnchor: requestedAnchor, EditorSelection: selectionOwner));
        return true;
    }

    internal override IDisposable Subscribe(Action<TextChange>? apply, Action? publish)
    {
        VerifyAccess();
        return (_dependencies ??= new()).Add(apply, publish);
    }

    internal override TextContentKey GetContentKey(int start, int length)
    {
        VerifyAccess();
        // A complete short string can share cached shaping without scanning a long document on each lookup.
        if (_buffer is null && _snapshot is { } text && start == 0 && length == _length && length <= _maximumSharedKeyLength)
        {
            return new(text, null, start, length);
        }
        return new(null, _identity, start, length);
    }

    internal override ReadOnlySpan<char> ReadSpan(int depth, long ticket)
    {
        VerifyAccess();
        if ((uint)depth >= (uint)_readCount || (depth == 0 ? _firstRead : _nestedReads[depth - 1]) != ticket)
        {
            throw new InvalidOperationException("This text read has ended.");
        }

        return CurrentText;
    }

    internal override void EndRead(int depth, long ticket)
    {
        VerifyAccess();
        if ((uint)depth >= (uint)_readCount || (depth == 0 ? _firstRead : _nestedReads[depth - 1]) != ticket) { return; }
        if (depth != _readCount - 1) { throw new InvalidOperationException("Dispose nested text reads in reverse order."); }
        _readCount--;
    }

    private protected override (int Depth, long Ticket) BeginRead()
    {
        VerifyAccess();
        long ticket = checked(_lastTicket + 1);
        int depth = _readCount;
        if (depth == 0) { _firstRead = ticket; }
        else
        {
            if (_nestedReads.Length < depth) { Array.Resize(ref _nestedReads, Math.Max(depth, _nestedReads.Length * 2)); }
            _nestedReads[depth - 1] = ticket;
        }

        _lastTicket = ticket;
        _readCount++;
        return (depth, ticket);
    }

    private ReadOnlySpan<char> CurrentText => _buffer is { } buffer ? buffer.AsSpan(0, _length) : _snapshot.AsSpan();

    private char[] EnsureBuffer(int length)
    {
        if (_buffer is { } existing && existing.Length >= length) { return existing; }
        int capacity = _buffer?.Length ?? 0;
        int growth = capacity <= Array.MaxLength / 2 ? capacity * 2 : capacity;
        // A large paste is commonly followed by typing. Keep a small amount of
        // headroom so the next character does not copy the entire document.
        int reserve = length > 4096 ? Math.Min(Array.MaxLength - length, 1024) : 0;
        char[] replacement = new char[Math.Max(length + reserve, Math.Max(32, growth))];
        CurrentText[..Math.Min(_length, length)].CopyTo(replacement);
        return replacement;
    }

    private static void NormalizeChange(scoped ReadOnlySpan<char> previous, ref int start, ref int removedLength,
        ref ReadOnlySpan<char> inserted)
    {
        // Preserve a common prefix or suffix in a whole-Text assignment so unrelated selected slices stay current.
        int prefix = 0;
        int common = Math.Min(previous.Length, inserted.Length);
        while (prefix < common && previous[prefix] == inserted[prefix]) { prefix++; }
        int suffix = 0;
        while (suffix < common - prefix && previous[^(suffix + 1)] == inserted[^(suffix + 1)]) { suffix++; }
        start += prefix;
        removedLength -= prefix + suffix;
        inserted = inserted.Slice(prefix, inserted.Length - prefix - suffix);
    }

    private void VerifyAccess()
    {
        if (Environment.CurrentManagedThreadId != _thread)
        {
            throw new InvalidOperationException("Access a text document on its creating thread.");
        }
    }
}
