namespace SoloDB.Browser;

internal sealed partial class BrowserSession
{
    private sealed partial class Runtime
    {
        internal string Declarations() => CurrentDeclarations()["solodb.d.ts"];

        private Dictionary<string, string> BuildDeclarations()
        {
            var globals = new List<string>();
            var collectionTypes = new Dictionary<string, string>(StringComparer.Ordinal);
            var typeDeclarations = new List<string>();
            var lookups = new List<string>();
            var aliases = new Dictionary<Model, string>();
            var inline = new HashSet<Model>();
            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            Model? root = null;
            string collectionName = "";
            HashSet<string> indexed = [];
            using var connection = Database.Connection.Borrow();
            string Describe(Model model)
            {
                if (model == Model.Unknown) return "unknown";
                if (aliases.TryGetValue(model, out var known)) return known;
                if (model.Element != null && inline.Add(model))
                {
                    try { return model.TypeScript(Describe); }
                    finally { inline.Remove(model); }
                }
                if (!model.Tuple && !model.Record && model.Element == null && model.Fields.Count == 0) return model.TypeScript(Describe);
                var name = root == model && TypeScriptIdentifier(collectionName) ? collectionName : model.Name;
                var stem = TypeScriptIdentifier(name) ? name + "Row" : "StoredRow";
                var alias = stem;
                for (int i = 2; !usedNames.Add(alias); i++) alias = stem + i.ToString(Invariant);
                aliases.Add(model, alias);
                typeDeclarations.Add($"type {alias} = {model.TypeScript(Describe, root == model ? indexed : null)};");
                return alias;
            }
            foreach (var name in Collections())
            {
                var model = ModelFor(name);
                DescribeRelations(connection, name);
                root = model;
                collectionName = name;
                if (model.Fields.Count > 0)
                {
                    indexed = ReadIndexes(connection, name, model, [.. model.Fields.Keys])
                        .Select(index => index.SortKey).OfType<string>().ToHashSet(StringComparer.Ordinal);
                    if (!model.CustomId) indexed.Add("Id");
                }
                var typeName = Describe(model);
                if (model.Fields.Count != 0 && !model.Fields.ContainsKey("Id"))
                    typeName += " & { Id: bigint }";
                if (model.KeyName is { } key) typeName += $" & Keyed<{JsonOutput.Quote(key)}>";
                collectionTypes[name] = typeName;
                lookups.Add($"GetCollection(name: {JsonOutput.Quote(name)}): ISoloDBCollection<{typeName}>;");
                if (!IsNamedGlobal(name)) continue;
                globals.Add($"const {name}: ISoloDBCollection<{typeName}>;");
            }

            var source = "declare global {\n" + string.Join("\n", typeDeclarations.Concat(globals)) +
                "\ninterface ISoloDB {\n" +
                string.Join("\n", lookups) + "\n}\n" +
                "const db: ISoloDB" + CollectionRole("db") + ";\n" +
                "const console: { log(...args: unknown[]): void }" + CollectionRole("console") + ";\n" +
                _api + "\n}\nexport {};\n";
            string CollectionRole(string name) => collectionTypes.TryGetValue(name, out var model) ? $" & ISoloDBCollection<{model}>" : "";
            return new(StringComparer.Ordinal) { ["solodb.d.ts"] = source };
        }

        private static bool TypeScriptIdentifier(string value) => value.Length != 0
            && !_typeScriptKeywords.Contains(value)
            && (char.IsLetter(value[0]) || value[0] is '_' or '$')
            && value.Skip(1).All(character => char.IsLetterOrDigit(character) || character is '_' or '$');

        private static readonly HashSet<string> _typeScriptKeywords = new(StringComparer.Ordinal)
        {
            "await", "break", "case", "catch", "class", "const", "continue", "debugger", "default", "delete",
            "do", "else", "enum", "export", "extends", "false", "finally", "for", "function", "if", "import",
            "in", "instanceof", "new", "null", "return", "super", "switch", "this", "throw", "true", "try",
            "typeof", "var", "void", "while", "with", "yield",
        };

        internal static bool IsNamedGlobal(string name) => name is not ("db" or "console" or "module" or "exports"
            or "eval" or "arguments" or "undefined" or "NaN" or "Infinity" or "globalThis" or "implements"
            or "interface" or "let" or "package" or "private" or "protected" or "public" or "static"
            or "Array" or "ArrayBuffer" or "Atomics" or "SharedArrayBuffer" or "BigInt" or "BigInt64Array" or "BigUint64Array" or "Boolean"
            or "DataView" or "Date" or "Error" or "EvalError" or "Float32Array" or "Float64Array" or "Function"
            or "Int8Array" or "Int16Array" or "Int32Array" or "Intl" or "JSON" or "Map" or "Math" or "Number"
            or "Object" or "Promise" or "Proxy" or "RangeError" or "ReferenceError" or "Reflect" or "RegExp"
            or "Set" or "String" or "Symbol" or "SyntaxError" or "TypeError" or "URIError" or "Uint8Array"
            or "Uint8ClampedArray" or "Uint16Array" or "Uint32Array" or "WeakMap" or "WeakSet" or "parseInt"
            or "parseFloat" or "isNaN" or "isFinite" or "encodeURI" or "encodeURIComponent" or "decodeURI"
            or "decodeURIComponent" or "escape" or "unescape" or "documentKey" or "DBRef" or "FileRef"
            or "DirectoryRef" or "DBRefMany" or "FileRefMany" or "DirectoryRefMany" or "SoloDBEventsResult" or "SearchQuery")
            && TypeScriptIdentifier(name);

        private static readonly string _api = ScriptBindings.Declarations + "\n" + Resource("solodb.d.ts");
        private static readonly string _runtimeSource = ScriptBindings.Proxies + Resource("workspace.js");

        private static string Resource(string name)
        {
            using var stream = typeof(BrowserSession).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Missing workspace resource {name}.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
