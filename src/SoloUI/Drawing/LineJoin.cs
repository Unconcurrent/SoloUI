namespace SoloUI.Drawing;

/// <summary>The shape joining consecutive stroke segments.</summary>
public enum LineJoin
{
    /// <summary>Intersects outer edges, falling back to bevel beyond the miter limit of four.</summary>
    Miter,
    /// <summary>Joins outer edges with a circular sector.</summary>
    Round,
    /// <summary>Connects outer edges with a straight bevel.</summary>
    Bevel,
}
