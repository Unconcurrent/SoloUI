using System.Drawing;

namespace SoloUI.Drawing;

/// <summary>Immutable logical metrics for an analytic rectangle shadow; the drawing call supplies its bounds.</summary>
public readonly struct RectangleShadow : IEquatable<RectangleShadow>
{
    /// <summary>Creates shadow metrics without allocating a bitmap or performing any rendering.</summary>
    /// <param name="offset">The finite displacement in logical pixels.</param>
    /// <param name="blurRadius">The finite, nonnegative blur radius in logical pixels.</param>
    /// <param name="color">The shadow colour; <see cref="System.Drawing.Color.Empty"/> is invalid.</param>
    public RectangleShadow(PointF offset, float blurRadius, Color color)
    {
        if (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(offset));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(blurRadius);
        if (!float.IsFinite(blurRadius))
        {
            throw new ArgumentOutOfRangeException(nameof(blurRadius));
        }

        if (color.IsEmpty)
        {
            throw new ArgumentException("An unset colour cannot be used for a shadow.", nameof(color));
        }

        Offset = offset;
        BlurRadius = blurRadius;
        Color = color;
    }

    /// <summary>Gets zero offset and blur with an explicit transparent colour.</summary>
    public static RectangleShadow None { get; } = new(PointF.Empty, 0, System.Drawing.Color.Transparent);

    /// <summary>Gets the displacement from the rectangle in logical pixels.</summary>
    public PointF Offset { get; }

    /// <summary>Gets the nonnegative blur radius in logical pixels.</summary>
    public float BlurRadius { get; }

    /// <summary>Gets the shadow's straight-alpha encoded-sRGB colour.</summary>
    public Color Color { get; }

    /// <inheritdoc/>
    public bool Equals(RectangleShadow other) => Offset.Equals(other.Offset)
        && BlurRadius == other.BlurRadius && Color.Equals(other.Color);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is RectangleShadow other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Offset, BlurRadius, Color);

    /// <summary>Compares the displacement, blur and colour values.</summary>
    public static bool operator ==(RectangleShadow left, RectangleShadow right) => left.Equals(right);

    /// <summary>Returns whether the displacement, blur or colour differs.</summary>
    public static bool operator !=(RectangleShadow left, RectangleShadow right) => !left.Equals(right);
}
