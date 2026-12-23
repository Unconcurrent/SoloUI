namespace SoloUI.Three;

/// <summary>Unlit line color and width in logical pixels.</summary>
public class LineBasicMaterial : Material
{
    /// <summary>Gets or sets the width in logical pixels.</summary>
    public double Linewidth { get; set; } = 1;
}

/// <summary>Screen-space material for wide segment pairs.</summary>
public sealed class Line2NodeMaterial : LineBasicMaterial;

/// <summary>Connected line strip.</summary>
public sealed class Line(BufferGeometry geometry, LineBasicMaterial material)
    : Mesh<BufferGeometry, LineBasicMaterial>(geometry, material);

/// <summary>Independent wide segments with optional endpoint colors.</summary>
public sealed class LineSegments2(LineSegmentsGeometry geometry, Line2NodeMaterial material)
    : Mesh<LineSegmentsGeometry, Line2NodeMaterial>(geometry, material);

/// <summary>Interleaved line segment endpoints and linear RGB colors.</summary>
public sealed class LineSegmentsGeometry : InstancedBufferGeometry
{
    private InstancedInterleavedBuffer<float> _data = new([], 12);

    /// <summary>Replaces the segment pairs. Each record contains two XYZ positions.</summary>
    public LineSegmentsGeometry SetPositions(ReadOnlySpan<float> positions)
    {
        if (positions.Length % 6 != 0) { throw new ArgumentException("Expected endpoint pairs.", nameof(positions)); }
        InstanceCount = positions.Length / 6;
        _data = new(new float[checked(InstanceCount * 12)], 12);
        for (int i = 0; i < InstanceCount; i++)
        {
            var record = _data.Record(i);
            positions.Slice(i * 6, 6).CopyTo(record);
            record[6..].Fill(1);
        }
        SetAttribute("instanceStart", new InterleavedBufferAttribute<float>(_data, 3, 0));
        SetAttribute("instanceEnd", new InterleavedBufferAttribute<float>(_data, 3, 3));
        SetAttribute("instanceColorStart", new InterleavedBufferAttribute<float>(_data, 3, 6));
        SetAttribute("instanceColorEnd", new InterleavedBufferAttribute<float>(_data, 3, 9));
        return this;
    }

    /// <summary>Assigns two RGB triplets per segment.</summary>
    public LineSegmentsGeometry SetColors(ReadOnlySpan<float> colors)
    {
        if (colors.Length != _data.Count * 6) { throw new ArgumentException("Expected one color per endpoint.", nameof(colors)); }
        for (int i = 0; i < _data.Count; i++) { colors.Slice(i * 6, 6).CopyTo(_data.Record(i)[6..]); }
        _data.NeedsUpdate = true;
        return this;
    }
}

/// <summary>Unlit point cloud material.</summary>
public sealed class PointsMaterial : Material
{
    /// <summary>Gets or sets the point diameter.</summary>
    public double Size { get; set; } = 1;
    /// <summary>Gets or sets whether perspective distance scales the diameter.</summary>
    public bool SizeAttenuation { get; set; } = true;
}

/// <summary>Colored point cloud.</summary>
public sealed class Points(BufferGeometry geometry, PointsMaterial material) : Mesh<BufferGeometry, PointsMaterial>(geometry, material);

/// <summary>Camera-facing textured plane with a normalized anchor.</summary>
public sealed class Sprite(Material material) : Mesh<PlaneGeometry, Material>(_plane, material)
{
    private static readonly PlaneGeometry _plane = new();

    /// <summary>Gets the origin within the sprite.</summary>
    public Vector2 Center { get; } = new(.5, .5);
}
