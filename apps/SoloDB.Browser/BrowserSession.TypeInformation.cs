using System.Text.Json;

namespace SoloDB.Browser;

// A description is evidence about the writer. A later JsonValue acquisition adds no model information.
internal sealed partial class Model
{
    internal static readonly Model Unknown = new();
    private static readonly Model _ambiguous = new() { Name = "Mixed JSON" };
    internal string? KeyName { get; private set; }
    internal bool PhysicalId { get; private set; }
    internal bool StoredId => !PhysicalId && Fields.ContainsKey("Id");
    internal bool CustomId => KeyName != null;
    internal bool Raw => this == Unknown || this == _ambiguous;
    internal string Name { get; private init; } = "JSON";
    internal string Kind { get; private init; } = "Dynamic";
    internal string Encoding { get; private init; } = "";
    internal Dictionary<string, Model> Fields { get; private set; } = new(StringComparer.Ordinal);
    internal Dictionary<string, string> EnumNames { get; } = new(StringComparer.Ordinal);
    internal Model? Element { get; private set; }
    internal bool Optional => Kind is "Option" or "Nullable";
    internal bool Map { get; private init; }
    internal bool Reference => !Many && Kind.EndsWith("Reference", StringComparison.Ordinal);
    internal bool Wide => Reference || Underlying?.Wide == true || Encoding.StartsWith("integer 64", StringComparison.Ordinal)
        || Encoding.Contains("Int64", StringComparison.Ordinal) || Encoding.Contains("ToBinary", StringComparison.Ordinal)
        || Encoding.StartsWith("Unix", StringComparison.Ordinal) || Name == "BigInteger";
    internal Model Field(string key) => Map && key != "$type" ? Element ?? Unknown : Fields.GetValueOrDefault(key, Unknown);
    internal Model Value => Optional ? Element ?? Unknown : this;
    internal bool CanBeNull => Optional || Reference || Map || Element != null || Tuple || Record || Raw ||
        Encoding is "string" or "base64 string";
    internal string Label => DescribeType(0);

    private string DescribeType(int depth)
    {
        string name = Name.Split('`')[0];
        if (depth >= 16) return name;
        if (Optional) return Value.DescribeType(depth + 1) + "?";
        if (Map) return $"Map<{Key?.DescribeType(depth + 1)}, {Element?.DescribeType(depth + 1)}>";
        if (Many) return $"{name}<{Target?.DescribeType(depth + 1)}>";
        return Element == null ? name : Element.DescribeType(depth + 1) + "[]";
    }
    internal string TypeScript(Func<Model, string> describe, HashSet<string>? indexed = null)
    {
        if (Optional) return describe(Value) + " | null";
        if (Many || Reference) return ReferenceType(describe);
        if (Wide) return "bigint";
        if (Tuple) return "[" + string.Join(", ", Slots.Select(describe)) + "]";
        if (Cases.Count != 0 || Alternatives.Count != 0) return VariantType(describe);
        if (Element != null)
        {
            var item = describe(Element);
            return Map ? $"Record<string, {item}>" : $"Array<{item}>";
        }
        if (Fields.Count > 0)
        {
            string Member(string key, Model member)
            {
                string declared = describe(member);
                if (member.CanBeNull && !member.Reference && !member.Optional && !(key == KeyName))
                    declared += " | null";
                string hint = indexed?.Contains(key) == true ? ", indexed" : "";
                string label = member.Label.Replace("*/", "* /", StringComparison.Ordinal);
                return $"\n/** {label}{hint} */\n{JsonOutput.Quote(key)}: {declared}";
            }
            return "{ " + string.Join("; ", Fields.Select(pair => Member(pair.Key, pair.Value))) + " }";
        }
        return Primitive;
    }

    internal string Primitive => Wide ? "bigint" : Kind == "Enum" ? "number" : Encoding switch
    {
        "boolean" => "boolean",
        "string" or "Guid D string" or "base64 string" or "exact decimal numeric key string" => "string",
        "" or "dynamic JSON" => "unknown",
        _ => "number"
    };

    internal static Model Read(string history)
    {
        using var document = JsonDocument.Parse(history);
        Model result = Unknown;
        foreach (var entry in document.RootElement.EnumerateArray().Reverse())
        {
            var contract = entry.GetProperty("Shape").GetProperty("Contract");
            if (contract.GetProperty("Type").GetString() is "DynamicObject" or "BsonDocument" ||
                contract.GetProperty("Shape") is { ValueKind: JsonValueKind.String } scalar && scalar.ValueEquals("dynamic JSON")) continue;
            var graph = new ModelGraph(contract);
            var root = graph.Read(contract);
            if (entry.GetProperty("Shape").TryGetProperty(nameof(Alternatives), out var alternatives))
                AttachAlternatives(graph, alternatives);
            result = Merge(result, root, []);
        }
        return result;
    }

