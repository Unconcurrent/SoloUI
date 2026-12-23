namespace SoloUI.Three;

public partial class BufferGeometry
{
    /// <summary>Sets positions from a two-dimensional curve in the XY plane.</summary>
    public BufferGeometry SetFromPoints(ReadOnlySpan<Vector2> points)
    {
        var positions = new Float32BufferAttribute(new float[checked(points.Length * 3)], 3);
        for (int i = 0; i < points.Length; i++) { positions.SetXYZ(i, (float)points[i].X, (float)points[i].Y, 0); }
        return SetAttribute("position", positions);
    }

    /// <summary>Sets positions from a three-dimensional path.</summary>
    public BufferGeometry SetFromPoints(ReadOnlySpan<Vector3> points)
    {
        var positions = new Float32BufferAttribute(new float[checked(points.Length * 3)], 3);
        for (int i = 0; i < points.Length; i++) { points[i].ToArray(positions.Vertex(i)); }
        return SetAttribute("position", positions);
    }

    /// <summary>Computes area-weighted vertex normals, sharing contributions at indexed vertices.</summary>
    public void ComputeVertexNormals()
    {
        var points = GetAttribute<float>("position");
        var normals = new Float32BufferAttribute(new float[checked(points.Count * 3)], 3);
        int length = Index?.Count ?? points.Count;
        if (length % 3 != 0) { throw new InvalidOperationException("Expected complete triangles."); }
        var a = new Vector3();
        var b = new Vector3();
        var c = new Vector3();
        int Vertex(int i) => Index is { } index ? checked((int)index.GetX(i)) : i;
        for (int i = 0; i < length; i += 3)
        {
            int x = Vertex(i), y = Vertex(i + 1), z = Vertex(i + 2);
            a.FromBufferAttribute(points, x);
            b.FromBufferAttribute(points, y).Sub(a);
            c.FromBufferAttribute(points, z).Sub(a);
            b.Cross(c);
            Accumulate(x);
            Accumulate(y);
            Accumulate(z);
        }
        for (int i = 0; i < points.Count; i++) { a.FromBufferAttribute(normals, i).Normalize().ToArray(normals.Vertex(i)); }
        SetAttribute("normal", normals);

        void Accumulate(int i) => a.FromBufferAttribute(normals, i).Add(b).ToArray(normals.Vertex(i));
    }
}

/// <summary>Binary16 texture conversion for packed terrain fields.</summary>
public static class DataUtils
{
    /// <summary>Returns the finite half-float bit pattern, truncating the low mantissa as in Three.</summary>
    public static ushort ToHalfFloat(double value)
    {
        uint bits = BitConverter.SingleToUInt32Bits((float)Math.Clamp(value, -65504, 65504));
        uint sign = (bits >> 16) & 0x8000;
        int exponent = (int)((bits >> 23) & 255) - 127;
        uint fraction = bits & 0x7fffff;
        if (exponent < -24) return (ushort)sign;
        if (exponent < -14) return (ushort)(sign | ((fraction | 0x800000) >> (-exponent - 1)));
        if (exponent == 128) return (ushort)(sign | 0x7e00);
        return (ushort)(sign | ((uint)(exponent + 15) << 10) | (fraction >> 13));
    }

    /// <summary>Decodes a packed half-float.</summary>
    public static double FromHalfFloat(ushort bits) => (double)BitConverter.UInt16BitsToHalf(bits);
}
