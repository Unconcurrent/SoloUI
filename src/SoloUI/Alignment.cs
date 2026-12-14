namespace SoloUI;

/// <summary>Where content sits along one axis when it has more room than it needs.</summary>
/// <remarks>Used for both axes: a control's horizontal and vertical alignment, a stack's cross axis and text drawing.</remarks>
public enum Alignment
{
    /// <summary>At the leading edge: left horizontally, top vertically.</summary>
    Start,

    /// <summary>Centred.</summary>
    Center,

    /// <summary>At the trailing edge: right horizontally, bottom vertically.</summary>
    End,

    /// <summary>Filling the whole room. Text drawing does not accept it.</summary>
    Stretch,
}

[Flags]
internal enum AlignmentArrangement : byte
{
    None = 0,
    Aligned = 1,
    HorizontalOverride = 2,
    VerticalOverride = 4,
    Exact = 8,
}
