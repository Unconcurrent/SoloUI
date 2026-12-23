namespace SoloUI.Three;

public partial class BufferGeometry
{
    /// <summary>Gets the local bounds computed by ComputeBoundingSphere.</summary>
    public Sphere? BoundingSphere { get; private set; }

    /// <summary>Gets the first index or non-indexed vertex to draw.</summary>
    public int DrawStart { get; private set; }

    /// <summary>Gets the maximum number of elements to draw.</summary>
    public int DrawCount { get; private set; } = int.MaxValue;

    /// <summary>Selects a range without changing the vertex streams.</summary>
    public void SetDrawRange(int start, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        (DrawStart, DrawCount) = (start, count);
    }

    /// <summary>Computes the enclosing sphere centered on the position bounds.</summary>
    public void ComputeBoundingSphere()
    {
        var positions = GetAttribute<float>("position");
        var low = new Vector3().SetScalar(double.PositiveInfinity);
        var high = new Vector3().SetScalar(double.NegativeInfinity);
        var point = new Vector3();
        for (int i = 0; i < positions.Count; i++)
        {
            point.FromBufferAttribute(positions, i);
            low.Set(Math.Min(low.X, point.X), Math.Min(low.Y, point.Y), Math.Min(low.Z, point.Z));
            high.Set(Math.Max(high.X, point.X), Math.Max(high.Y, point.Y), Math.Max(high.Z, point.Z));
        }
        var sphere = BoundingSphere ??= new Sphere();
        if (positions.Count == 0) { sphere.Center.SetScalar(0); }
        else { sphere.Center.AddVectors(low, high).MultiplyScalar(.5); }
        double radius = 0;
        for (int i = 0; i < positions.Count; i++)
        {
            radius = Math.Max(radius, point.FromBufferAttribute(positions, i).DistanceToSquared(sphere.Center));
        }
        sphere.Radius = Math.Sqrt(radius);
    }

    /// <summary>Translates the position stream in place.</summary>
    public BufferGeometry Translate(double x, double y, double z) => Transform(null, new Vector3(x, y, z));

    /// <summary>Rotates positions and normals around the X axis.</summary>
    public BufferGeometry RotateX(double radians) => Transform(new Quaternion().SetFromAxisAngle(new(1, 0, 0), radians), null);

    /// <summary>Rotates positions and normals around the Y axis.</summary>
    public BufferGeometry RotateY(double radians) => Transform(new Quaternion().SetFromAxisAngle(new(0, 1, 0), radians), null);

    /// <summary>Rotates positions and normals around the Z axis.</summary>
    public BufferGeometry RotateZ(double radians) => Transform(new Quaternion().SetFromAxisAngle(new(0, 0, 1), radians), null);

    private BufferGeometry Transform(Quaternion? q, Vector3? offset)
    {
        Apply(GetAttribute<float>("position"));
        if (q is not null && _attributes.TryGetValue("normal", out var n) && n is BufferAttribute<float> normals) { Apply(normals); }
        if (BoundingSphere is not null) { ComputeBoundingSphere(); }
        return this;

        void Apply(BufferAttribute<float> attribute)
        {
            var v = new Vector3();
            for (int i = 0; i < attribute.Count; i++)
            {
                v.FromBufferAttribute(attribute, i);
                if (q is not null) { v.ApplyQuaternion(q); }
                if (offset is not null) { v.Add(offset); }
                var p = attribute.Vertex(i);
                (p[0], p[1], p[2]) = ((float)v.X, (float)v.Y, (float)v.Z);
            }
            attribute.NeedsUpdate = true;
        }
    }

    internal sealed class Builder
    {
        private readonly List<float> _positions = [], _normals = [], _uv = [];
        private readonly List<uint> _index = [];
        internal int Count => _positions.Count / 3;

        internal void Vertex(double x, double y, double z, double nx, double ny, double nz, double u, double v)
        {
            _positions.Add((float)x);
            _positions.Add((float)y);
            _positions.Add((float)z);
            _normals.Add((float)nx);
            _normals.Add((float)ny);
            _normals.Add((float)nz);
            _uv.Add((float)u);
            _uv.Add((float)v);
        }

        internal void Face(int a, int b, int c)
        {
            _index.Add((uint)a);
            _index.Add((uint)b);
            _index.Add((uint)c);
        }

        internal void Complete(BufferGeometry target)
        {
            target.SetAttribute("position", new Float32BufferAttribute(_positions.ToArray(), 3));
            target.SetAttribute("normal", new Float32BufferAttribute(_normals.ToArray(), 3));
            target.SetAttribute("uv", new Float32BufferAttribute(_uv.ToArray(), 2));
            if (_index.Count > 0) { target.SetIndex(new BufferAttribute<uint>(_index.ToArray(), 1)); }
        }
    }
}
