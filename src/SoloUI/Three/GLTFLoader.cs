using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace SoloUI.Three;

/// <summary>Reads binary glTF 2 assets composed of named, untransformed indexed triangle meshes.</summary>
public sealed class GLTFLoader
{
    private static ReadOnlyMemory<byte> Chunk(ref ReadOnlyMemory<byte> source, uint expected)
    {
        if (source.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(source.Span[4..]) != expected)
        {
            throw new InvalidDataException("Missing glTF chunk.");
        }
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(source.Span);
        if (length > source.Length - 8) { throw new InvalidDataException("Truncated glTF chunk."); }
        var data = source.Slice(8, (int)length);
        source = source[(8 + (int)length)..];
        return data;
    }

    /// <summary>Loads a GLB from disk. Extras are retained as independent JSON values on geometry.</summary>
    public static async ValueTask<Scene> LoadAsync(string path, CancellationToken cancellationToken = default) =>
        Parse(await File.ReadAllBytesAsync(path, cancellationToken));

    /// <summary>Parses an in-memory GLB with packed position, UV, color and index streams.</summary>
    public static Scene Parse(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length < 12 || !bytes.Span.StartsWith("glTF"u8) || BinaryPrimitives.ReadUInt32LittleEndian(bytes.Span[4..]) != 2
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes.Span[8..]) != bytes.Length || !BitConverter.IsLittleEndian)
        {
            throw new InvalidDataException("Expected a complete, little-endian glTF 2 binary.");
        }
        bytes = bytes[12..];
        using var doc = JsonDocument.Parse(Chunk(ref bytes, 0x4e4f534a));
        var data = Chunk(ref bytes, 0x004e4942);
        var root = doc.RootElement;
        var result = new Scene();
        foreach (var node in root.GetProperty("nodes").EnumerateArray())
        {
            string name = node.GetProperty("name").GetString() ?? string.Empty;
            try
            {
                var geometry = ReadGeometry(root, data, node);
                geometry.Name = name;
                if (node.TryGetProperty("extras", out var extras)) { geometry.UserData = extras.Clone(); }
                result.Add(new Mesh(geometry, new MeshStandardMaterial()) { Name = name });
            }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException or ArgumentException
                or KeyNotFoundException or OverflowException or IndexOutOfRangeException or FormatException)
            {
                throw new InvalidDataException($"Cannot load mesh '{name}'.", e);
            }
        }
        return result;
    }

    private static BufferGeometry ReadGeometry(JsonElement root, ReadOnlyMemory<byte> data, JsonElement node)
    {
        var primitives = root.GetProperty("meshes")[node.GetProperty("mesh").GetInt32()].GetProperty("primitives");
        if (primitives.GetArrayLength() != 1 || node.TryGetProperty("matrix", out _) || node.TryGetProperty("rotation", out _)
            || node.TryGetProperty("translation", out _) || node.TryGetProperty("scale", out _) || node.TryGetProperty("children", out _))
        {
            throw new InvalidDataException("Expected a single baked mesh per node.");
        }
        var primitive = primitives[0];
        if (Number(primitive, "mode", 4) != 4) { throw new InvalidDataException("Expected triangles."); }
        var attributes = primitive.GetProperty("attributes");
        var position = Read<float>(attributes, "POSITION", "VEC3", 5126, 3);
        var uv = Read<float>(attributes, "TEXCOORD_0", "VEC2", 5126, 2);
        var color = Read<ushort>(attributes, "COLOR_0", "VEC4", 5123, 4);
        var index = Read<ushort>(primitive, "indices", "SCALAR", 5123, 1);
        if (index.Length % 3 != 0 || uv.Length / 2 != position.Length / 3 || color.Length / 4 != position.Length / 3)
        {
            throw new InvalidDataException("Inconsistent attribute counts.");
        }
        var indices = new uint[index.Length];
        for (int i = 0; i < index.Length; i++)
        {
            if (index[i] >= position.Length / 3) { throw new InvalidDataException("Vertex index out of bounds."); }
            indices[i] = index[i];
        }
        return new BufferGeometry().SetIndex(new BufferAttribute<uint>(indices, 1))
            .SetAttribute("position", new Float32BufferAttribute(position.ToArray(), 3))
            .SetAttribute("uv", new Float32BufferAttribute(uv.ToArray(), 2))
            .SetAttribute("color", new BufferAttribute<ushort>(color.ToArray(), 4, true));

        ReadOnlySpan<T> Read<T>(JsonElement owner, string key, string type, int component, int width) where T : unmanaged
        {
            var a = root.GetProperty("accessors")[owner.GetProperty(key).GetInt32()];
            var view = root.GetProperty("bufferViews")[a.GetProperty("bufferView").GetInt32()];
            if (a.GetProperty("type").GetString() != type || Number(a, "componentType") != component
                || Number(view, "buffer") != 0 || Number(view, "byteStride") != 0 || a.TryGetProperty("sparse", out _)
                || (a.TryGetProperty("normalized", out var normalized) && normalized.GetBoolean()) != (key == "COLOR_0"))
            {
                throw new InvalidDataException($"Unsupported {key} format.");
            }
            var range = data.Span.Slice(Number(view, "byteOffset"), view.GetProperty("byteLength").GetInt32());
            return MemoryMarshal.Cast<byte, T>(range[Number(a, "byteOffset")..])[..checked(width * a.GetProperty("count").GetInt32())];
        }
    }

    private static int Number(JsonElement element, string name, int fallback = 0) =>
        element.TryGetProperty(name, out var value) ? value.GetInt32() : fallback;
}
