using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>A GL 4.1 indexed batch with static vertices and streamed instance transforms and colors.</summary>
/// <remarks>Locations 0 to 2 are position, color and UV. The model matrix starts at 3 and instance color is 7.
/// Normal uses 8. Custom float instance streams use consecutive locations from 9 in registration order.</remarks>
public sealed partial class GeometryBatch : IDisposable
{
    private readonly int _vao;
    private readonly int[] _buffers = new int[7];
    private readonly BufferGeometry _geometry;
    private int _revision = -1;
    private readonly int[] _versions = new int[5];
    private bool _disposed;

    /// <summary>Uploads XYZ positions and optional color, UV and index streams.</summary>
    public GeometryBatch(BufferGeometry geometry)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        _geometry = geometry;
        _vao = GL.GenVertexArray();
        try
        {
            GL.BindVertexArray(_vao);
            GL.GenBuffers(_buffers.Length, _buffers);
            Refresh();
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

    private void Refresh()
    {
        bool initial = _revision != _geometry.Revision;
        if (initial)
        {
            GL.DisableVertexAttribArray(1);
            GL.DisableVertexAttribArray(2);
            GL.DisableVertexAttribArray(8);
            RefreshStreams();
        }
        var p = _geometry.GetAttribute<float>("position");
        if (p.ItemSize != 3) { throw new ArgumentException("Expected XYZ positions."); }
        if (initial || _versions[0] != p.Version)
        {
            Upload(0, p.Array, 3, VertexAttribPointerType.Float, false);
            _versions[0] = p.Version;
        }
        RefreshColor(initial, p.Count);
        if (_geometry.Attributes.TryGetValue("uv", out var uv) && (initial || _versions[2] != uv.Version))
        {
            if (uv.Count != p.Count || uv.ItemSize != 2) { throw new ArgumentException("Expected one UV pair per vertex."); }
            Upload(2, _geometry.GetAttribute<float>("uv").Array, 2, VertexAttribPointerType.Float, false);
            _versions[2] = uv.Version;
        }
        if (_geometry.Attributes.TryGetValue("normal", out var normal) && (initial || _versions[4] != normal.Version))
        {
            if (normal.Count != p.Count || normal.ItemSize != 3) { throw new ArgumentException("Expected one normal per vertex."); }
            Upload(8, _geometry.GetAttribute<float>("normal").Array, 3, VertexAttribPointerType.Float, false);
            _versions[4] = normal.Version;
        }
        if (_geometry.Index is { } index && (initial || _versions[3] != index.Version))
        {
            GL.BindBuffer(BufferTarget.ElementArrayBuffer, _buffers[3]);
            GL.BufferData(BufferTarget.ElementArrayBuffer, checked(index.Count * sizeof(uint)), index.Array, BufferUsageHint.StaticDraw);
            _versions[3] = index.Version;
        }
        _revision = _geometry.Revision;
    }

    private void RefreshColor(bool initial, int count)
    {
        if (_geometry.Attributes.TryGetValue("color", out var color) && (initial || _versions[1] != color.Version))
        {
            if (color.Count != count) { throw new ArgumentException("Mismatched color count."); }
            switch (color)
            {
                case BufferAttribute<ushort> c: Upload(1, c.Array, c.ItemSize, VertexAttribPointerType.UnsignedShort, c.Normalized); break;
                case BufferAttribute<byte> c: Upload(1, c.Array, c.ItemSize, VertexAttribPointerType.UnsignedByte, c.Normalized); break;
                case BufferAttribute<float> c: Upload(1, c.Array, c.ItemSize, VertexAttribPointerType.Float, false); break;
                default: throw new NotSupportedException("Unsupported color stream.");
            }
            _versions[1] = color.Version;
        }
    }

    private void Upload<T>(int slot, T[] values, int width, VertexAttribPointerType type, bool normalized) where T : unmanaged
    {
        GL.BindBuffer(BufferTarget.ArrayBuffer, _buffers[slot == 8 ? 6 : slot]);
        var usage = _geometry.GetAttribute(slot switch { 0 => "position", 1 => "color", 2 => "uv", _ => "normal" }).Usage;
        GL.BufferData(BufferTarget.ArrayBuffer, System.Buffer.ByteLength(values), values, usage);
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

    /// <summary>Draws this batch's geometry with another mesh's instance transforms and colours.</summary>
    public void DrawInstancesOf<TGeometry, TMaterial>(InstancedMesh<TGeometry, TMaterial> mesh)
        where TGeometry : BufferGeometry where TMaterial : Material
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(mesh);
        Submit(mesh);
    }

    internal void Submit(IInstances mesh, PrimitiveType topology = PrimitiveType.Triangles)
    {
        int start = _geometry.DrawStart;
        int length = _geometry.Index?.Count ?? _geometry.GetAttribute("position").Count;
        int count = Math.Min(length - start, _geometry.DrawCount);
        int instances = _geometry is InstancedBufferGeometry geometry ? geometry.InstanceCount : mesh.Count;
        if (instances == 0 || count <= 0) { return; }
        GL.BindVertexArray(_vao);
        Refresh();
        foreach (var stream in _streams) { stream.Upload(instances); }
        if (_geometry is InstancedBufferGeometry)
        {
            for (int column = 0; column < 4; column++)
            {
                GL.DisableVertexAttribArray(3 + column);
                GL.VertexAttrib4(3 + column, column == 0 ? 1f : 0f, column == 1 ? 1f : 0f, column == 2 ? 1f : 0f, column == 3 ? 1f : 0f);
            }
        }
        else { Stream(_buffers[4], mesh.InstanceMatrix, mesh.Count); }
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
        if (_geometry.Index is not null)
        {
            GL.DrawElementsInstanced(topology, count, DrawElementsType.UnsignedInt, (nint)(start * 4), instances);
        }
        else { GL.DrawArraysInstanced(topology, start, count, instances); }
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
        foreach (var slot in _streams) { GL.DeleteBuffer(slot.Handle); }
        GL.DeleteVertexArray(_vao);
        GL.DeleteBuffers(_buffers.Length, _buffers);
        _disposed = true;
    }
}
