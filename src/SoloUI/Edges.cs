namespace SoloUI;

/// <summary>
/// Edges of a rectangle, used by <c>Dock</c>, <c>Anchor</c> and window resizing. Values combine.
/// </summary>
[Flags]
public enum Edges
{
    /// <summary>No edge.</summary>
    None = 0,

    /// <summary>The left edge.</summary>
    Left = 1,

    /// <summary>The top edge.</summary>
    Top = 2,

    /// <summary>The right edge.</summary>
    Right = 4,

    /// <summary>The bottom edge.</summary>
    Bottom = 8,

    /// <summary>All four edges: docking fills the remaining space, and anchoring keeps every gap.</summary>
    Fill = Left | Top | Right | Bottom,
}
