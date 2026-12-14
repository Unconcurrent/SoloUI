namespace SoloUI.Text;

/// <summary>An immutable request for a font family, logical pixel size, weight and style.</summary>
/// <remarks>Resolved faces and fallback chains belong to the text engine, not this request.</remarks>
public sealed class Font : IEquatable<Font>
{
    /// <summary>Creates a font request without loading or resolving a font file.</summary>
    /// <param name="family">A nonblank family name, compared with ordinal case-sensitive equality.</param>
    /// <param name="size">A positive finite height in logical pixels, not typographic points.</param>
    /// <param name="weight">The requested weight, from 100 through 900, inclusive.</param>
    /// <param name="style">The requested upright or italic style.</param>
    public Font(string family, float size, int weight = 400, FontStyle style = FontStyle.Regular)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        if (!float.IsFinite(size))
        {
            throw new ArgumentOutOfRangeException(nameof(size));
        }

        if (weight is < 100 or > 900)
        {
            throw new ArgumentOutOfRangeException(nameof(weight));
        }

        if (style is not (FontStyle.Regular or FontStyle.Italic))
        {
            throw new ArgumentOutOfRangeException(nameof(style));
        }

        Family = family;
        Size = size;
        Weight = weight;
        Style = style;
    }

    /// <summary>Gets the requested family name; no font-file identity is stored here.</summary>
    public string Family { get; }

    /// <summary>Gets the requested height in logical pixels.</summary>
    public float Size { get; }

    /// <summary>Gets the requested weight, from 100 through 900.</summary>
    public int Weight { get; }

    /// <summary>Gets the requested upright or italic style.</summary>
    public FontStyle Style { get; }

    /// <inheritdoc/>
    public bool Equals(Font? other) => other is not null
        && string.Equals(Family, other.Family, StringComparison.Ordinal)
        && Size == other.Size && Weight == other.Weight && Style == other.Style;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Font other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(StringComparer.Ordinal.GetHashCode(Family), Size, Weight, Style);

    /// <summary>Compares all request values; two null requests are equal.</summary>
    public static bool operator ==(Font? left, Font? right) => Equals(left, right);

    /// <summary>Returns whether two requests differ in any value or only one is null.</summary>
    public static bool operator !=(Font? left, Font? right) => !Equals(left, right);
}
