using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>Packed instance records shared by multiple vertex inputs.</summary>
public sealed class InstancedInterleavedBuffer<T> where T : unmanaged
{
    /// <summary>Wraps a complete set of records with stride measured in elements.</summary>
    public InstancedInterleavedBuffer(T[] data, int stride)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stride);
        if (data.Length % stride != 0) { throw new ArgumentException("Incomplete records.", nameof(data)); }
        Array = data;
        Stride = stride;
    }

    /// <summary>Gets the shared storage.</summary>
    public T[] Array { get; }
    /// <summary>Gets the number of elements per record.</summary>
    public int Stride { get; }
    /// <summary>Gets the total capacity.</summary>
    public int Count => Array.Length / Stride;
    /// <summary>Gets the revision observed by the GPU batch.</summary>
    public int Version { get; private set; }
    /// <summary>Marks a completed set of edits for upload.</summary>
    public bool NeedsUpdate { set { if (value) { Version++; } } }
    /// <summary>Gets a writable record.</summary>
    public Span<T> Record(int index) => Array.AsSpan(checked(index * Stride), Stride);
}

/// <summary>A typed slice of each interleaved instance record.</summary>
public sealed class InterleavedBufferAttribute<T> : BufferAttribute where T : unmanaged
{
    /// <summary>Defines the width and element offset within each record.</summary>
    public InterleavedBufferAttribute(InstancedInterleavedBuffer<T> data, int itemSize, int offset, bool normalized = false)
        : base(data.Count, itemSize, normalized)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(itemSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(itemSize, data.Stride - offset);
        Data = data;
        Offset = offset;
    }

    /// <summary>Gets the interleaved storage.</summary>
    public InstancedInterleavedBuffer<T> Data { get; }
    /// <summary>Gets the element offset in the record.</summary>
    public int Offset { get; }
    /// <summary>Gets the components of one instance.</summary>
    public Span<T> Vertex(int index) => Data.Record(index).Slice(Offset, ItemSize);
}

/// <summary>Geometry with a selectable number of instances.</summary>
public class InstancedBufferGeometry : BufferGeometry
{
    /// <summary>Gets or sets the number of active instances.</summary>
    public int InstanceCount
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    }
}

/// <summary>Streams interleaved float records as instanced triangle strips generated from gl_VertexID.</summary>
public sealed class InstanceBatch : IDisposable
{
    private readonly InstancedInterleavedBuffer<float> _data;
    private readonly InstancedBufferGeometry _geometry;
    private readonly int _vao;
    private readonly int _buffer;
    private int _version = -1, _uploaded;
    private bool _disposed;

    /// <summary>Binds consecutive shader locations in the supplied name order.</summary>
    public InstanceBatch(InstancedBufferGeometry geometry, params ReadOnlySpan<string> names)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        if (names.IsEmpty) { throw new ArgumentException("Expected at least one instance attribute.", nameof(names)); }
        _geometry = geometry;
        _data = Stream(names[0]).Data;
        _buffer = GL.GenBuffer();
        _vao = GL.GenVertexArray();
        try
        {
            GL.BindVertexArray(_vao);
            GL.BindBuffer(BufferTarget.ArrayBuffer, _buffer);
            for (int slot = 0; slot < names.Length; slot++)
            {
                var input = Stream(names[slot]);
                if (input.Data != _data || input.ItemSize > 4)
                    throw new ArgumentException("Use one interleaved buffer with up to four components per field.", nameof(names));
                GL.EnableVertexAttribArray(slot);
                GL.VertexAttribPointer(slot, input.ItemSize, VertexAttribPointerType.Float, input.Normalized,
                    _data.Stride * sizeof(float), input.Offset * sizeof(float));
                GL.VertexAttribDivisor(slot, 1);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
        finally { GL.BindVertexArray(0); }

        InterleavedBufferAttribute<float> Stream(string name) =>
            geometry.GetAttribute(name) as InterleavedBufferAttribute<float> ??
                throw new ArgumentException($"Expected interleaved float attribute {name}.", nameof(geometry));
    }

    /// <summary>Draws the active records, uploading the prefix only on change or growth.</summary>
    public void Draw()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int count = _geometry.InstanceCount;
        if (count == 0) { return; }
        if (count > _data.Count) { throw new InvalidOperationException("Instance count exceeds storage."); }
        GL.BindVertexArray(_vao);
        if (_version != _data.Version || count > _uploaded)
        {
            GL.BindBuffer(BufferTarget.ArrayBuffer, _buffer);
            GL.BufferData(BufferTarget.ArrayBuffer, checked(count * _data.Stride * sizeof(float)), _data.Array, BufferUsageHint.StreamDraw);
            _version = _data.Version;
            _uploaded = count;
        }
        GL.DrawArraysInstanced(PrimitiveType.TriangleStrip, 0, 4, count);
        GL.BindVertexArray(0);
    }

    /// <summary>Releases this batch's vertex array and buffer.</summary>
    public void Dispose()
    {
        if (_disposed) { return; }
        GL.DeleteVertexArray(_vao);
        GL.DeleteBuffer(_buffer);
        _disposed = true;
    }
}
