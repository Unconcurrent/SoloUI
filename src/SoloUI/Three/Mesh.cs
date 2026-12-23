namespace SoloUI.Three;

/// <summary>Material state shared by one or more meshes.</summary>
public class Material
{
    /// <summary>Gets or sets the surface color.</summary>
    public Color Color { get; set; } = new();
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
    /// <summary>Gets the vertex data.</summary>
    BufferGeometry Geometry { get; }
    /// <summary>Gets the surface binding.</summary>
    Material Material { get; }
}

/// <summary>A scene node with replaceable, strongly typed geometry and material.</summary>
public class Mesh<TGeometry, TMaterial>(TGeometry geometry, TMaterial material) : Object3D, IMesh
    where TGeometry : BufferGeometry where TMaterial : Material
{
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
