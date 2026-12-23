using OpenTK.Mathematics;

namespace SoloUI.Three;

/// <summary>Mutable rotation in XYZW order.</summary>
public sealed class Quaternion(double x = 0, double y = 0, double z = 0, double w = 1)
{
    internal Action? Changed { get; set; }
    internal Quaterniond Value { get; private set; } = new(x, y, z, w);

    /// <summary>Gets or sets the first imaginary component.</summary>
    public double X { get => Value.X; set => Set(value, Y, Z, W); }
    /// <summary>Gets or sets the second imaginary component.</summary>
    public double Y { get => Value.Y; set => Set(X, value, Z, W); }
    /// <summary>Gets or sets the third imaginary component.</summary>
    public double Z { get => Value.Z; set => Set(X, Y, value, W); }
    /// <summary>Gets or sets the real component.</summary>
    public double W { get => Value.W; set => Set(X, Y, Z, value); }

    internal Quaternion Write(Quaterniond q, bool notify = true)
    {
        Value = q;
        if (notify) { Changed?.Invoke(); }
        return this;
    }

    /// <summary>Assigns all four components.</summary>
    public Quaternion Set(double x, double y, double z, double w) => Write(new(x, y, z, w));

    /// <summary>Copies a rotation into this instance.</summary>
    public Quaternion Copy(Quaternion q) => Write(q.Value);

    /// <summary>Returns an independent rotation.</summary>
    public Quaternion Clone() => new(X, Y, Z, W);

    /// <summary>Resets the rotation.</summary>
    public Quaternion Identity() => Write(Quaterniond.Identity);

    /// <summary>Stores the inverse of a unit quaternion.</summary>
    public Quaternion Invert() => Set(-X, -Y, -Z, W);

    /// <summary>Normalizes a rotation, returning identity for zero length.</summary>
    public Quaternion Normalize() => Value.LengthSquared == 0 ? Identity() : Write(Value.Normalized());

    /// <summary>Postmultiplies by another rotation.</summary>
    public Quaternion Multiply(Quaternion q) => Write(Value * q.Value);

    /// <summary>Premultiplies by another rotation.</summary>
    public Quaternion Premultiply(Quaternion q) => Write(q.Value * Value);

    /// <summary>Interpolates along the shorter arc.</summary>
    public Quaternion Slerp(Quaternion q, double t) => Write(Quaterniond.Slerp(Value, q.Value, t));

    /// <summary>Converts intrinsic Euler angles to a rotation.</summary>
    public Quaternion SetFromEuler(Euler e) => Write(e.ToQuaternion());

    /// <summary>Reads a pure rotation matrix.</summary>
    public Quaternion SetFromRotationMatrix(Matrix4 m) => Write(m.Value.ExtractRotation(false));

    /// <summary>Rotates by radians around a normalized axis.</summary>
    public Quaternion SetFromAxisAngle(Vector3 axis, double radians) => Write(Quaterniond.FromAxisAngle(axis.Value, radians));

    /// <summary>Aligns two normalized directions, including opposite vectors.</summary>
    public Quaternion SetFromUnitVectors(Vector3 a, Vector3 b)
    {
        double r = a.Dot(b) + 1;
        var v = r < 1e-15
            ? Math.Abs(a.X) > Math.Abs(a.Z) ? new Vector3d(-a.Y, a.X, 0) : new Vector3d(0, -a.Z, a.Y)
            : Vector3d.Cross(a.Value, b.Value);
        return Write(new Quaterniond(v, r < 1e-15 ? 0 : r).Normalized());
    }

    /// <summary>Returns the angle of the shortest rotation between unit quaternions.</summary>
    public double AngleTo(Quaternion other) =>
        2 * Math.Acos(Math.Min(1, Math.Abs(X * other.X + Y * other.Y + Z * other.Z + W * other.W)));

    /// <summary>Advances toward the target without overshooting it.</summary>
    public Quaternion RotateTowards(Quaternion other, double step)
    {
        double angle = AngleTo(other);
        return angle == 0 ? this : Slerp(other, Math.Min(1, step / angle));
    }

    /// <summary>Interpolates between two unit quaternions.</summary>
    public Quaternion SlerpQuaternions(Quaternion a, Quaternion b, double t) =>
        ReferenceEquals(this, b) ? Slerp(a, 1 - t) : Copy(a).Slerp(b, t);

    /// <summary>Returns the components in XYZW order.</summary>
    public double[] ToArray() => [X, Y, Z, W];
}
