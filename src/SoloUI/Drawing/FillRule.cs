namespace SoloUI.Drawing;

/// <summary>Determines which regions inside a path are filled.</summary>
public enum FillRule
{
    /// <summary>Fills where the signed count of edge crossings is nonzero.</summary>
    NonZero,

    /// <summary>Fills where the number of edge crossings is odd.</summary>
    EvenOdd,
}