    // A projection may omit fields. Preserve compatible codecs and expose conflicting ones as JSON.
    private static Model Merge(Model current, Model older, HashSet<(Model, Model)> visited)
    {
        if (current == Unknown) return older;
        if (older == Unknown || !visited.Add((current, older))) return current;
        bool records = current.Kind is "POCO" or "FSharpRecord" && older.Kind is "POCO" or "FSharpRecord";
        if (!records && (current.Kind != older.Kind || current.Encoding != older.Encoding || current.Map != older.Map))
            return _ambiguous;
        current.KeyName ??= older.KeyName;
        current.PhysicalId |= older.PhysicalId;
        if (current.Element != null && older.Element != null)
            current.Element = Merge(current.Element, older.Element, visited);
        foreach (var pair in older.Alternatives) current.Alternatives.TryAdd(pair.Key, pair.Value);
        foreach (var pair in older.Cases) current.Cases.TryAdd(pair.Key, pair.Value);
        foreach (var (name, child) in older.Fields)
            current.Fields[name] = Merge(current.Field(name), child, visited);
        return current;
    }

    private static Model Parse(JsonElement contract, ModelGraph graph)
    {
        if (contract.TryGetProperty(nameof(Reference), out var link)) return graph.Definition(link.GetInt32());
        if (contract.TryGetProperty("GenericReference", out var generic))
        {
            var source = graph.Definition(generic.GetInt32());
            var args = contract.GetProperty("Arguments").EnumerateArray().Select(a => Parse(a, graph)).ToArray();
            return graph.Construct(source, args);
        }
        if (contract.TryGetProperty("Definition", out var number) && graph.Models.TryGetValue(number.GetInt32(), out var known))
            return known;
        if (!contract.TryGetProperty("Shape", out var shape)) return Unknown;
        string kind = contract.GetProperty("Type").GetString()!;
        var model = new Model
        {
            Name = contract.TryGetProperty(nameof(FullName), out var name) ? name.GetString()!.Split('.', '+').Last() : kind,
            Kind = kind,
            KeyName = contract.TryGetProperty(nameof(CustomId), out var keyName) ? keyName.GetString() : null,
            PhysicalId = contract.TryGetProperty(nameof(PhysicalId), out _),
            FullName = contract.GetProperty(nameof(FullName)).GetString()!,
            Many = contract.TryGetProperty("Storage", out var storage) && storage.ValueEquals("relation catalogue"),
            Flags = contract.TryGetProperty(nameof(Flags), out var flags) && flags.GetBoolean(),
            Encoding = shape.ValueKind == JsonValueKind.String ? shape.GetString()! : "",
            Map = contract.TryGetProperty("KeyEncoding", out _)
        };
        if (contract.TryGetProperty("Definition", out var definition)) graph.Models[definition.GetInt32()] = model;
        ReadShape(kind, model, shape, graph);
        model.ReadDetails(contract, graph);
        graph.RegisterTemplate(model, contract);
        return model;
    }

    private static void ReadShape(string kind, Model model, JsonElement shape, ModelGraph graph)
    {
        if (model.Tuple) model.Slots = shape.EnumerateArray().Select(item => Parse(item, graph)).ToArray();
        else if (model.Many) model.Target = Parse(shape[0], graph);
        else if (kind == "Enum" && shape.ValueKind == JsonValueKind.Object)
        {
            foreach (var pair in shape.EnumerateObject()) model.EnumNames.TryAdd(pair.Value.GetString()!, pair.Name);
        }
        else if (model.Optional || model.Map) model.Element = Parse(shape, graph);
        else if (model.Record)
        {
            if (shape.ValueKind == JsonValueKind.Object)
                foreach (var field in shape.EnumerateObject()) model.Fields.Add(field.Name, Parse(field.Value, graph));
            else if (shape.ValueKind == JsonValueKind.Array)
                foreach (var field in shape.EnumerateArray())
                {
                    var key = field.GetProperty(nameof(Name)).GetString()!;
                    if (!model.Fields.TryAdd(key, Parse(field.GetProperty("Shape"), graph))) model.Fields[key] = Unknown;
                }
        }
        else if (shape.ValueKind == JsonValueKind.Array && shape.GetArrayLength() == 1 && kind != "Enum")
            model.Element = Parse(shape[0], graph);
    }
}

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        private readonly Dictionary<string, Model> _models = new(StringComparer.Ordinal);
        private Model ModelFor(string name) => _models.GetValueOrDefault(name, Model.Unknown);

        private Model ReadModel(SoloDatabase.Data.Sqlite.SqliteConnection connection, string name)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT json(TypeInformation) FROM SoloDBCollections WHERE Name=@name";
            command.Parameters.AddWithValue("@name", name);
            var model = command.ExecuteScalar() is string history ? Model.Read(history) : Model.Unknown;
            _models[name] = model;
            return model;
        }

        private void LoadModels()
        {
            using var db = Database.Connection.Borrow();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT Name,json(TypeInformation) FROM SoloDBCollections";
            using var reader = command.ExecuteReader();
            _models.Clear();
            while (reader.Read())
                _models.Add(reader.GetString(0), reader.IsDBNull(1) ? Model.Unknown : Model.Read(reader.GetString(1)));
        }
    }
}
