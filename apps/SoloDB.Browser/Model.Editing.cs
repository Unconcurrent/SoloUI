using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;

namespace SoloDB.Browser;

internal sealed partial class Model
{
    internal bool Binary => Encoding == "base64 string";
    internal static string ExactDecimal(string input)
    {
        var number = decimal.Parse(input, NumberStyles.Float, CultureInfo.InvariantCulture);
        var literal = input.Trim().AsSpan();
        int exponent = literal.IndexOfAny('E', 'e');
        int scale = exponent < 0 ? 0 : -int.Parse(literal[(exponent + 1)..], CultureInfo.InvariantCulture);
        if (exponent >= 0) literal = literal[..exponent];
        int point = literal.IndexOf('.');
        if (point >= 0) scale += literal.Length - point - 1;
        var digits = literal.ToString().Replace(".", "", StringComparison.Ordinal).TrimStart('+', '-').TrimStart('0');
        if (digits.Length > 0 && (number == 0 || scale - (digits.Length - digits.TrimEnd('0').Length) > number.Scale))
            throw new OverflowException("This value would lose precision as a .NET decimal.");
        return number.ToString(CultureInfo.InvariantCulture);
    }

    internal void ValidateNumber(string text)
    {
        var encoding = (Underlying ?? this).Encoding;
        var culture = CultureInfo.InvariantCulture;
        if (encoding.StartsWith("integer ", StringComparison.Ordinal))
        {
            var parts = encoding.Split(' ');
            var bits = int.Parse(parts[1], culture);
            var signed = parts[2] == "signed";
            var ceiling = BigInteger.One << (signed ? bits - 1 : bits);
            var value = BigInteger.Parse(text, NumberStyles.Integer, culture);
            if (value < (signed ? -ceiling : 0) || value >= ceiling) throw new OverflowException($"Outside {Name} range.");
        }
        bool finite = Name switch
        {
            "Char" => ushort.TryParse(text, NumberStyles.None, culture, out _),
            "Half" => Half.IsFinite(Half.Parse(text, NumberStyles.Float, culture)),
            "Single" => float.IsFinite(float.Parse(text, NumberStyles.Float, culture)),
            "Double" => double.IsFinite(double.Parse(text, NumberStyles.Float, culture)),
            _ => true
        };
        if (!finite) throw new OverflowException($"Outside the range of {Name}.");
    }

    internal JsonNode? Initial() => Value switch
    {
        { Tuple: true } type => new JsonArray(type.Slots.Select(s => s.CanBeNull ? null : s.Initial()).ToArray()),
        { Sequence: true } => new JsonArray(),
        { Cases.Count: > 0 } type => new JsonObject { ["Tag"] = type.Cases.First().Key },
        { Record: true } or { Map: true } => new JsonObject(),
        { Name: "Guid" } => JsonValue.Create(Guid.NewGuid().ToString("D")),
        { Name: "Decimal" or "BigInteger" } => JsonValue.Create("0"),
        { Primitive: "string" } => JsonValue.Create(""),
        { Primitive: "boolean" } => JsonValue.Create(false),
        { Reference: true } => null,
        { } type when Temporal.TryFormat(type, "0", out var time) => JsonValue.Create(time),
        { Primitive: "number" or "bigint" } => JsonValue.Create(0),
        _ => null
    };

    internal JsonNode? ParseEdit(string text, bool raw)
    {
        if (raw || Value.Raw || Value.Record || Value.Map || Value.Sequence || Value.Tuple) return JsonNode.Parse(text);
        if (Value.Name == "Char")
        {
            if (text.Length != 1) throw new FormatException("Enter one UTF-16 character.");
            return JsonValue.Create((int)text[0]);
        }
        if (Temporal.TryParse(Value, text, out var time))
        {
            if (Value.Name == "DateTimeOffset") return JsonValue.Create(text);
            Temporal.TryFormat(Value, time.ToString(CultureInfo.InvariantCulture), out var formatted);
            return JsonValue.Create(formatted);
        }
        if (Value.Name == "Decimal") _ = ExactDecimal(text);
        if (Value.Name == "BigInteger") _ = BigInteger.Parse(text, CultureInfo.InvariantCulture);
        if (Value.Name is "Decimal" or "BigInteger" || Value.Primitive == "string") return JsonValue.Create(text);
        Value.ValidateNumber(text);
        return JsonNode.Parse(text);
    }

    internal string EditText(JsonNode? value, bool raw)
    {
        if (raw || Value.Raw || value is JsonObject or JsonArray) return value?.ToJsonString() ?? "null";
        if (Value.Name == "Char" && ushort.TryParse(value?.ToString(), out ushort code)) return ((char)code).ToString();
        return value?.ToString() ?? "";
    }

    internal string Summary(JsonNode? value)
    {
        if (value == null) return "null";
        if (value is JsonArray items) return $"{items.Count:N0} items";
        if (value is JsonObject obj) return $"{Resolve(obj).Label} ({obj.Count:N0} fields)";
        if (Value.Binary) return $"{value.ToString().Length / 4 * 3 - value.ToString().TakeLast(2).Count(c => c == '='):N0} bytes";
        var text = Value.EditText(value, false);
        if (Value.EnumNames.TryGetValue(text, out var name)) return name;
        if (Value.Flags && BigInteger.TryParse(text, out var mask))
        {
            var labels = Value.EnumNames.Where(pair =>
            {
                var flag = BigInteger.Parse(pair.Key, CultureInfo.InvariantCulture);
                return flag > 0 && BigInteger.IsPow2(flag) && (mask & flag) == flag;
            }).Select(pair => pair.Value);
            var names = string.Join(", ", labels);
            if (names.Length > 0) return names;
        }
        return text.Length == 0 ? "\"\"" : text;
    }
}
