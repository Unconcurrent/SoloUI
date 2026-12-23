namespace SoloUI.Three;

/// <summary>Mutable 2D vector. Arithmetic writes into the receiver and returns it.</summary>
public sealed partial class Vector2(double x = 0, double y = 0)
{
    /// <summary>Gets or sets the X component.</summary>
    public double X { get; set; } = x;
    /// <summary>Gets or sets the Y component.</summary>
    public double Y { get; set; } = y;

    /// <summary>Assigns all components.</summary>
    public Vector2 Set(double x, double y)
    {
        (X, Y) = (x, y);
        return this;
    }

    /// <summary>Copies the components from another vector.</summary>
    public Vector2 Copy(Vector2 v) =>
        Set(v.X, v.Y);

    /// <summary>Fills every component.</summary>
    public Vector2 SetScalar(double value) =>
        Set(value, value);

    /// <summary>Adds a vector.</summary>
    public Vector2 Add(Vector2 v) =>
        Set(X + v.X, Y + v.Y);

    /// <summary>Subtracts a vector.</summary>
    public Vector2 Sub(Vector2 v) =>
        Set(X - v.X, Y - v.Y);

    /// <summary>Adds a scaled vector.</summary>
    public Vector2 AddScaledVector(Vector2 v, double k) =>
        Set(X + k * v.X, Y + k * v.Y);

    /// <summary>Multiplies component by component.</summary>
    public Vector2 Multiply(Vector2 v) =>
        Set(X * v.X, Y * v.Y);

    /// <summary>Scales the vector.</summary>
    public Vector2 MultiplyScalar(double k) =>
        Set(X * k, Y * k);

    /// <summary>Interpolates toward another vector.</summary>
    public Vector2 Lerp(Vector2 v, double t) =>
        Set(X + (v.X - X) * t, Y + (v.Y - Y) * t);

    /// <summary>Reverses the vector.</summary>
    public Vector2 Negate() =>
        Set(-X, -Y);

    /// <summary>Reads consecutive components at the supplied offset.</summary>
    public Vector2 FromArray(ReadOnlySpan<double> source, int offset = 0) =>
        Set(source[offset + 0], source[offset + 1]);

    /// <summary>Creates an independent copy.</summary>
    public Vector2 Clone() => new(X, Y);

    /// <summary>Computes the scalar product.</summary>
    public double Dot(Vector2 v) => X * v.X + Y * v.Y;

    /// <summary>Returns the squared Euclidean length.</summary>
    public double LengthSq() => Dot(this);

    /// <summary>Returns the Euclidean length.</summary>
    public double Length() => Math.Sqrt(LengthSq());

    /// <summary>Normalizes a nonzero vector.</summary>
    public Vector2 Normalize() => Length() is > 0 and var n ? MultiplyScalar(1 / n) : this;
}
