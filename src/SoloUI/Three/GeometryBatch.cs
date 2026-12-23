using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>A GL 4.1 indexed batch with static vertices and streamed instance transforms and colors.</summary>
/// <remarks>Locations 0 to 2 are position, color and UV. The model matrix starts at 3 and instance color is 7.</remarks>
public sealed class GeometryBatch : IDisposable
{
    private readonly int _vao;
    private readonly int[] _buffers = new int[6];
    private readonly BufferGeometry _geometry;
    private readonly int _indexCount;
    private readonly bool _indexed;
    private readonly int[] _versions = new int[4];
    private bool _disposed;

    /// <summary>Uploads position, normalized ushort color, UV and triangle index streams.</summary>
    public GeometryBatch(BufferGeometry geometry)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        var position = geometry.GetAttribute<float>("position");
        _geometry = geometry;
        _indexed = geometry.Index is not null;
        _indexCount = geometry.Index?.Count ?? position.Count;
        if (position.ItemSize != 3 || _indexCount % 3 != 0)
            throw new ArgumentException("Expected complete triangles with XYZ positions.", nameof(geometry));
        _vao = GL.GenVertexArray();
        try
        {
            GL.BindVertexArray(_vao);
            GL.GenBuffers(_buffers.Length, _buffers);
            Refresh(true);
            GL.BindBuffer(BufferTarget.ArrayBuffer, _buffers[4]);
            for (int i = 0; i < 4; i++) { InstanceColumn(i + 3, 4, 64, i * 16); }
            GL.BindBuffer(BufferTarget.ArrayBuffer, _buffers[5]);
            InstanceColumn(7, 3, 12, 0);
        }
        catch
        {
            Dispose();
            throw;
        }
        finally { GL.BindVertexArray(0); }
    }

    private void Refresh(bool initial)
    {
        var p = _geometry.GetAttribute<float>("position");
        if (initial || _versions[0] != p.Version)
        {
            Upload(0, p.Array, 3, VertexAttribPointerType.Float, false);
            _versions[0] = p.Version;
        }
        if (_geometry.Attributes.TryGetValue("color", out var color) && (initial || _versions[1] != color.Version))
        {
            if (color.Count != p.Count) { throw new ArgumentException("Mismatched color count."); }
            switch (color)
            {
                case BufferAttribute<ushort> c: Upload(1, c.Array, c.ItemSize, VertexAttribPointerType.UnsignedShort, c.Normalized); break;
                case BufferAttribute<byte> c: Upload(1, c.Array, c.ItemSize, VertexAttribPointerType.UnsignedByte, c.Normalized); break;
                case BufferAttribute<float> c: Upload(1, c.Array, c.ItemSize, VertexAttribPointerType.Float, false); break;
                default: throw new NotSupportedException("Unsupported color stream.");
            }
            _versions[1] = color.Version;
        }
        if (_geometry.Attributes.TryGetValue("uv", out var uv) && (initial || _versions[2] != uv.Version))
        {
            if (uv.Count != p.Count || uv.ItemSize != 2) { throw new ArgumentException("Expected one UV pair per vertex."); }
            Upload(2, _geometry.GetAttribute<float>("uv").Array, 2, VertexAttribPointerType.Float, false);
            _versions[2] = uv.Version;
        }
        if (_geometry.Index is { } index && (initial || _versions[3] != index.Version))
        {
            GL.BindBuffer(BufferTarget.ElementArrayBuffer, _buffers[3]);
            GL.BufferData(BufferTarget.ElementArrayBuffer, checked(index.Count * sizeof(uint)), index.Array, BufferUsageHint.StaticDraw);
            _versions[3] = index.Version;
        }
    }

    private void Upload<T>(int slot, T[] values, int width, VertexAttribPointerType type, bool normalized) where T : unmanaged
    {
        GL.BindBuffer(BufferTarget.ArrayBuffer, _buffers[slot]);
        GL.BufferData(BufferTarget.ArrayBuffer, System.Buffer.ByteLength(values), values, BufferUsageHint.StaticDraw);
        GL.EnableVertexAttribArray(slot);
        GL.VertexAttribPointer(slot, width, type, normalized, 0, 0);
    }

    private static void InstanceColumn(int slot, int width, int stride, int offset)
    {
        GL.EnableVertexAttribArray(slot);
        GL.VertexAttribPointer(slot, width, VertexAttribPointerType.Float, false, stride, offset);
        GL.VertexAttribDivisor(slot, 1);
    }

    /// <summary>Streams the active prefix and submits one instanced draw with the current shader.</summary>
    public void Draw<TGeometry, TMaterial>(InstancedMesh<TGeometry, TMaterial> mesh)
        where TGeometry : BufferGeometry where TMaterial : Material
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(mesh);
        if (mesh.Geometry != _geometry) { throw new ArgumentException("Mismatched geometry.", nameof(mesh)); }
        Submit(mesh);
    }

    internal void Submit(IInstances mesh)
    {
        int start = _geometry.DrawStart;
        int count = Math.Min(_indexCount - start, _geometry.DrawCount);
        if (mesh.Count == 0 || count <= 0) { return; }
        GL.BindVertexArray(_vao);
        Refresh(false);
        Stream(_buffers[4], mesh.InstanceMatrix, mesh.Count);
        if (mesh.InstanceColor is { } colors)
        {
            GL.EnableVertexAttribArray(7);
            Stream(_buffers[5], colors, mesh.Count);
        }
        else
        {
            GL.DisableVertexAttribArray(7);
            GL.VertexAttrib3(7, 1f, 1f, 1f);
        }
        if (_indexed)
        {
            GL.DrawElementsInstanced(PrimitiveType.Triangles, count, DrawElementsType.UnsignedInt, (nint)(start * 4), mesh.Count);
        }
        else { GL.DrawArraysInstanced(PrimitiveType.Triangles, start, count, mesh.Count); }
        GL.BindVertexArray(0);
    }

    private static void Stream(int buffer, BufferAttribute<float> values, int count)
    {
        GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);
        GL.BufferData(BufferTarget.ArrayBuffer, checked(count * values.ItemSize * sizeof(float)), values.Array, BufferUsageHint.StreamDraw);
    }

    /// <summary>Deletes only this batch's GPU allocations.</summary>
    public void Dispose()
    {
        if (_disposed) { return; }
        GL.DeleteVertexArray(_vao);
        GL.DeleteBuffers(_buffers.Length, _buffers);
        _disposed = true;
    }
}
