using OpenTK.Mathematics;

namespace SoloUI.Three;

public sealed partial class Vector3
{
    internal Vector3d Value => new(X, Y, Z);

    /// <summary>Stores the difference of two vectors.</summary>
    public Vector3 SubVectors(Vector3 a, Vector3 b) => Set(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    /// <summary>Stores the sum of two vectors.</summary>
    public Vector3 AddVectors(Vector3 a, Vector3 b) => Set(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    /// <summary>Interpolates between two vectors, including when the receiver is an endpoint.</summary>
    public Vector3 LerpVectors(Vector3 a, Vector3 b, double t) =>
        Set(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);

    /// <summary>Computes the distance to a point.</summary>
    public double DistanceTo(Vector3 v) => (Value - v.Value).Length;

    /// <summary>Computes the squared distance to a point.</summary>
    public double DistanceToSquared(Vector3 v) => (Value - v.Value).LengthSquared;

    /// <summary>Stores the cross product, allowing either input to be this vector.</summary>
    public Vector3 CrossVectors(Vector3 a, Vector3 b) =>
        Set(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    /// <summary>Crosses this vector with another.</summary>
    public Vector3 Cross(Vector3 v) => CrossVectors(this, v);

    /// <summary>Applies a rotation.</summary>
    public Vector3 ApplyQuaternion(Quaternion rotation)
    {
        var q = rotation.Value;
        var v = Value;
        var t = 2 * Vector3d.Cross(q.Xyz, v);
        v += q.W * t + Vector3d.Cross(q.Xyz, t);
        return Set(v.X, v.Y, v.Z);
    }

    /// <summary>Applies an Euler rotation.</summary>
    public Vector3 ApplyEuler(Euler rotation) => ApplyQuaternion(new Quaternion().SetFromEuler(rotation));

    /// <summary>Transforms a position and performs perspective division.</summary>
    public Vector3 ApplyMatrix4(Matrix4 m)
    {
        var p = new Vector4d(Value, 1) * m.Value;
        return Set(p.X / p.W, p.Y / p.W, p.Z / p.W);
    }

    /// <summary>Extracts the translation component.</summary>
    public Vector3 SetFromMatrixPosition(Matrix4 m) => Set(m.Value.M41, m.Value.M42, m.Value.M43);

    /// <summary>Converts world space to normalized device coordinates.</summary>
    public Vector3 Project(Camera camera) => ApplyMatrix4(camera.MatrixWorldInverse).ApplyMatrix4(camera.ProjectionMatrix);

    /// <summary>Converts normalized device coordinates to world space.</summary>
    public Vector3 Unproject(Camera camera) => ApplyMatrix4(camera.ProjectionMatrixInverse).ApplyMatrix4(camera.MatrixWorld);

    /// <summary>Applies a linear transform.</summary>
    public Vector3 ApplyMatrix3(Matrix3 matrix)
    {
        var v = Value * matrix.Value;
        return Set(v.X, v.Y, v.Z);
    }

    /// <summary>Reads a packed float vertex.</summary>
    public Vector3 FromBufferAttribute(BufferAttribute<float> attribute, int index)
    {
        var vertex = attribute.Vertex(index);
        return Set(vertex[0], vertex[1], vertex[2]);
    }
}
