using OpenTK.Mathematics;

namespace SoloUI.Three;

/// <summary>Mutable column-vector transformation with OpenGL element ordering.</summary>
public sealed class Matrix4
{
    // OpenTK stores row-vector transforms. Reversing the product keeps the same contiguous element order as Three.
    internal Matrix4d Value { get; set; } = Matrix4d.Identity;

    /// <summary>Sets a basis from its three column directions.</summary>
    public Matrix4 MakeBasis(Vector3 x, Vector3 y, Vector3 z) => Write(new Matrix4d(
        x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));

    /// <summary>Compares all matrix elements exactly.</summary>
    public bool Equals(Matrix4? other) => other is not null && Value == other.Value;

    /// <summary>Resets the matrix.</summary>
    public Matrix4 Identity() => Write(Matrix4d.Identity);

    /// <summary>Copies another matrix.</summary>
    public Matrix4 Copy(Matrix4 m) => Write(m.Value);

    /// <summary>Creates an independent matrix.</summary>
    public Matrix4 Clone() => new Matrix4().Copy(this);

    /// <summary>Multiplies on the right.</summary>
    public Matrix4 Multiply(Matrix4 m) => Write(m.Value * Value);

    /// <summary>Multiplies on the left.</summary>
    public Matrix4 Premultiply(Matrix4 m) => Write(Value * m.Value);

    /// <summary>Stores a product, allowing aliasing with either input.</summary>
    public Matrix4 MultiplyMatrices(Matrix4 a, Matrix4 b) => Write(b.Value * a.Value);

    /// <summary>Inverts the matrix or stores zero when singular.</summary>
    public Matrix4 Invert() => Write(Value.Determinant == 0 ? Matrix4d.Zero : Matrix4d.Invert(Value));

    /// <summary>Combines scaling, rotation and translation.</summary>
    public Matrix4 Compose(Vector3 position, Quaternion rotation, Vector3 scale)
    {
        var q = rotation.Value;
        double x = q.X + q.X, y = q.Y + q.Y, z = q.Z + q.Z;
        double xx = q.X * x, xy = q.X * y, xz = q.X * z, yy = q.Y * y, yz = q.Y * z, zz = q.Z * z;
        double wx = q.W * x, wy = q.W * y, wz = q.W * z;
        return Write(new Matrix4d(
            (1 - yy - zz) * scale.X, (xy + wz) * scale.X, (xz - wy) * scale.X, 0,
            (xy - wz) * scale.Y, (1 - xx - zz) * scale.Y, (yz + wx) * scale.Y, 0,
            (xz + wy) * scale.Z, (yz - wx) * scale.Z, (1 - xx - yy) * scale.Z, 0,
            position.X, position.Y, position.Z, 1));
    }

    /// <summary>Writes the sixteen elements in OpenGL order.</summary>
    public void ToArray(Span<float> target)
    {
        var m = Value;
        WriteColumn(m.Row0, target);
        WriteColumn(m.Row1, target[4..]);
        WriteColumn(m.Row2, target[8..]);
        WriteColumn(m.Row3, target[12..]);
    }

    private static void WriteColumn(Vector4d row, Span<float> target)
    {
        target[0] = (float)row.X;
        target[1] = (float)row.Y;
        target[2] = (float)row.Z;
        target[3] = (float)row.W;
    }

    internal Matrix4 Write(Matrix4d m)
    {
        Value = m;
        return this;
    }

    /// <summary>Sets a rotation without translation.</summary>
    public Matrix4 MakeRotationFromQuaternion(Quaternion q) => Write(Matrix4d.CreateFromQuaternion(q.Value));

    /// <summary>Writes an orthogonal basis with Z pointing from the target to the eye.</summary>
    public Matrix4 LookAt(Vector3 eye, Vector3 target, Vector3 up)
    {
        var z = eye.Value - target.Value;
        if (z.LengthSquared == 0) { z = Vector3d.UnitZ; }
        z.Normalize();
        var x = Vector3d.Cross(up.Value, z);
        if (x.LengthSquared < 1e-24)
        {
            if (Math.Abs(up.Z) == 1) { z.X += .0001; }
            else { z.Z += .0001; }
            z.Normalize();
            x = Vector3d.Cross(up.Value, z);
        }
        x.Normalize();
        var m = Value;
        m.Row0.Xyz = x;
        m.Row1.Xyz = Vector3d.Cross(z, x);
        m.Row2.Xyz = z;
        return Write(m);
    }
}
