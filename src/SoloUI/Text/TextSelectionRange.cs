namespace SoloUI.Text;

/// <summary>Describes one endpoint of a surface text selection at its observed revision.</summary>
public readonly struct TextSelectionEndpoint
{
    private readonly Control? _control;
    private readonly object? _member;

    internal TextSelectionEndpoint(Control control, object member, int offset, TextAffinity affinity)
    {
        _control = control;
        _member = member;
        Offset = offset;
        Affinity = affinity;
    }

    /// <summary>Gets the control presenting the text at this endpoint.</summary>
    public Control Control => _control ?? throw new InvalidOperationException("The selection endpoint is uninitialized.");

    /// <summary>Gets the opaque identity of the text presentation, comparable by reference.</summary>
    public object Member => _member ?? throw new InvalidOperationException("The selection endpoint is uninitialized.");

    /// <summary>Gets the grapheme-aligned UTF-16 offset within that presentation.</summary>
    public int Offset { get; }

    /// <summary>Gets the endpoint's affinity at a visual boundary.</summary>
    public TextAffinity Affinity { get; }
}

/// <summary>An immutable description of a noncollapsed text selection on a surface.</summary>
public readonly struct TextSelectionRange
{
    private readonly Control? _scopeOwner;

    internal TextSelectionRange(Control scopeOwner, TextSelectionEndpoint anchor, TextSelectionEndpoint activeEnd, long revision)
    {
        _scopeOwner = scopeOwner;
        Anchor = anchor;
        ActiveEnd = activeEnd;
        Revision = revision;
    }

    /// <summary>Gets the control that bounds the selection, or the surface root for unrestricted selection.</summary>
    public Control ScopeOwner => _scopeOwner ?? throw new InvalidOperationException("The selection range is uninitialized.");

    /// <summary>Gets the fixed end of the selection.</summary>
    public TextSelectionEndpoint Anchor { get; }

    /// <summary>Gets the movable end of the selection.</summary>
    public TextSelectionEndpoint ActiveEnd { get; }

    /// <summary>Gets the revision of this selection within its surface owner's lifetime.</summary>
    public long Revision { get; }
}
