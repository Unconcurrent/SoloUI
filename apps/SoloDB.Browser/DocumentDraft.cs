using System.Globalization;
using System.Text.Json.Nodes;

namespace SoloDB.Browser;

// The path addresses the displayed document. JSON object keys are never parsed as SQL paths.
internal sealed partial class DocumentDraft(Browse query, Document? original, Model contract)
{
    internal Browse Query => query;
    internal Model Contract => contract;
    internal Document? Original => original;
    internal JsonObject Data { get; } = original?.Values.DeepClone().AsObject() ?? new();
    internal sealed record Position(string[] Path, string Field, bool Raw);
    internal sealed record Invalid(Position Location, string Text, string Reason);
    internal Position? LastEdit { get; set; }
    internal Position Resume => Errors.Values.FirstOrDefault()?.Location ?? LastEdit ??
        new(Path, ChangedFields.FirstOrDefault() ?? "", false);
    internal Dictionary<string, Invalid> Errors { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, LinkEdit> Links { get; } = new(StringComparer.Ordinal);
    internal string[] Path { get; private set; } = [];
    internal bool Scalar => original?.Scalar ?? query.Scalar;
    internal Model Root => contract.Resolve(Data);
    internal JsonNode Container { get; private set; } = null!;
    internal Model ContainerContract { get; private set; } = Model.Unknown;
    internal Model ContainerType { get; private set; } = Model.Unknown;
    internal string Location => string.Join("", Path.Select(k => "[" + JsonOutput.Quote(k) + "]"));
    internal string Address(string key) => Location + "[" + JsonOutput.Quote(key) + "]";
    // The unit is a top-level document or relationship field; nested differences share their parent field.
    internal string[] ChangedFields => Data.Select(p => p.Key).Union(original?.Values.Select(p => p.Key) ?? [], StringComparer.Ordinal)
        .Where(key => original == null || !Same(Data, original.Values, key)).Union(Links.Keys).ToArray();
    internal bool Dirty => Errors.Count > 0 || ChangedFields.Length != 0;
    private static bool Same(JsonObject a, JsonObject b, string key) =>
        a.ContainsKey(key) == b.ContainsKey(key) && JsonNode.DeepEquals(a[key], b[key]);

    internal void Open(string[] path)
    {
        Container = Data;
        ContainerContract = contract;
        ContainerType = Root;
        int depth = 0;
        foreach (string key in path)
        {
            if (!Contains(key) || Get(key) is not (JsonObject or JsonArray)) break;
            var next = Get(key)!;
            ContainerContract = TypeAt(key).Value;
            ContainerType = ContainerContract.Resolve(next);
            Container = next;
            depth++;
        }
        Path = path[..depth];
    }

    internal bool AtRoot => ReferenceEquals(Container, Data);
    internal string[] Keys(IEnumerable<string> extra)
    {
        if (Container is JsonArray list)
            return Enumerable.Range(0, list.Count).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();
        if (AtRoot && Scalar) return ["Value"];
        var known = ContainerType.Fields.Keys.Where(k => !AtRoot || k != "Id" || contract.StoredId);
        return known.Concat(Container.AsObject().Select(p => p.Key)).Concat(AtRoot ? extra : []).Distinct(StringComparer.Ordinal).ToArray();
    }
    internal Model TypeAt(string key) => AtRoot && Scalar ? contract : Container is JsonArray
        ? ContainerType.At(Index(key)) : ContainerType.Field(key);
    private static int Index(string key) => int.Parse(key, CultureInfo.InvariantCulture);
    internal JsonNode? Get(string key) => Container is JsonArray list ? list[Index(key)] : Container[key];
    internal bool Contains(string key) => Container is JsonArray list ? int.TryParse(key, out int i) && (uint)i < list.Count :
        Container.AsObject().ContainsKey(key);

    internal void Set(string key, JsonNode? value)
    {
        if (Container is JsonArray list) list[Index(key)] = value;
        else Container[key] = value;
        ClearErrors(key);
    }

    private void ClearErrors(string key)
    {
        if (Errors.Count == 0) return;
        // Each address ends in a complete bracketed segment.
        string address = Address(key);
        foreach (var invalid in Errors.Keys.Where(k => k.StartsWith(address, StringComparison.Ordinal)).ToArray())
            Errors.Remove(invalid);
    }

    internal void Remove(string key)
    {
        if (Container is JsonArray list)
        {
            if (ContainerType.Tuple) throw new InvalidOperationException("A tuple has fixed slots.");
            // Removing an element shifts later addresses. Do not orphan another invalid input.
            if (Errors.Keys.Any(k => !k.StartsWith(Address(key), StringComparison.Ordinal))) EnsureValid();
            list.RemoveAt(Index(key));
        }
        else Container.AsObject().Remove(key);
        ClearErrors(key);
    }

    internal string Add(string name, string? after = null)
    {
        EnsureValid();
        if (Container is JsonArray list)
        {
            if (ContainerType.Tuple) throw new InvalidOperationException("A tuple has fixed slots.");
            int i = after == null ? list.Count : Index(after) + 1;
            list.Insert(i, ContainerType.At(i).Initial());
            return i.ToString(CultureInfo.InvariantCulture);
        }
        CheckNewKey(name);
        Set(name, TypeAt(name).Initial());
        return name;
    }

    private void CheckNewKey(string name, string? replacing = null)
    {
        if (name.Length == 0 || Contains(name) || AtRoot && name == "Id" && !contract.StoredId)
            throw new ArgumentException("Enter an unused field name.");
        if (ContainerType.Map)
            ContainerType.ValidateKeys(Container.AsObject().Select(p => p.Key).Where(k => k != replacing).Append(name));
    }

    internal string Rename(string key, string name)
    {
        if (Container is not JsonObject obj || ContainerType.Fields.ContainsKey(key))
            throw new InvalidOperationException("Recorded fields cannot be renamed.");
        EnsureValid();
        CheckNewKey(name, key);
        var item = obj[key];
        obj.Remove(key);
        obj[name] = item;
        return name;
    }

    internal string Move(string key, int direction)
    {
        EnsureValid();
        if (Container is not JsonArray list || ContainerType.Tuple) return key;
        int index = Index(key), destination = index + direction;
        if ((uint)destination >= list.Count) return key;
        var item = list[index];
        list.RemoveAt(index);
        list.Insert(destination, item);
        return destination.ToString(CultureInfo.InvariantCulture);
    }

    internal void EnsureValid()
    {
        if (Errors.Count > 0) throw new InvalidOperationException($"Correct the value at {Errors.Keys.First()} before continuing.");
    }

    internal DocumentEdit Edit()
    {
        EnsureValid();
        return new(query, Original, new Dictionary<string, string>()) { Body = Data.DeepClone().AsObject(), Links = new(Links) };
    }

    internal IEnumerable<string> Review()
    {
        foreach (var error in Errors) yield return $"Invalid input at {error.Key}\n{error.Value.Reason}\n{error.Value.Text}";
        foreach (var key in ChangedFields)
        {
            if (Links.TryGetValue(key, out var link))
            {
                yield return link.Review(key);
                continue;
            }
            var before = original?.Values;
            foreach (var line in Compare(key, before?[key], Data[key], before?.ContainsKey(key) == true, Data.ContainsKey(key)))
                yield return line;
        }
    }

    private static IEnumerable<string> Compare(string path, JsonNode? before, JsonNode? after, bool existed, bool exists)
    {
        if (existed == exists && JsonNode.DeepEquals(before, after)) yield break;
        if (before is JsonObject a && after is JsonObject b)
        {
            foreach (var key in a.Select(p => p.Key).Union(b.Select(p => p.Key)))
                foreach (var line in Compare(path + "[" + JsonOutput.Quote(key) + "]", a[key], b[key],
                    a.ContainsKey(key), b.ContainsKey(key)))
                    yield return line;
        }
        else if (before is JsonArray x && after is JsonArray y)
        {
            for (int i = 0; i < Math.Max(x.Count, y.Count); i++)
                foreach (var line in Compare($"{path}[{i}]", x.ElementAtOrDefault(i), y.ElementAtOrDefault(i), i < x.Count, i < y.Count))
                    yield return line;
        }
        else yield return $"{path}\nStored  {Text(before, existed)}\nDraft   {Text(after, exists)}";
        static string Text(JsonNode? value, bool present) => present ? value?.ToJsonString(_display) ?? "null" : "(absent)";
    }

    // Review is plain desktop text. Preserve readable offsets and non-ASCII values while quoting JSON strings.
    private static readonly System.Text.Json.JsonSerializerOptions _display = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}
