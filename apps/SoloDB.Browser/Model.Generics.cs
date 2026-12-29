using System.Text.Json;

namespace SoloDB.Browser;

internal sealed partial class Model
{
    // References reuse a closed model. GenericReference reuses its definition
    // and supplies a new set of arguments, even for a nested construction.
    private sealed class ModelGraph
    {
        private readonly Dictionary<int, JsonElement> _definitions = [];
        private readonly Dictionary<Model, JsonElement> _templates = [];
        private readonly List<(Model Template, Model[] Arguments, Model Result)> _constructed = [];
        internal Dictionary<int, Model> Models { get; } = [];
        internal IEnumerable<Model> Values => Models.Values.Concat(_constructed.Select(c => c.Result));

        internal ModelGraph(JsonElement contract) => Index(contract);

        private void Index(JsonElement node)
        {
            if (node.ValueKind == JsonValueKind.Array)
                foreach (var item in node.EnumerateArray()) Index(item);
            if (node.ValueKind != JsonValueKind.Object) return;
            if (node.TryGetProperty("Definition", out var id) && id.ValueKind == JsonValueKind.Number)
                _definitions.Add(id.GetInt32(), node);
            foreach (var child in node.EnumerateObject()) Index(child.Value);
        }

        internal Model Definition(int id) => Models.TryGetValue(id, out var type) ? type :
            _definitions.TryGetValue(id, out var node) ? Parse(node, this) : Unknown;

        internal void RegisterTemplate(Model model, JsonElement contract)
        {
            if (contract.TryGetProperty("Arguments", out _)) _templates[model] = contract;
        }

        internal Model Read(JsonElement contract)
        {
            var root = Parse(contract, this);
            // Wait until recursive definitions have all their members before binding.
            for (int i = 0; i < _constructed.Count; i++)
            {
                var (source, args, target) = _constructed[i];
                if (!_templates.TryGetValue(source, out var template)) continue;
                _templates[target] = template;
                template.TryGetProperty("MemberSignatures", out var members);
                target.Fields = BindFields(members, source, args);
                if (!template.TryGetProperty("CaseSignatures", out var cases)) continue;
                int index = 0;
                foreach (var (tag, variant) in source.Cases)
                {
                    var specialized = variant.Copy();
                    specialized.Fields = BindFields(cases[index++], variant, args);
                    target.Cases[tag] = specialized;
                }
            }
            return root;
        }

        internal Model Construct(Model source, Model[] arguments)
        {
            if (source.Raw) return source;
            foreach (var entry in _constructed)
                if (entry.Template == source && entry.Arguments.AsSpan().SequenceEqual(arguments)) return entry.Result;
            var target = source.Copy();
            target.Fields = [];
            target.Cases = [];
            _constructed.Add((source, arguments, target));
            return target;
        }

        private Dictionary<string, Model> BindFields(JsonElement signatures, Model original, Model[] args)
        {
            var fields = new Dictionary<string, Model>(StringComparer.Ordinal);
            int index = 0;
            foreach (var (name, member) in original.Fields)
            {
                JsonElement signature = default;
                if (signatures.ValueKind == JsonValueKind.Object) signatures.TryGetProperty(name, out signature);
                if (signatures.ValueKind == JsonValueKind.Array && index < signatures.GetArrayLength()) signature = signatures[index];
                fields.Add(name, Bind(member, signature, args));
                index++;
            }
            return fields;
        }

        private Model Bind(Model member, JsonElement signature, Model[] args)
        {
            if (signature.ValueKind != JsonValueKind.Object) return member;
            if (signature.TryGetProperty("Parameter", out var parameter)) return args.ElementAtOrDefault(parameter.GetInt32()) ?? Unknown;
            if (signature.TryGetProperty("Element", out var element))
            {
                var sequence = member.Copy();
                sequence.Element = Bind(member.Element ?? Unknown, element, args);
                return sequence;
            }
            if (!signature.TryGetProperty("Arguments", out var nested) || nested.GetArrayLength() == 0) return member;
            var type = member.Copy();
            if (member.Tuple) type.Slots = member.Slots.Select((slot, i) => Bind(slot, nested[i], args)).ToArray();
            else if (member.Map)
            {
                type.Key = Bind(member.Key ?? Unknown, nested[0], args);
                type.Element = Bind(member.Element ?? Unknown, nested[1], args);
            }
            else if (member.Element != null) type.Element = Bind(member.Element, nested[0], args);
            else if (member.Target != null)
            {
                type.Target = Bind(member.Target, nested[0], args);
                if (member.Identity != null) type.Identity = Bind(member.Identity, nested[1], args);
            }
            else if (_templates.TryGetValue(member, out var template))
            {
                var parameters = template.GetProperty("Arguments");
                var actual = nested.EnumerateArray().Select((s, i) => Bind(Parse(parameters[i], this), s, args)).ToArray();
                return Construct(member, actual);
            }
            return type;
        }
    }

    private Model Copy() => (Model)MemberwiseClone();
}
