namespace SoloUI;

/// <summary>The size of a grid column or row: fixed, fit to content, or a share of the remaining space.</summary>
public readonly record struct GridLength
{
    private GridLength(GridLengthKind kind, float value)
    {
        Kind = kind;
        Value = value;
    }

    /// <summary>Gets a track sized to its largest content.</summary>
    public static GridLength Auto => new(GridLengthKind.Auto, 0);

    /// <summary>Gets what kind of size this is.</summary>
    public GridLengthKind Kind { get; }

    /// <summary>Gets the size in logical units for a fixed track, the weight for a share, and 0 for fit to content.</summary>
    public float Value { get; }

    /// <summary>Creates a track of <paramref name="size"/> logical units.</summary>
    /// <param name="size">The track size.</param>
    /// <returns>The length.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is negative or not finite.</exception>
    public static GridLength Fixed(float size) => new(GridLengthKind.Fixed, Valid(size, nameof(size), allowZero: true));

    /// <summary>Creates a track taking <paramref name="weight"/> shares of the space left after fixed and fitted tracks.</summary>
    /// <param name="weight">The weight relative to the other shared tracks; 1 by default.</param>
    /// <returns>The length.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="weight"/> is not positive and finite.</exception>
    public static GridLength Share(float weight = 1) => new(GridLengthKind.Share, Valid(weight, nameof(weight), allowZero: false));

    private static float Valid(float value, string name, bool allowZero)
    {
        if (!float.IsFinite(value) || value < 0 || (!allowZero && value == 0))
        {
            throw new ArgumentOutOfRangeException(name, value, "The value must be finite and positive.");
        }

        return value;
    }
}

/// <summary>What kind of size a <see cref="GridLength"/> is.</summary>
public enum GridLengthKind
{
    /// <summary>Sized to its largest content.</summary>
    Auto,

    /// <summary>A fixed size in logical units.</summary>
    Fixed,

    /// <summary>A share of the space left after fixed and fitted tracks.</summary>
    Share,
}
