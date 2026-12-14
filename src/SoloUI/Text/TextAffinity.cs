namespace SoloUI.Text;

/// <summary>Chooses the visual side of a source position shared by two wrapped lines.</summary>
public enum TextAffinity
{
    /// <summary>Attaches to the following grapheme, choosing the next line start at a soft wrap.</summary>
    Forward,
    /// <summary>Attaches to the preceding grapheme, choosing the previous line end at a soft wrap.</summary>
    Backward,
}
