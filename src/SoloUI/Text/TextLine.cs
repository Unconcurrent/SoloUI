using System.Drawing;

namespace SoloUI.Text;

/// <summary>Describes one visual line of an immutable text layout.</summary>
public readonly record struct TextLine
{
    internal TextLine(LayoutLine line)
    {
        Start = line.Start;
        Length = line.Length;
        ConsumedLength = line.ConsumedLength;
        VisibleLength = line.VisibleLength;
        Bounds = new((float)line.X, (float)line.Y, (float)line.Width, (float)line.Height);
        Baseline = (float)line.Baseline;
        IsTrimmed = line.IsTrimmed;
    }

    /// <summary>Gets the line's first UTF-16 offset in the original text.</summary>
    public int Start { get; }
    /// <summary>Gets the source length before the hard line break, including any consumed soft-break spaces.</summary>
    public int Length { get; }
    /// <summary>Gets the source length advanced by this line, including breaks or a hidden final suffix.</summary>
    public int ConsumedLength { get; }
    /// <summary>Gets the source length retained before any ellipsis.</summary>
    public int VisibleLength { get; }
    /// <summary>Gets the line rectangle relative to the layout origin, in logical units.</summary>
    public RectangleF Bounds { get; }
    /// <summary>Gets the baseline's logical distance from the layout top.</summary>
    public float Baseline { get; }
    /// <summary>Gets whether the line ends with trimming, even when no ellipsis can fit.</summary>
    public bool IsTrimmed { get; }
}
