namespace SoloUI.Text;

/// <summary>Identifies the nearest grapheme caret and the visual line chosen by a text hit test.</summary>
public readonly record struct TextHitTest
{
    internal TextHitTest(int index, int lineIndex, bool isInside, TextAffinity affinity)
    {
        Index = index;
        LineIndex = lineIndex;
        IsInside = isInside;
        Affinity = affinity;
    }

    /// <summary>Gets the caret position as a UTF-16 offset in the original text.</summary>
    public int Index { get; }
    /// <summary>Gets the zero-based visual line index.</summary>
    public int LineIndex { get; }
    /// <summary>Gets whether the point lies within that line's measured rectangle.</summary>
    public bool IsInside { get; }
    /// <summary>Gets the affinity that preserves the chosen visual line at a soft wrap.</summary>
    public TextAffinity Affinity { get; }
}
