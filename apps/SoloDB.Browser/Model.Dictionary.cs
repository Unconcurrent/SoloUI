using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using Microsoft.FSharp.Core;

namespace SoloDB.Browser;

internal sealed partial class Model
{
    // JSON property names are strings. SoloDB's dictionary reader adds the converted
    // keys to a CLR dictionary, where two different spellings can be the same key.
    internal void ValidateKeys(IEnumerable<string> names)
    {
        if (Key == null || Key.Name == "String" || Key.Raw) return;
        var seen = new Dictionary<object, string>();
        foreach (var name in names)
        {
            if (name == "$type") continue;
            var key = Key.DecodeKey(name);
            if (!seen.TryAdd(key, name))
                throw new FormatException($"Keys '{seen[key]}' and '{name}' both represent {Key.Label} {key}.");
        }
    }

    private object DecodeKey(string text)
    {
        var culture = CultureInfo.InvariantCulture;
        if (Kind == "Enum")
        {
            var literal = EnumNames.FirstOrDefault(pair => pair.Value == text).Key ?? text;
            ValidateNumber(literal);
            return BigInteger.Parse(literal, culture);
        }
        return Name switch
        {
            "Int32" => LanguagePrimitives.ParseInt32(text),
            "Int64" => LanguagePrimitives.ParseInt64(text),
            "UInt32" => LanguagePrimitives.ParseUInt32(text),
            "UInt64" => LanguagePrimitives.ParseUInt64(text),
            "SByte" => sbyte.Parse(text, culture),
            "Byte" => byte.Parse(text, culture),
            "Int16" => short.Parse(text, culture),
            "UInt16" => ushort.Parse(text, culture),
            "IntPtr" or "UIntPtr" or "BigInteger" => BigInteger.Parse(text, culture),
            "Decimal" => decimal.Parse(text, NumberStyles.Float, culture),
            "Single" => float.Parse(text, NumberStyles.Float, culture),
            "Double" => double.Parse(text, NumberStyles.Float, culture),
            "Half" => Half.Parse(text, NumberStyles.Float, culture),
            "Guid" => Guid.Parse(text),
            "Boolean" => bool.Parse(text),
            "Char" => char.Parse(text),
            _ when Temporal.TryParse(this, text, out var encoded) => encoded,
            _ => text
        };
    }

    internal void ValidateDictionaries(JsonNode? value)
    {
        if (Raw || value == null) return;
        var model = Resolve(value);
        if (value is JsonArray items)
        {
            for (int i = 0; i < items.Count; i++) model.At(i).ValidateDictionaries(items[i]);
        }
        else if (value is JsonObject obj)
        {
            if (model.Map) model.ValidateKeys(obj.Select(pair => pair.Key));
            foreach (var (name, child) in obj) model.Field(name).ValidateDictionaries(child);
        }
    }
}
