using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

/// <summary>A GL 4.1 indexed batch with static vertices and streamed instance transforms and colors.</summary>
/// <remarks>Locations 0 to 2 are position, color and UV. The model matrix starts at 3 and instance color is 7.</remarks>
public sealed class GeometryBatch : IDisposable
{
    private readonly int _vao;
    private readonly int[] _buffers = new int[6];
    private readonly int _indexCount;
    private bool _disposed;

    /// <summary>Uploads position, normalized ushort color, UV and triangle index streams.</summary>
    public GeometryBatch(BufferGeometry geometry)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        var position = geometry.GetAttribute<float>("position");
        var color = geometry.GetAttribute<ushort>("color");
        var uv = geometry.GetAttribute<float>("uv");
        var index = geometry.Index ?? throw new ArgumentException("Expected triangle indices.", nameof(geometry));
        if (position.ItemSize != 3 || color.ItemSize != 4 || uv.ItemSize != 2 || !color.Normalized ||
            color.Count != position.Count || uv.Count != position.Count || index.Count % 3 != 0)
        {
            throw new ArgumentException("Incompatible geometry streams.", nameof(geometry));
        }
        _indexCount = index.Count;
        _vao = GL.GenVertexArray();
        try
        {
            GL.BindVertexArray(_vao);
            GL.GenBuffers(_buffers.Length, _buffers);
            Upload(0, position.Array, 3, VertexAttribPointerType.Float, false);
            Upload(1, color.Array, 4, VertexAttribPointerType.UnsignedShort, true);
            Upload(2, uv.Array, 2, VertexAttribPointerType.Float, false);
            GL.BindBuffer(BufferTarget.ElementArrayBuffer, _buffers[3]);
            GL.BufferData(BufferTarget.ElementArrayBuffer, checked(index.Count * sizeof(uint)), index.Array, BufferUsageHint.StaticDraw);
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
        if (mesh.Count == 0) { return; }
        var colors = mesh.InstanceColor ?? throw new InvalidOperationException("The batch requires instance colors.");
        Stream(_buffers[4], mesh.InstanceMatrix, mesh.Count);
        Stream(_buffers[5], colors, mesh.Count);
        GL.BindVertexArray(_vao);
        GL.DrawElementsInstanced(PrimitiveType.Triangles, _indexCount, DrawElementsType.UnsignedInt, 0, mesh.Count);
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
