namespace SoloUI.Text;

/// <summary>Provides committed text for one or more independent text views.</summary>
public abstract class TextSource
{
    private protected TextSource() { }

    /// <summary>Returns an immutable text source backed by the supplied string.</summary>
    public static TextSource FromString(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new StringSource(text);
    }

    /// <summary>Gets the length of the current text in UTF-16 code units.</summary>
    public abstract int Length { get; }

    /// <summary>Gets the revision of the current committed content.</summary>
    public abstract long Revision { get; }

    /// <summary>Returns the current text as an immutable string.</summary>
    /// <remarks>Mutable sources may materialize a string on the first read of a revision.</remarks>
    public abstract string GetText();

    /// <summary>Borrows the current text for synchronous range reads.</summary>
    /// <remarks>Dispose nested reads in reverse acquisition order. A mutable source cannot change during a read.</remarks>
    public TextReadLease Read() => new(this, Revision, BeginRead());

    internal abstract TextContentKey GetContentKey(int start, int length);
    internal virtual void CopyRange(int depth, long ticket, int start, Span<char> destination) =>
        ReadSpan(depth, ticket).Slice(start, destination.Length).CopyTo(destination);

    internal virtual int ReadLength(int depth, long ticket) => ReadSpan(depth, ticket).Length;
    internal abstract ReadOnlySpan<char> ReadSpan(int depth, long ticket);
    internal virtual void EndRead(int depth, long ticket) { }
    internal virtual IDisposable? Subscribe(Action<TextChange>? apply, Action? publish) => null;
    private protected virtual (int Depth, long Ticket) BeginRead() => default;

    private sealed class StringSource(string text) : TextSource
    {
        public override int Length => text.Length;
        public override long Revision => 0;
        public override string GetText() => text;
        internal override ReadOnlySpan<char> ReadSpan(int depth, long ticket) => text;
        internal override TextContentKey GetContentKey(int start, int length) => new(text, null, start, length);
    }
}

internal readonly record struct TextChange(TextSource Source, object Identity, long Revision, int Start, int Removed, int Inserted,
    object? Origin = null, int EditorCaret = 0, TextInputDeliverySequence? Delivery = null, TextRotation? Rotation = null,
    int? EditorAnchor = null, object? EditorSelection = null);

/// <summary>A synchronous read of a specific revision of a text source.</summary>
public readonly ref struct TextReadLease
{
    private readonly TextSource? _source;
    private readonly int _depth;
    private readonly long _ticket;

    internal TextReadLease(TextSource source, long revision, (int Depth, long Ticket) read)
    {
        _source = source;
        (_depth, _ticket) = read;
        Revision = revision;
    }

    private TextSource Source => _source ?? throw new InvalidOperationException("No text source is borrowed.");
    internal ReadOnlySpan<char> Span => Source.ReadSpan(_depth, _ticket);

    /// <summary>Gets the borrowed text length in UTF-16 code units.</summary>
    public int Length => Source.ReadLength(_depth, _ticket);

    /// <summary>Gets the revision held by this read.</summary>
    public long Revision { get; }

    /// <summary>Copies exactly as many UTF-16 code units as the destination has space for.</summary>
    public void CopyTo(int start, Span<char> destination) => Source.CopyRange(_depth, _ticket, start, destination);

    /// <summary>Releases this read.</summary>
    public void Dispose() => _source?.EndRead(_depth, _ticket);
}

// A cache entry can remember document identity without keeping the document and its views alive.
internal readonly record struct TextContentKey(string? Text, object? Identity, int Start, int Length, object? Style = null);

internal readonly ref struct TextInput(TextContentKey key, long revision, ReadOnlySpan<char> characters, TextStyles? styles = null,
    bool tabularDigits = false, RowTextBatch? rowBatch = null, bool transient = false)
{
    internal TextInput(string text, RowTextBatch? rowBatch = null)
        : this(new(text, null, 0, text.Length), 0, text, rowBatch: rowBatch) { }

    internal TextContentKey Key { get; } = key;
    internal long Revision { get; } = revision;
    internal ReadOnlySpan<char> Characters { get; } = characters;
    internal TextStyles? Styles { get; } = styles;
    internal bool TabularDigits { get; } = tabularDigits;
    internal RowTextBatch? RowBatch { get; } = rowBatch;
    internal bool Transient { get; } = transient;
}
