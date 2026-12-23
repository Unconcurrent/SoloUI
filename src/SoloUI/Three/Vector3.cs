namespace SoloUI.Three;

/// <summary>Mutable 3D vector. Arithmetic writes into the receiver and returns it.</summary>
public sealed partial class Vector3(double x = 0, double y = 0, double z = 0)
{
    /// <summary>Gets or sets the X component.</summary>
    public double X { get; set; } = x;
    /// <summary>Gets or sets the Y component.</summary>
    public double Y { get; set; } = y;
    /// <summary>Gets or sets the Z component.</summary>
    public double Z { get; set; } = z;

    /// <summary>Assigns all components.</summary>
    public Vector3 Set(double x, double y, double z)
    {
        (X, Y, Z) = (x, y, z);
        return this;
    }

    /// <summary>Copies the components from another vector.</summary>
    public Vector3 Copy(Vector3 v) =>
        Set(v.X, v.Y, v.Z);

    /// <summary>Fills every component.</summary>
    public Vector3 SetScalar(double value) =>
        Set(value, value, value);

    /// <summary>Adds a vector.</summary>
    public Vector3 Add(Vector3 v) =>
        Set(X + v.X, Y + v.Y, Z + v.Z);

    /// <summary>Subtracts a vector.</summary>
    public Vector3 Sub(Vector3 v) =>
        Set(X - v.X, Y - v.Y, Z - v.Z);

    /// <summary>Adds a scaled vector.</summary>
    public Vector3 AddScaledVector(Vector3 v, double k) =>
        Set(X + k * v.X, Y + k * v.Y, Z + k * v.Z);

    /// <summary>Multiplies component by component.</summary>
    public Vector3 Multiply(Vector3 v) =>
        Set(X * v.X, Y * v.Y, Z * v.Z);

    /// <summary>Scales the vector.</summary>
    public Vector3 MultiplyScalar(double k) =>
        Set(X * k, Y * k, Z * k);

    /// <summary>Interpolates toward another vector.</summary>
    public Vector3 Lerp(Vector3 v, double t) =>
        Set(X + (v.X - X) * t, Y + (v.Y - Y) * t, Z + (v.Z - Z) * t);

    /// <summary>Reverses the vector.</summary>
    public Vector3 Negate() =>
        Set(-X, -Y, -Z);

    /// <summary>Reads consecutive components at the supplied offset.</summary>
    public Vector3 FromArray(ReadOnlySpan<double> source) => FromArray(source, 0);

    /// <summary>Reads three coordinates at the supplied offset.</summary>
    public Vector3 FromArray(ReadOnlySpan<double> source, int offset) =>
        Set(source[offset + 0], source[offset + 1], source[offset + 2]);

    /// <summary>Creates an independent copy.</summary>
    public Vector3 Clone() => new(X, Y, Z);

    /// <summary>Computes the scalar product.</summary>
    public double Dot(Vector3 v) => X * v.X + Y * v.Y + Z * v.Z;

    /// <summary>Returns the squared Euclidean length.</summary>
    public double LengthSq() => Dot(this);

    /// <summary>Returns the Euclidean length.</summary>
    public double Length() => Math.Sqrt(LengthSq());

    /// <summary>Normalizes a nonzero vector.</summary>
    public Vector3 Normalize() => Length() is > 0 and var n ? MultiplyScalar(1 / n) : this;
}
