using Microsoft.CodeAnalysis;

namespace QuickJS.Aot.Generator;

public sealed partial class BindingsGenerator
{
    private sealed class ViewValue(string script, string read, string write, string match, string? alias = null)
    {
        internal string Script { get; } = script;
        internal string? Alias { get; } = alias;
        internal string Read(string value) => read.Replace("$", value);
        internal string Write(string value) => write.Replace("$", value);
        internal string Matches(string value) => match.Replace("$", value);

        internal static ViewValue? For(ITypeSymbol type)
        {
            if (type is INamedTypeSymbol named)
            {
                if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                    For(named.TypeArguments[0]) is { } inner)
                {
                    string managed = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    return new(inner.Script + " | null", $"$.ValueKind == JsonValueKind.Null ? ({managed})null : ({inner.Read("$")})",
                        $"if ($ is {{ }} present) {{ {inner.Write("present")} }} else w.WriteNullValue();",
                        "$.ValueKind == JsonValueKind.Null || (" + inner.Matches("$") + ")", inner.Alias);
                }
                if (named.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.IReadOnlyList<T>" &&
                    named.TypeArguments[0].SpecialType == SpecialType.System_String)
                {
                    return new("readonly string[]",
                        "$.EnumerateArray().Select(item => item.GetString() ?? throw new ArgumentException(\"Expected a string item.\")).ToArray()",
                        "w.WriteStartArray(); foreach (string item in $) w.WriteStringValue(item); w.WriteEndArray();",
                        "$.ValueKind == JsonValueKind.Array");
                }
                if (named.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.IReadOnlyList<T>" &&
                    named.TypeArguments[0].ToDisplayString() == "SoloUI.Controls.ListRecord")
                {
                    var record = For(named.TypeArguments[0])!;
                    return new("readonly ListRecord[] | null",
                        $"$.ValueKind == JsonValueKind.Null ? null : $.EnumerateArray().Select(item => {record.Read("item")}).ToArray()",
                        $"if ($ is null) w.WriteNullValue(); else {{ w.WriteStartArray(); foreach (var item in $) {{ {record.Write("item")} }} w.WriteEndArray(); }}",
                        "$.ValueKind is JsonValueKind.Array or JsonValueKind.Null", record.Alias);
                }
            }
            if (type.TypeKind == TypeKind.Enum) return Enumeration(type);

            return type.SpecialType switch
            {
                SpecialType.System_String when type.NullableAnnotation == NullableAnnotation.Annotated =>
                    new("string | null", "$.GetString()", "w.WriteStringValue($);", "$.ValueKind is JsonValueKind.String or JsonValueKind.Null"),
                SpecialType.System_String =>
                    new("string", "$.GetString() ?? throw new ArgumentException(\"Expected a string.\")", "w.WriteStringValue($);",
                        "$.ValueKind == JsonValueKind.String"),
                SpecialType.System_Boolean =>
                    new("boolean", "$.GetBoolean()", "w.WriteBooleanValue($);", "$.ValueKind is JsonValueKind.True or JsonValueKind.False"),
                SpecialType.System_Int32 => Numeric("GetInt32", " && $.TryGetInt32(out _)"),
                SpecialType.System_UInt32 => Numeric("GetUInt32", " && $.TryGetUInt32(out _)"),
                SpecialType.System_Single => Numeric("GetSingle"),
                SpecialType.System_Double => Numeric("GetDouble"),
                SpecialType.System_Int64 => ExactNumber("long"),
                SpecialType.System_UInt64 => ExactNumber("ulong"),
                SpecialType.System_Decimal => ExactNumber("decimal"),
                _ when type.ToDisplayString() == "System.Drawing.Color" =>
                    new("string | null", "JsViewValues.ReadColor($)", "JsViewValues.WriteColor(w, $);",
                        "$.ValueKind is JsonValueKind.String or JsonValueKind.Null"),
                _ when type.ToDisplayString() == "SoloUI.ContinuousDateOnly" =>
                    new("Readonly<{ dayNumber: string }>",
                        "new global::SoloUI.ContinuousDateOnly(long.Parse($.GetProperty(\"dayNumber\").GetString()!, CultureInfo.InvariantCulture))",
                        "w.WriteStartObject(); w.WriteString(\"dayNumber\", $.DayNumber.ToString(CultureInfo.InvariantCulture)); w.WriteEndObject();",
                        "$.ValueKind == JsonValueKind.Object"),
                _ when type.ToDisplayString() == "SoloUI.Controls.ListRecord" => new("ListRecord",
                    "new global::SoloUI.Controls.ListRecord($.GetProperty(\"key\").GetString()!, $.GetProperty(\"text\").GetString()!)",
                    "w.WriteStartObject(); w.WriteString(\"key\", $.Key); w.WriteString(\"text\", $.Text); w.WriteEndObject();",
                    "$.ValueKind == JsonValueKind.Object", "export type ListRecord = Readonly<{ key: string; text: string }>;"),
                _ => Geometry(type.ToDisplayString()),
            };
        }

        private static ViewValue Numeric(string getter, string check = "") =>
            new("number", $"$.{getter}()", "JsViewValues.Number(w, $);", "$.ValueKind == JsonValueKind.Number" + check);

        private static ViewValue ExactNumber(string type) =>
            new("string", $"{type}.Parse($.GetString()!, CultureInfo.InvariantCulture)",
                "w.WriteStringValue($.ToString(CultureInfo.InvariantCulture));", "$.ValueKind == JsonValueKind.String");

        private static ViewValue Enumeration(ITypeSymbol type)
        {
            var managed = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            if (type.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == "System.FlagsAttribute"))
            {
                return new("number", $"({managed})$.GetInt32()", "w.WriteNumberValue((int)$);",
                    "$.ValueKind == JsonValueKind.Number && $.TryGetInt32(out _)");
            }
            var values = type.GetMembers().OfType<IFieldSymbol>().Where(field => field.HasConstantValue)
                .Select(field => Literal(Lower(field.Name)));
            string alias = type.Name + "Name";
            return new(alias, $"Enum.Parse<{managed}>($.GetString()!, ignoreCase: true)",
                "w.WriteStringValue(LowerEnum($.ToString()));", "$.ValueKind == JsonValueKind.String",
                $"export type {alias} = {string.Join(" | ", values)};");
        }

        private static ViewValue? Geometry(string name)
        {
            var fields = name switch
            {
                "System.Drawing.PointF" => new[] { "X", "Y" },
                "System.Drawing.SizeF" => new[] { "Width", "Height" },
                "System.Drawing.RectangleF" => new[] { "X", "Y", "Width", "Height" },
                "SoloUI.Thickness" => new[] { "Left", "Top", "Right", "Bottom" },
                _ => null,
            };
            if (fields is null) return null;
            string script = "Readonly<{ " + string.Join("; ", fields.Select(field => Lower(field) + ": number")) + " }>";
            string read = "new global::" + name + "(" +
                string.Join(", ", fields.Select(field => $"$.GetProperty({Literal(Lower(field))}).GetSingle()")) + ")";
            string write = "w.WriteStartObject(); " + string.Concat(fields.Select(field =>
                $"w.WritePropertyName({Literal(Lower(field))}); JsViewValues.Number(w, $.{field}); ")) + "w.WriteEndObject();";
            return new(script, read, write, "$.ValueKind == JsonValueKind.Object");
        }
    }
}
