namespace SoloUI.Drawing;

/// <summary>The shape of an open stroke's endpoints.</summary>
public enum LineCap
{
    /// <summary>Ends at the endpoint without extension.</summary>
    Butt,
    /// <summary>Extends by half the stroke width with a semicircle.</summary>
    Round,
    /// <summary>Extends by half the stroke width with square corners.</summary>
    Square,
}
