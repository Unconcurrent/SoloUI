namespace SoloUI.Three;

/// <summary>Mutable 4D vector. Arithmetic writes into the receiver and returns it.</summary>
public sealed partial class Vector4(double x = 0, double y = 0, double z = 0, double w = 1)
{
    /// <summary>Gets or sets the X component.</summary>
    public double X { get; set; } = x;
    /// <summary>Gets or sets the Y component.</summary>
    public double Y { get; set; } = y;
    /// <summary>Gets or sets the Z component.</summary>
    public double Z { get; set; } = z;
    /// <summary>Gets or sets the W component.</summary>
    public double W { get; set; } = w;

    /// <summary>Assigns all components.</summary>
    public Vector4 Set(double x, double y, double z, double w)
    {
        (X, Y, Z, W) = (x, y, z, w);
        return this;
    }

    /// <summary>Copies the components from another vector.</summary>
    public Vector4 Copy(Vector4 v) =>
        Set(v.X, v.Y, v.Z, v.W);

    /// <summary>Fills every component.</summary>
    public Vector4 SetScalar(double value) =>
        Set(value, value, value, value);

    /// <summary>Adds a vector.</summary>
    public Vector4 Add(Vector4 v) =>
        Set(X + v.X, Y + v.Y, Z + v.Z, W + v.W);

    /// <summary>Subtracts a vector.</summary>
    public Vector4 Sub(Vector4 v) =>
        Set(X - v.X, Y - v.Y, Z - v.Z, W - v.W);

    /// <summary>Adds a scaled vector.</summary>
    public Vector4 AddScaledVector(Vector4 v, double k) =>
        Set(X + k * v.X, Y + k * v.Y, Z + k * v.Z, W + k * v.W);

    /// <summary>Multiplies component by component.</summary>
    public Vector4 Multiply(Vector4 v) =>
        Set(X * v.X, Y * v.Y, Z * v.Z, W * v.W);

    /// <summary>Scales the vector.</summary>
    public Vector4 MultiplyScalar(double k) =>
        Set(X * k, Y * k, Z * k, W * k);

    /// <summary>Interpolates toward another vector.</summary>
    public Vector4 Lerp(Vector4 v, double t) =>
        Set(X + (v.X - X) * t, Y + (v.Y - Y) * t, Z + (v.Z - Z) * t, W + (v.W - W) * t);

    /// <summary>Reverses the vector.</summary>
    public Vector4 Negate() =>
        Set(-X, -Y, -Z, -W);

    /// <summary>Reads consecutive components at the supplied offset.</summary>
    public Vector4 FromArray(ReadOnlySpan<double> source, int offset = 0) =>
        Set(source[offset + 0], source[offset + 1], source[offset + 2], source[offset + 3]);

    /// <summary>Creates an independent copy.</summary>
    public Vector4 Clone() => new(X, Y, Z, W);

    /// <summary>Computes the scalar product.</summary>
    public double Dot(Vector4 v) => X * v.X + Y * v.Y + Z * v.Z + W * v.W;

    /// <summary>Returns the squared Euclidean length.</summary>
    public double LengthSq() => Dot(this);

    /// <summary>Returns the Euclidean length.</summary>
    public double Length() => Math.Sqrt(LengthSq());

    /// <summary>Normalizes a nonzero vector.</summary>
    public Vector4 Normalize() => Length() is > 0 and var n ? MultiplyScalar(1 / n) : this;
}
