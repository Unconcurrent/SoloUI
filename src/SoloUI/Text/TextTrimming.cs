namespace SoloUI.Text;

/// <summary>Determines how text exceeding its layout limits is displayed.</summary>
public enum TextTrimming
{
    /// <summary>Preserves the text without an ellipsis.</summary>
    None,
    /// <summary>Replaces a grapheme-safe suffix with an ellipsis when the width or line limit is exceeded.</summary>
    CharacterEllipsis,
}
