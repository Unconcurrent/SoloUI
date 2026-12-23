using System.Numerics.Tensors;

namespace SoloUI.Three;

/// <summary>A named vertex stream shared by one or more geometries.</summary>
public abstract class BufferAttribute
{
    /// <summary>Defines the vertex count, width and integer interpretation of a stream.</summary>
    protected BufferAttribute(int count, int itemSize, bool normalized)
    {
        Count = count;
        ItemSize = itemSize;
        Normalized = normalized;
    }

    private readonly List<(int Start, int Count)> _ranges = [];

    /// <summary>Gets modified component ranges to upload on the next version change.</summary>
    public IReadOnlyList<(int Start, int Count)> UpdateRanges => _ranges;

    /// <summary>Schedules a range of components for the next upload.</summary>
    public void AddUpdateRange(int start, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start, checked(Count * ItemSize) - count);
        if (count > 0) _ranges.Add((start, count));
    }

    /// <summary>Returns to full-stream updates.</summary>
    public void ClearUpdateRanges() => _ranges.Clear();

    /// <summary>Gets the GPU upload usage.</summary>
    public OpenTK.Graphics.OpenGL4.BufferUsageHint Usage { get; private set; } = OpenTK.Graphics.OpenGL4.BufferUsageHint.StaticDraw;

    /// <summary>Selects an upload usage before the next draw.</summary>
    public BufferAttribute SetUsage(OpenTK.Graphics.OpenGL4.BufferUsageHint usage)
    {
        Usage = usage;
        NeedsUpdate = true;
        return this;
    }

    /// <summary>Gets the number of vertices in the stream.</summary>
    public int Count { get; }
    /// <summary>Gets the number of components per vertex.</summary>
    public int ItemSize { get; }
    /// <summary>Gets whether integer storage is normalized on the GPU.</summary>
    public bool Normalized { get; }
    /// <summary>Gets the revision observed by the upload cache.</summary>
    public int Version { get; private set; }
    /// <summary>Marks an in-place edit for the next upload.</summary>
    public bool NeedsUpdate { set { if (value) { Version++; } } }
}

/// <summary>Contiguous typed storage. The caller and attribute share the supplied array.</summary>
public class BufferAttribute<T> : BufferAttribute where T : unmanaged
{
    /// <summary>Wraps complete vertices without copying.</summary>
    public BufferAttribute(T[] array, int itemSize, bool normalized = false)
        : base(VertexCount(array, itemSize), itemSize, normalized) => Array = array;

    private static int VertexCount(T[] array, int size)
    {
        ArgumentNullException.ThrowIfNull(array);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        if (array.Length % size != 0) { throw new ArgumentException("Incomplete vertex.", nameof(array)); }
        return array.Length / size;
    }

    /// <summary>Gets the backing storage.</summary>
    public T[] Array { get; }

    /// <summary>Gets a writable span over one vertex.</summary>
    public Span<T> Vertex(int index) => Array.AsSpan(checked(index * ItemSize), ItemSize);

    /// <summary>Reads the first component.</summary>
    public T GetX(int index) => Vertex(index)[0];

    /// <summary>Reads the second component.</summary>
    public T GetY(int index) => Vertex(index)[1];

    /// <summary>Assigns a pair of components.</summary>
    public BufferAttribute<T> SetXY(int index, T x, T y)
    {
        var vertex = Vertex(index);
        (vertex[0], vertex[1]) = (x, y);
        return this;
    }

    /// <summary>Reads the third component.</summary>
    public T GetZ(int index) => Vertex(index)[2];

    /// <summary>Updates a three-component vertex.</summary>
    public BufferAttribute<T> SetXYZ(int index, T x, T y, T z)
    {
        var vertex = Vertex(index);
        (vertex[0], vertex[1], vertex[2]) = (x, y, z);
        return this;
    }

    /// <summary>Updates a four-component vertex.</summary>
    public BufferAttribute<T> SetXYZW(int index, T x, T y, T z, T w)
    {
        var vertex = Vertex(index);
        (vertex[0], vertex[1], vertex[2], vertex[3]) = (x, y, z, w);
        return this;
    }

    /// <summary>Writes the first component.</summary>
    public BufferAttribute<T> SetX(int index, T value)
    {
        Vertex(index)[0] = value;
        return this;
    }
}

/// <summary>Floating-point vertex data.</summary>
public sealed class Float32BufferAttribute(float[] array, int itemSize) : BufferAttribute<float>(array, itemSize)
{
    /// <summary>Scales all components and requests an upload.</summary>
    public void Scale(float factor)
    {
        TensorPrimitives.Multiply(Array, factor, Array);
        NeedsUpdate = true;
    }
}

/// <summary>One or more values per instance instead of per vertex.</summary>
public sealed class InstancedBufferAttribute<T>(T[] array, int itemSize, bool normalized = false)
    : BufferAttribute<T>(array, itemSize, normalized) where T : unmanaged;

/// <summary>Named streams and optional indices. Geometry objects can share the same streams.</summary>
public partial class BufferGeometry
{
    internal int Revision { get; private set; }
    private readonly Dictionary<string, BufferAttribute> _attributes = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the model name.</summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>Gets or sets application metadata without interpreting its fields.</summary>
    public object? UserData { get; set; }
    /// <summary>Gets the vertex streams.</summary>
    public IReadOnlyDictionary<string, BufferAttribute> Attributes => _attributes;
    /// <summary>Gets the element indices, when present.</summary>
    public BufferAttribute<uint>? Index { get; private set; }

    /// <summary>Copies scalar indices into an owned stream.</summary>
    public BufferGeometry SetIndex(ReadOnlySpan<uint> indices) => SetIndex(new BufferAttribute<uint>(indices.ToArray(), 1));

    /// <summary>Returns whether a named attribute exists.</summary>
    public bool HasAttribute(string name) => _attributes.ContainsKey(name);

    /// <summary>Detaches a vertex stream while preserving shared storage.</summary>
    public BufferGeometry DeleteAttribute(string name)
    {
        if (_attributes.Remove(name))
        {
            if (name == "position") BoundingSphere = null;
            Revision++;
        }
        return this;
    }

    /// <summary>Sets the element stream.</summary>
    public BufferGeometry SetIndex(BufferAttribute<uint>? index)
    {
        if (index is { ItemSize: not 1 }) { throw new ArgumentException("Expected scalar indices.", nameof(index)); }
        Index = index;
        Revision++;
        return this;
    }

    /// <summary>Attaches a named stream.</summary>
    public BufferGeometry SetAttribute(string name, BufferAttribute attribute)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        _attributes[name] = attribute;
        if (name == "position") { BoundingSphere = null; }
        Revision++;
        return this;
    }

    /// <summary>Creates a separate geometry whose attribute and index streams are shared.</summary>
    public BufferGeometry ShareStreams()
    {
        var result = new BufferGeometry { Name = Name, UserData = UserData };
        result.SetIndex(Index);
        foreach (var (name, attribute) in _attributes) { result.SetAttribute(name, attribute); }
        result.SetDrawRange(DrawStart, DrawCount);
        return result;
    }

    /// <summary>Gets the named vertex stream.</summary>
    public BufferAttribute GetAttribute(string name) => _attributes[name];

    /// <summary>Reads a stream with a known storage type.</summary>
    public BufferAttribute<T> GetAttribute<T>(string name) where T : unmanaged =>
        _attributes[name] as BufferAttribute<T> ?? throw new InvalidOperationException($"Unexpected element type for {name}.");
}
