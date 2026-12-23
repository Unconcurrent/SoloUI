namespace SoloUI.Three;

public sealed partial class Vector3
{
    /// <summary>Compares the three components exactly.</summary>
    public bool Equals(Vector3? other) => other is not null && X == other.X && Y == other.Y && Z == other.Z;

    /// <summary>Reads three consecutive single-precision coordinates.</summary>
    public Vector3 FromArray(ReadOnlySpan<float> source) => FromArray(source, 0);

    /// <summary>Reads three single-precision components from a given offset.</summary>
    public Vector3 FromArray(ReadOnlySpan<float> source, int offset) => Set(source[offset], source[offset + 1], source[offset + 2]);

    /// <summary>Rotates around a unit axis by an angle in radians.</summary>
    public Vector3 ApplyAxisAngle(Vector3 axis, double angle)
    {
        var (s, c) = Math.SinCos(angle);
        double a = axis.X, b = axis.Y, d = axis.Z, k = Dot(axis) * (1 - c);
        return Set(X * c + (b * Z - d * Y) * s + a * k,
            Y * c + (d * X - a * Z) * s + b * k, Z * c + (a * Y - b * X) * s + d * k);
    }

    /// <summary>Sets a vector with polar angle from positive Y and azimuth from positive Z.</summary>
    public Vector3 SetFromSphericalCoords(double radius, double phi, double theta)
    {
        double r = radius * Math.Sin(phi);
        return Set(r * Math.Sin(theta), radius * Math.Cos(phi), r * Math.Cos(theta));
    }

    /// <summary>Removes the component parallel to the plane normal.</summary>
    public Vector3 ProjectOnPlane(Vector3 normal)
    {
        double d = normal.LengthSq();
        return d == 0 ? this : AddScaledVector(normal, -Dot(normal) / d);
    }

    /// <summary>Scales a nonzero vector to the requested length.</summary>
    public Vector3 SetLength(double length) => Normalize().MultiplyScalar(length);

    /// <summary>Divides the components by a scalar.</summary>
    public Vector3 DivideScalar(double value) => MultiplyScalar(1 / value);

    /// <summary>Divides each component by the corresponding divisor.</summary>
    public Vector3 Divide(Vector3 v) => Set(X / v.X, Y / v.Y, Z / v.Z);

    /// <summary>Returns the components in XYZ order.</summary>
    public double[] ToArray() => [X, Y, Z];

    /// <summary>Stores three components in a packed vertex stream.</summary>
    public void ToArray(Span<float> target, int offset = 0)
    {
        target[offset] = (float)X;
        target[offset + 1] = (float)Y;
        target[offset + 2] = (float)Z;
    }
}
