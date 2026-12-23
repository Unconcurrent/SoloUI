using OpenTK.Mathematics;

namespace SoloUI.Three;

/// <summary>Mutable column-vector transformation with OpenGL element ordering.</summary>
public sealed class Matrix4
{
    // OpenTK stores row-vector transforms. Reversing the product keeps the same contiguous element order as Three.
    internal Matrix4d Value { get; set; } = Matrix4d.Identity;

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
    public Matrix4 Compose(Vector3 position, Quaternion rotation, Vector3 scale) =>
        Write(Matrix4d.CreateScale(scale.Value) * Matrix4d.CreateFromQuaternion(rotation.Value)
            * Matrix4d.CreateTranslation(position.Value));

    /// <summary>Writes the sixteen elements in OpenGL order.</summary>
    public void ToArray(Span<float> target)
    {
        for (int i = 0; i < 16; i++) { target[i] = (float)Value[i / 4, i % 4]; }
    }

    internal Matrix4 Write(Matrix4d m)
    {
        Value = m;
        return this;
    }
}
