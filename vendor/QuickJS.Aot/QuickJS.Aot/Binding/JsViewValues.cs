using System.Buffers;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace QuickJS.Aot.Binding;

/// <summary>Wire encoding used by generated view operations.</summary>
public static class JsViewValues
{
    public const string Success = "{\"ok\":true}";
    public static string Failure(string message) =>
        $"{{\"ok\":false,\"code\":\"failed\",\"message\":\"{JsonEncodedText.Encode(message)}\"}}";

    public static Color ReadColor(JsonElement wire)
    {
        if (wire.ValueKind == JsonValueKind.Null) return Color.Empty;
        string text = wire.GetString() ?? throw new ArgumentException("Supply a hexadecimal color.");
        if (text.Length is not (7 or 9) || text[0] != '#' ||
            !uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint color))
            throw new ArgumentException("Use #RRGGBB, #AARRGGBB or null for an unset color.");
        if (text.Length == 7) color |= 0xFF000000;
        return Color.FromArgb(unchecked((int)color));
    }

    public static void WriteColor(Utf8JsonWriter writer, Color color)
    {
        if (color.IsEmpty) writer.WriteNullValue();
        else writer.WriteStringValue("#" + color.ToArgb().ToString("X8", CultureInfo.InvariantCulture));
    }

    public static void Number(Utf8JsonWriter writer, double value)
    {
        if (!double.IsFinite(value)) throw new InvalidOperationException("This value is not a finite number.");
        writer.WriteNumberValue(value);
    }

    public static string SuccessWith<T>(T value, Action<Utf8JsonWriter, T> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        writer.WriteBoolean("ok", true);
        writer.WritePropertyName("value");
        write(writer, value);
        writer.WriteEndObject();
        writer.Flush();
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
