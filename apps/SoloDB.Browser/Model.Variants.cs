using System.Text.Json;
using System.Text.Json.Nodes;

namespace SoloDB.Browser;

internal sealed partial class Model
{
    internal string FullName { get; private init; } = "";
    internal bool Flags { get; private init; }
    internal bool Many { get; private init; }
    internal bool Tuple => Kind == "Tuple";
    internal bool Record => Kind is "POCO" or "FSharpRecord" or "FSharpDU" or "FSharpDUCase";
    internal bool Sequence => !Optional && !Map && Element != null;
    internal Model[] Slots { get; private set; } = [];
    internal Model? Target { get; private set; }
    internal Model? Identity { get; private set; }
    internal Model? Key { get; private set; }
    internal Model? Underlying { get; private set; }
    internal Dictionary<string, Model> Alternatives { get; } = new(StringComparer.Ordinal);
    internal Dictionary<int, Model> Cases { get; private set; } = [];
    internal Model At(int index) => Tuple ? Slots.ElementAtOrDefault(index) ?? Unknown : Element ?? Unknown;

    internal bool IsShapeField(string name) =>
        Cases.Count != 0 && (name == "Tag" || Cases.Values.Any(c => name == "Is" + c.Name)) ||
        name == "$type" && (Cases.Count != 0 || Alternatives.Count != 0);

    internal void NormalizeCase(JsonObject item)
    {
        if (Cases.Count == 0) return;
        if (item["Tag"] is not JsonValue tag || !tag.TryGetValue<int>(out int index) || !Cases.TryGetValue(index, out var variant))
            throw new FormatException($"Select a valid {Name} case.");
        foreach (var (number, choice) in Cases)
        {
            string flag = "Is" + choice.Name;
            if (Fields.ContainsKey(flag)) item[flag] = index == number;
        }
        // The writer includes a nested CLR case name for abstract unions.
        if (Abstract)
            item["$type"] = FullName + "+" + (variant.Fields.Count == 0 ? "_" : "") + variant.Name;
    }

    internal bool Abstract { get; private set; }

    internal JsonObject ChangeShape(JsonObject? previous, Model variant, string key, JsonNode tag)
    {
        var item = new JsonObject { [key] = tag };
        if (previous != null)
        {
            var old = Resolve(previous);
            foreach (var (name, value) in previous)
                if (!IsShapeField(name) && (!old.Fields.ContainsKey(name) || variant.Fields.ContainsKey(name)))
                    item[name] = value?.DeepClone();
        }
        NormalizeCase(item);
        return item;
    }

    internal Model Resolve(JsonNode? data)
    {
        if (data is not JsonObject obj) return Value;
        if (Value.Cases.Count > 0)
        {
            if (int.TryParse(obj["Tag"]?.ToString(), out int tag)) return Value.Cases.GetValueOrDefault(tag, Unknown);
            if (Value.Cases.Count == 1) return Value.Cases.Values.First();
        }
        var name = (obj["$type"] ?? obj["$$type"])?.ToString();
        return name == null ? Value : Value.Alternatives.GetValueOrDefault(name.Split(',')[0], Value);
    }

    private void ReadDetails(JsonElement contract, ModelGraph graph)
    {
        Abstract = contract.TryGetProperty(nameof(Abstract), out var flag) && flag.GetBoolean();
        Model? Read(string key) => contract.TryGetProperty(key, out var child) ? Parse(child, graph) : null;
        Underlying = Read(nameof(Underlying));
        Key = Read(nameof(Key));
        Target ??= Read(nameof(Target));
        Identity = Read(nameof(Identity));
        if (contract.TryGetProperty("Relations", out var links))
            foreach (var pair in links.EnumerateObject()) Fields[pair.Name] = Parse(pair.Value, graph);
        if (!contract.TryGetProperty(nameof(Cases), out var cases)) return;
        foreach (var item in cases.EnumerateArray())
        {
            var variant = new Model { Name = item.GetProperty(nameof(Name)).GetString()!, Kind = "FSharpDUCase" };
            foreach (var pair in item.GetProperty(nameof(Fields)).EnumerateObject()) variant.Fields[pair.Name] = Parse(pair.Value, graph);
            Cases.Add(item.GetProperty("Tag").GetInt32(), variant);
        }
    }

    private static void AttachAlternatives(ModelGraph graph, JsonElement alternatives)
    {
        var nodes = graph.Values.ToList();
        var entries = alternatives.EnumerateArray().Select(alt =>
        {
            var contract = alt.GetProperty("Contract");
            var local = new ModelGraph(contract);
            var concrete = local.Read(contract);
            nodes.AddRange(local.Values);
            return (Owner: alt.GetProperty("For").GetString()!.Split(',')[0], Type: concrete);
        }).ToArray();
        foreach (var item in nodes)
            foreach (var (owner, type) in entries)
                if (item.FullName == owner && item.FullName != type.FullName) item.Alternatives[type.FullName] = type;
    }

    private string VariantType(Func<Model, string> describe)
    {
        if (Cases.Count != 0)
            return string.Join(" | ", Cases.Select(pair => $"({describe(pair.Value)} & {{ Tag: {pair.Key} }})"));
        var common = string.Join("; ", Fields.Select(p => JsonOutput.Quote(p.Key) + ": " + describe(p.Value)));
        return "{ " + common + " } & (" + string.Join(" | ", Alternatives.Select(pair =>
            $"({describe(pair.Value)} & {{ $type: {JsonOutput.Quote(pair.Key)} }})").Append("{ $type?: undefined }")) + ")";
    }

    private string ReferenceType(Func<Model, string> describe)
    {
        if (Kind.StartsWith("File", StringComparison.Ordinal)) return Many ? "FileRefMany" : "FileRef";
        if (Kind.StartsWith("Directory", StringComparison.Ordinal)) return Many ? "DirectoryRefMany" : "DirectoryRef";
        var target = Target ?? Unknown;
        var identity = Identity;
        return (Many ? "DBRefMany" : "DBRef") + "<" + describe(target) +
            (identity == null ? "" : ", " + describe(identity)) + ">";
    }
}
