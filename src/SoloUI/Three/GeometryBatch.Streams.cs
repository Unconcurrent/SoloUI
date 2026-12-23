using OpenTK.Graphics.OpenGL4;

namespace SoloUI.Three;

public sealed partial class GeometryBatch
{
    private readonly List<StreamSlot> _streams = [];

    private sealed class StreamSlot(InstancedBufferAttribute<float> source, int location)
    {
        internal int Handle { get; } = GL.GenBuffer();
        internal int Location => location;
        private int _version = -1;

        internal void Upload(int count)
        {
            if (count > source.Count) throw new InvalidOperationException("Instance stream is shorter than the visible prefix.");
            if (_version == source.Version) return;
            GL.BindBuffer(BufferTarget.ArrayBuffer, Handle);
            if (_version < 0 || source.UpdateRanges.Count == 0)
            {
                GL.BufferData(BufferTarget.ArrayBuffer, checked(source.Array.Length * sizeof(float)), source.Array, source.Usage);
            }
            else
            {
                foreach (var range in source.UpdateRanges)
                {
                    GL.BufferSubData(BufferTarget.ArrayBuffer, (nint)(range.Start * sizeof(float)),
                        range.Count * sizeof(float), ref source.Array[range.Start]);
                }
            }
            if (_version < 0) InstanceColumn(location, source.ItemSize, source.ItemSize * sizeof(float), 0);
            source.ClearUpdateRanges();
            _version = source.Version;
        }
    }

    private void RefreshStreams()
    {
        foreach (var slot in _streams)
        {
            GL.DisableVertexAttribArray(slot.Location);
            GL.DeleteBuffer(slot.Handle);
        }
        _streams.Clear();
        foreach (var attribute in _geometry.Attributes.Values)
        {
            if (attribute is not InstancedBufferAttribute<float> stream) continue;
            if (stream.ItemSize > 4) throw new NotSupportedException("Each custom shader input holds at most four components.");
            _streams.Add(new StreamSlot(stream, 9 + _streams.Count));
        }
    }
}
