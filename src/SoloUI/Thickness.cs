using System.Drawing;

namespace SoloUI;

/// <summary>Space around the four edges of a rectangle, in logical units, used for <c>Margin</c> and <c>Padding</c>.</summary>
public readonly record struct Thickness
{
    /// <summary>Creates the same thickness on all four edges.</summary>
    /// <param name="uniform">The thickness of every edge.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="uniform"/> is negative or not finite.</exception>
    public Thickness(float uniform)
        : this(uniform, uniform, uniform, uniform)
    {
    }

    /// <summary>Creates one thickness for the left and right edges and one for the top and bottom.</summary>
    /// <param name="horizontal">The left and right thickness.</param>
    /// <param name="vertical">The top and bottom thickness.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is negative or not finite.</exception>
    public Thickness(float horizontal, float vertical)
        : this(horizontal, vertical, horizontal, vertical)
    {
    }

    /// <summary>Creates a thickness from its four edges.</summary>
    /// <param name="left">The left thickness.</param>
    /// <param name="top">The top thickness.</param>
    /// <param name="right">The right thickness.</param>
    /// <param name="bottom">The bottom thickness.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is negative or not finite.</exception>
    public Thickness(float left, float top, float right, float bottom)
    {
        Left = Valid(left, nameof(left));
        Top = Valid(top, nameof(top));
        Right = Valid(right, nameof(right));
        Bottom = Valid(bottom, nameof(bottom));
    }

    /// <summary>Gets a thickness of zero on every edge.</summary>
    public static Thickness Zero => default;

    /// <summary>Gets the left thickness.</summary>
    public float Left { get; }

    /// <summary>Gets the top thickness.</summary>
    public float Top { get; }

    /// <summary>Gets the right thickness.</summary>
    public float Right { get; }

    /// <summary>Gets the bottom thickness.</summary>
    public float Bottom { get; }

    /// <summary>Gets the sum of the left and right thickness.</summary>
    public float Horizontal => Left + Right;

    /// <summary>Gets the sum of the top and bottom thickness.</summary>
    public float Vertical => Top + Bottom;

    internal SizeF Inset(SizeF size, float extraHeight = 0) => new(
        (float)Math.Max(0, (double)size.Width - Left - Right),
        (float)Math.Max(0, (double)size.Height - Top - Bottom - extraHeight));

    internal SizeF Outset(SizeF size, float extraHeight = 0) => new(
        (float)Math.Min(float.MaxValue, (double)size.Width + Left + Right),
        (float)Math.Min(float.MaxValue, (double)size.Height + Top + Bottom + extraHeight));

    private static float Valid(float value, string name)
    {
        // Edge case: NaN fails the comparison and is rejected with the infinities.
        if (!(value >= 0f && float.IsFinite(value)))
        {
            throw new ArgumentOutOfRangeException(name, value, "A thickness must be finite and not negative.");
        }

        return value;
    }
}
