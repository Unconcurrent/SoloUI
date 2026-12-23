namespace SoloUI.Three;

/// <summary>Material state shared by one or more meshes.</summary>
public class Material
{
    /// <summary>Gets or sets the surface color.</summary>
    public Color Color { get; set; } = new();
    /// <summary>Gets or sets application-owned material metadata.</summary>
    public object? UserData { get; set; }

    /// <summary>Gets or sets the sampled surface texture.</summary>
    public Texture? Map { get; set; }
    /// <summary>Gets or sets whether to multiply by per-vertex color.</summary>
    public bool VertexColors { get; set; }
    /// <summary>Gets or sets the fragment alpha cutoff.</summary>
    public double AlphaTest { get; set; }
    /// <summary>Gets or sets whether tone mapping applies to the draw.</summary>
    public bool ToneMapped { get; set; } = true;
    /// <summary>Gets or sets whether the material participates in rendering.</summary>
    public bool Visible { get; set; } = true;
    /// <summary>Gets or sets the alpha multiplier.</summary>
    public double Opacity { get; set; } = 1;
    /// <summary>Gets or sets whether blending is enabled.</summary>
    public bool Transparent { get; set; }
    /// <summary>Gets or sets the participating faces.</summary>
    public Side Side { get; set; }
    /// <summary>Gets or sets the blending rule.</summary>
    public Blending Blending { get; set; } = Blending.Normal;
    /// <summary>Gets or sets the custom source blend factor.</summary>
    public OpenTK.Graphics.OpenGL4.BlendingFactor BlendSrc { get; set; } = OpenTK.Graphics.OpenGL4.BlendingFactor.One;
    /// <summary>Gets or sets the custom destination blend factor.</summary>
    public OpenTK.Graphics.OpenGL4.BlendingFactor BlendDst { get; set; } = OpenTK.Graphics.OpenGL4.BlendingFactor.OneMinusSrcAlpha;
    /// <summary>Gets or sets whether the depth test is enabled.</summary>
    public bool DepthTest { get; set; } = true;
    /// <summary>Gets or sets whether to update the depth buffer.</summary>
    public bool DepthWrite { get; set; } = true;
}

/// <summary>An unlit surface.</summary>
public class MeshBasicMaterial : Material;

/// <summary>Metallic and roughness lighting parameters.</summary>
public class MeshStandardMaterial : Material
{
    /// <summary>Gets or sets whether to derive normals from triangle faces.</summary>
    public bool FlatShading { get; set; }
    /// <summary>Gets or sets a tangent-space normal map.</summary>
    public Texture? NormalMap { get; set; }
    /// <summary>Gets or sets a cube environment for reflections.</summary>
    public CubeTexture? EnvMap { get; set; }
    /// <summary>Gets or sets the scale of emitted light.</summary>
    public double EmissiveIntensity { get; set; } = 1;
    /// <summary>Gets or sets the metallic fraction.</summary>
    public double Metalness { get; set; }
    /// <summary>Gets or sets the microsurface roughness.</summary>
    public double Roughness { get; set; } = 1;
    /// <summary>Gets or sets the emitted linear color.</summary>
    public Color Emissive { get; set; } = new(0);
}

/// <summary>Common read access during scene traversal.</summary>
public interface IMesh
{
    /// <summary>Gets whether shadow passes draw this mesh.</summary>
    bool CastShadow { get; }
    /// <summary>Gets whether the mesh samples shadow depth.</summary>
    bool ReceiveShadow { get; }
    /// <summary>Gets the vertex data.</summary>
    BufferGeometry Geometry { get; }
    /// <summary>Gets the surface binding.</summary>
    Material Material { get; }
}

/// <summary>A scene node with replaceable, strongly typed geometry and material.</summary>
public class Mesh<TGeometry, TMaterial>(TGeometry geometry, TMaterial material) : Object3D, IMesh
    where TGeometry : BufferGeometry where TMaterial : Material
{
    /// <summary>Gets or sets whether the mesh participates in shadow depth passes.</summary>
    public bool CastShadow { get; set; }

    /// <summary>Gets or sets whether this mesh samples the active shadow map.</summary>
    public bool ReceiveShadow { get; set; }

    /// <summary>Gets or sets shared vertex data.</summary>
    public TGeometry Geometry { get; set; } = geometry;
    /// <summary>Gets or sets the shared material.</summary>
    public TMaterial Material { get; set; } = material;
    BufferGeometry IMesh.Geometry => Geometry;
    Material IMesh.Material => Material;
}

/// <summary>A mesh with interchangeable geometry and material types.</summary>
public class Mesh(BufferGeometry geometry, Material material) : Mesh<BufferGeometry, Material>(geometry, material);

