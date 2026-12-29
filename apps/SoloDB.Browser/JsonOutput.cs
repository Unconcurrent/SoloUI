using System.Buffers;
using System.Text;
using System.Text.Json;
using SoloDatabase;
using SoloDatabase.Types;

namespace SoloDB.Browser;

internal static class JsonOutput
{
    internal static string Quote(string value) => "\"" + JsonEncodedText.Encode(value).ToString() + "\"";

    internal static string Strings(IEnumerable<string> values) => Write(writer =>
    {
        writer.WriteStartArray();
        foreach (var value in values) writer.WriteStringValue(value);
        writer.WriteEndArray();
    });

    internal static string Int64s(IEnumerable<long> values) => Write(writer =>
    {
        writer.WriteStartArray();
        foreach (var value in values) writer.WriteStringValue(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        writer.WriteEndArray();
    });

    internal static string SearchIndexes(IEnumerable<SearchIndexInfo> values) => Write(writer =>
    {
        writer.WriteStartArray();
        foreach (var value in values)
        {
            writer.WriteStartObject();
            writer.WriteString("Name", value.Name);
            writer.WriteNumber("Version", value.Version);
            writer.WriteString("Storage", value.Storage.ToString());
            writer.WriteString("Tokenizer", value.Tokenizer);
            writer.WritePropertyName("Fields");
            writer.WriteStartArray();
            foreach (var field in value.Fields)
            {
                writer.WriteStartObject();
                writer.WriteString("StoredPath", field.StoredPath);
                writer.WriteString("Alias", field.Alias);
                writer.WriteNumber("Weight", field.Weight);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WritePropertyName("PrefixLengths");
            writer.WriteStartArray();
            foreach (var length in value.PrefixLengths) writer.WriteNumberValue(length);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    });

    internal static string FileHeaders(IEnumerable<SoloDBFileHeader> values) => Write(writer =>
    {
        writer.WriteStartArray();
        foreach (var value in values) WriteFileHeader(writer, value);
        writer.WriteEndArray();
    });

    internal static string DirectoryHeaders(IEnumerable<SoloDBDirectoryHeader> values) => Write(writer =>
    {
        writer.WriteStartArray();
        foreach (var value in values) WriteDirectoryHeader(writer, value);
        writer.WriteEndArray();
    });

    internal static string MaybeDirectory(Microsoft.FSharp.Core.FSharpOption<SoloDBDirectoryHeader>? directory) =>
        directory == null ? "null" : DirectoryHeader(directory.Value);

    internal static string MaybeFile(Microsoft.FSharp.Core.FSharpOption<SoloDBFileHeader>? file) =>
        file == null ? "null" : FileHeader(file.Value);

    internal static string FileHeader(SoloDBFileHeader value) => Write(writer => WriteFileHeader(writer, value));

    internal static string DirectoryHeader(SoloDBDirectoryHeader value) => Write(writer => WriteDirectoryHeader(writer, value));

    private static void WriteFileHeader(Utf8JsonWriter writer, SoloDBFileHeader value)
    {
        writer.WriteStartObject();
        Wide(writer, "Id", value.Id);
        writer.WriteString("Name", value.Name);
        writer.WriteString("FullPath", value.FullPath);
        Wide(writer, "DirectoryId", value.DirectoryId);
        Wide(writer, "Length", value.Length);
        writer.WriteString("Created", value.Created);
        writer.WriteString("Modified", value.Modified);
        WriteMetadata(writer, value.Metadata);
        writer.WriteEndObject();
    }

    private static void WriteDirectoryHeader(Utf8JsonWriter writer, SoloDBDirectoryHeader value)
    {
        writer.WriteStartObject();
        Wide(writer, "Id", value.Id);
        writer.WriteString("Name", value.Name);
        writer.WriteString("FullPath", value.FullPath);
        if (value.ParentId.HasValue) Wide(writer, "ParentId", value.ParentId.Value);
        else writer.WriteNull("ParentId");
        writer.WriteString("Created", value.Created);
        writer.WriteString("Modified", value.Modified);
        WriteMetadata(writer, value.Metadata);
        writer.WriteEndObject();
    }

    private static void WriteMetadata(Utf8JsonWriter writer, IReadOnlyDictionary<string, string> metadata)
    {
        writer.WritePropertyName("Metadata");
        writer.WriteStartObject();
        foreach (var pair in metadata.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            writer.WriteString(pair.Key, pair.Value);
        writer.WriteEndObject();
    }

    private static void Wide(Utf8JsonWriter writer, string key, long value)
    {
        writer.WriteStartObject(key);
        writer.WriteString("$__bigint", value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        writer.WriteEndObject();
    }

    private static string Write(Action<Utf8JsonWriter> serialize)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer)) serialize(writer);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
