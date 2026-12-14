using System.Drawing;

namespace SoloUI.Drawing;

/// <summary>A clamped two-colour linear gradient in local logical coordinates.</summary>
public readonly struct LinearGradient : IEquatable<LinearGradient>
{
    /// <summary>Creates a gradient interpolated in premultiplied encoded sRGB.</summary>
    /// <param name="start">The finite position of the first colour.</param>
    /// <param name="end">The finite position of the last colour; equal endpoints give the last colour everywhere.</param>
    /// <param name="startColor">The first straight-alpha colour; Empty is invalid.</param>
    /// <param name="endColor">The last straight-alpha colour; Empty is invalid.</param>
    public LinearGradient(PointF start, PointF end, Color startColor, Color endColor)
    {
        if (!float.IsFinite(start.X) || !float.IsFinite(start.Y)) { throw new ArgumentOutOfRangeException(nameof(start)); }
        if (!float.IsFinite(end.X) || !float.IsFinite(end.Y)) { throw new ArgumentOutOfRangeException(nameof(end)); }
        if (startColor.IsEmpty) { throw new ArgumentException("An unset gradient colour is invalid.", nameof(startColor)); }
        if (endColor.IsEmpty) { throw new ArgumentException("An unset gradient colour is invalid.", nameof(endColor)); }
        Start = start;
        End = end;
        StartColor = startColor;
        EndColor = endColor;
    }

    /// <summary>Gets the first position in logical units.</summary>
    public PointF Start { get; }
    /// <summary>Gets the last position in logical units.</summary>
    public PointF End { get; }
    /// <summary>Gets the first straight-alpha colour.</summary>
    public Color StartColor { get; }
    /// <summary>Gets the last straight-alpha colour.</summary>
    public Color EndColor { get; }

    /// <inheritdoc/>
    public bool Equals(LinearGradient other) => Start.Equals(other.Start) && End.Equals(other.End)
        && StartColor.Equals(other.StartColor) && EndColor.Equals(other.EndColor);
    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is LinearGradient other && Equals(other);
    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Start, End, StartColor, EndColor);
    /// <summary>Compares both positions and colours.</summary>
    public static bool operator ==(LinearGradient left, LinearGradient right) => left.Equals(right);
    /// <summary>Returns whether a position or colour differs.</summary>
    public static bool operator !=(LinearGradient left, LinearGradient right) => !left.Equals(right);
}