internal interface IInstances
{
    int Count { get; }
    InstancedBufferAttribute<float> InstanceMatrix { get; }
    InstancedBufferAttribute<float>? InstanceColor { get; }
    OpenTK.Mathematics.Matrix4d Transform(int index);
}

/// <summary>Shared geometry with independent matrices and optional colors per instance.</summary>
public class InstancedMesh<TGeometry, TMaterial> : Mesh<TGeometry, TMaterial>, IInstances
    where TGeometry : BufferGeometry where TMaterial : Material
{
    /// <summary>Allocates identity transforms for the requested capacity.</summary>
    public InstancedMesh(TGeometry geometry, TMaterial material, int count) : base(geometry, material)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        InstanceMatrix = new(new float[checked(count * 16)], 16);
        Count = count;
        var identity = new Matrix4();
        for (int i = 0; i < count; i++) { SetMatrixAt(i, identity); }
    }

    /// <summary>Gets or sets the visible prefix of the instance data.</summary>
    public int Count
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, InstanceMatrix.Count);
            field = value;
        }
    }

    /// <summary>Gets the bounds of the active prefix in local coordinates.</summary>
    public Sphere? BoundingSphere { get; private set; }

    /// <summary>Combines the transformed bounds of all active instances.</summary>
    public void ComputeBoundingSphere()
    {
        if (Geometry.BoundingSphere is null) Geometry.ComputeBoundingSphere();
        var source = Geometry.BoundingSphere ?? throw new InvalidOperationException("Geometry has no bounds.");
        var result = BoundingSphere ??= new Sphere();
        result.Center.SetScalar(0);
        result.Radius = -1;
        var at = new Vector3();
        var m = new Matrix4();
        for (int i = 0; i < Count; i++)
        {
            GetMatrixAt(i, m);
            var v = m.Value;
            double radius = source.Radius * Math.Max(v.Row0.Xyz.Length, Math.Max(v.Row1.Xyz.Length, v.Row2.Xyz.Length));
            at.Copy(source.Center).ApplyMatrix4(m);
            double distance = at.DistanceTo(result.Center);
            if (result.Radius < 0 || distance + result.Radius <= radius) { result.Set(at, radius); continue; }
            if (distance + radius <= result.Radius) continue;
            double expanded = (distance + radius + result.Radius) * .5;
            result.Center.Lerp(at, (expanded - result.Radius) / distance);
            result.Radius = expanded;
        }
    }

    /// <summary>Copies one instance matrix into a caller-owned destination.</summary>
    public void GetMatrixAt(int index, Matrix4 target) => target.Write(((IInstances)this).Transform(index));

    /// <summary>Copies one linear instance color.</summary>
    public void GetColorAt(int index, Color target)
    {
        if (InstanceColor is not { } colors) { target.SetRGB(1, 1, 1); return; }
        var rgb = colors.Vertex(index);
        target.SetRGB(rgb[0], rgb[1], rgb[2]);
    }

    /// <summary>Gets the packed transforms.</summary>
    public InstancedBufferAttribute<float> InstanceMatrix { get; }
    /// <summary>Gets optional instance colors in linear space.</summary>
    public InstancedBufferAttribute<float>? InstanceColor { get; private set; }

    OpenTK.Mathematics.Matrix4d IInstances.Transform(int index)
    {
        var m = InstanceMatrix.Vertex(index);
        return new(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7],
            m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
    }

    /// <summary>Copies a transform to the requested slot.</summary>
    public void SetMatrixAt(int index, Matrix4 matrix) => matrix.ToArray(InstanceMatrix.Vertex(index));

    /// <summary>Writes a translated and scaled attachment using its parent's packed column-major transform.</summary>
    public void SetMatrixAt(int index, ReadOnlySpan<float> parent, System.Numerics.Vector3 offset, System.Numerics.Vector3 scale)
    {
        var x = new System.Numerics.Vector4(parent);
        var y = new System.Numerics.Vector4(parent[4..]);
        var z = new System.Numerics.Vector4(parent[8..]);
        var origin = new System.Numerics.Vector4(parent[12..]);
        var matrix = InstanceMatrix.Vertex(index);
        (x * scale.X).CopyTo(matrix);
        (y * scale.Y).CopyTo(matrix[4..]);
        (z * scale.Z).CopyTo(matrix[8..]);
        (origin + x * offset.X + y * offset.Y + z * offset.Z).CopyTo(matrix[12..]);
    }

    /// <summary>Copies a linear color to the requested slot.</summary>
    public void SetColorAt(int index, Color color)
    {
        if (InstanceColor is null)
        {
            InstanceColor = new(new float[checked(InstanceMatrix.Count * 3)], 3);
            InstanceColor.Array.AsSpan().Fill(1);
        }
        var rgb = InstanceColor.Vertex(index);
        rgb[0] = (float)color.R;
        rgb[1] = (float)color.G;
        rgb[2] = (float)color.B;
    }
}
