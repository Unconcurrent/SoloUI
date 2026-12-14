namespace SoloUI.Text;

/// <summary>Determines how text uses its maximum line width.</summary>
public enum TextWrapping
{
    /// <summary>Keeps each paragraph on one line.</summary>
    NoWrap,
    /// <summary>Breaks at legal word boundaries, or at grapheme boundaries when a word cannot fit.</summary>
    Wrap,
}
