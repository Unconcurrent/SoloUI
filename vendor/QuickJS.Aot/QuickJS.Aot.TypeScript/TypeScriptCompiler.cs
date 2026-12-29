using System.Text.Json;

namespace QuickJS.Aot.TypeScript;

public sealed record TypeScriptDiagnostic(int Code, string Message, string? FileName, int? Line, int? Column);

public sealed class TypeScriptCompilationException(IReadOnlyList<TypeScriptDiagnostic> diagnostics)
    : ArgumentException(string.Join(Environment.NewLine, diagnostics.Select(item => item.Message)), "source")
{
    public IReadOnlyList<TypeScriptDiagnostic> Diagnostics { get; } = diagnostics;
}

/// <summary>Compiles one typed module against in-memory declarations on its owning thread.</summary>
public sealed class TypeScriptCompiler : IDisposable
{
    private const string CompilerResource = "QuickJS.Aot.TypeScript.compiler.";
    private readonly JsEngine engine = new();
    private readonly Dictionary<string, string> library = new(StringComparer.Ordinal);

    /// <param name="trustedCompilerBytecode">Optional QuickJS bytecode for this compiler, built with the same QuickJS version and runtime architecture.</param>
    public TypeScriptCompiler(ReadOnlySpan<byte> trustedCompilerBytecode = default)
    {
        try
        {
            using var scope = engine.OpenScope();
            if (trustedCompilerBytecode.IsEmpty)
                engine.Eval(ReadRequired(CompilerResource + "typescript.js"), "typescript.js");
            else
                engine.EvalBytecode(trustedCompilerBytecode);
            engine.SetGlobalFunction("readTypeScriptLib", call =>
            {
                var name = call.Engine.ToString(call.Arg(0));
                if (!name.StartsWith("lib.", StringComparison.Ordinal) || !name.EndsWith(".d.ts", StringComparison.Ordinal))
                    return call.Engine.Null;
                if (!library.TryGetValue(name, out var source))
                {
                    source = ReadResource(CompilerResource + name);
                    if (source is null)
                        return call.Engine.Null;
                    library.Add(name, source);
                }
                return call.Engine.From(source);
            }, 1);
            engine.Eval(ReadRequired("QuickJS.Aot.TypeScript.compile.js"), "compile.js");
        }
        catch
        {
            engine.Dispose();
            throw;
        }
    }

    public string Version => engine.EvalString("ts.version");

    /// <summary>Emits strict ES2020/CommonJS JavaScript. Declaration names are relative, case-sensitive virtual paths.</summary>
    public string Compile(string source, IReadOnlyDictionary<string, string>? declarations = null, string fileName = "main.ts")
        => Compile(source, declarations, fileName, false);

    /// <summary>Optionally return the last expression from a script executed inside a function.</summary>
    public string Compile(string source, IReadOnlyDictionary<string, string>? declarations, string fileName, bool returnLastExpression)
    {
        ArgumentNullException.ThrowIfNull(source);
        var entry = VirtualName(fileName, ".ts");
        if (entry.EndsWith(".d.ts", StringComparison.Ordinal))
            throw new ArgumentException("The entry must contain executable TypeScript.", nameof(fileName));
        using var response = CompileModules(entry, declarations, new Dictionary<string, string> { [entry] = source }, returnLastExpression);
        var name = "/" + entry[..^3] + ".js";
        return response.RootElement.GetProperty("modules").GetProperty(name).GetString()!;
    }

    /// <summary>Compiles the entry and relative imports from one virtual package.</summary>
    public IReadOnlyDictionary<string, string> CompilePackage(string entry,
        IReadOnlyDictionary<string, string> sources, IReadOnlyDictionary<string, string>? declarations = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var name = VirtualName(entry, ".ts");
        if (name.EndsWith(".d.ts", StringComparison.Ordinal) || !sources.ContainsKey(name))
            throw new ArgumentException("The entry must name an executable TypeScript file in the package.", nameof(entry));
        using var response = CompileModules(name, declarations, sources);
        return response.RootElement.GetProperty("modules").EnumerateObject().ToDictionary(
            module => module.Name[1..], module => module.Value.GetString()!, StringComparer.Ordinal);
    }

    /// <summary>Queries the editor language service without emitting or evaluating the supplied module.
    /// The caller disposes the classification, symbol, signature, diagnostic and completion response.</summary>
    public JsonDocument Analyze(string source, int caret, bool complete, IReadOnlyDictionary<string, string> declarations,
        string fileName = "main.ts")
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(caret);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(caret, source.Length);
        using var scope = engine.OpenScope();
        var files = engine.NewObject();
        foreach (var (name, contents) in declarations)
            engine.SetProperty(files, "/" + VirtualName(name, ".d.ts"), contents);
        var result = engine.Call(engine.Eval("inspectTypeScript"), null,
            "/" + VirtualName(fileName, ".ts"), source, caret, complete, files);
        return JsonDocument.Parse(engine.ToString(result));
    }

    private JsonDocument CompileModules(string entry, IReadOnlyDictionary<string, string>? declarations,
        IReadOnlyDictionary<string, string> sources, bool returnLastExpression = false)
    {
        using var scope = engine.OpenScope();
        var files = engine.NewObject();
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (declarations is not null)
            foreach (var (name, contents) in declarations)
            {
                var path = VirtualName(name, ".d.ts");
                if (!names.Add(path))
                    throw new ArgumentException($"Duplicate declaration path: {path}.", nameof(declarations));
                ArgumentNullException.ThrowIfNull(contents);
                engine.SetProperty(files, "/" + path, contents);
            }
        var modules = engine.NewObject();
        foreach (var (name, source) in sources)
        {
            var extension = Path.GetExtension(name);
            if (extension is not (".ts" or ".js")) throw new ArgumentException($"Unsupported module source: {name}.", nameof(sources));
            var path = VirtualName(name, extension);
            if (!names.Add(path)) throw new ArgumentException($"Duplicate source path: {path}.", nameof(sources));
            ArgumentNullException.ThrowIfNull(source);
            engine.SetProperty(modules, "/" + path, source);
        }
        var result = engine.Call("compileTypeScriptPackageJson", static (js, value) => js.ToString(value), [modules, entry, files, returnLastExpression]);
        var response = JsonDocument.Parse(result.GetAwaiter().GetResult());
        if (response.RootElement.TryGetProperty("modules", out _)) return response;
        using (response) throw CompilationFailure(response);
    }

    private static Exception CompilationFailure(JsonDocument response)
    {
        var errors = response.RootElement.GetProperty("errors").EnumerateArray()
            .Select(item => new TypeScriptDiagnostic(
                item.GetProperty("code").GetInt32(), item.GetProperty("message").GetString()!,
                item.GetProperty("file").GetString(), Position(item, "line"), Position(item, "column")))
            .ToArray();
        if (errors.Length == 0)
            return new InvalidOperationException("TypeScript produced no JavaScript.");
        return new TypeScriptCompilationException(Array.AsReadOnly(errors));
    }

    /// <summary>Creates a trusted bytecode cache using the current runtime's QuickJS library.</summary>
    public static byte[] CreateCompilerBytecode()
    {
        using var engine = new JsEngine();
        return engine.Compile(ReadRequired(CompilerResource + "typescript.js"), "typescript.js");
    }

    public void Dispose() => engine.Dispose();

    private static int? Position(JsonElement item, string property) =>
        item.GetProperty(property).ValueKind == JsonValueKind.Number ? item.GetProperty(property).GetInt32() : null;

    private static string VirtualName(string name, string suffix)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var path = name.Replace('\\', '/');
        if (!path.EndsWith(suffix, StringComparison.Ordinal) ||
            path.Contains(':') || path.Contains('\0') || path.Split('/').Any(part => part is "" or "." or ".."))
            throw new ArgumentException($"Expected a relative virtual {suffix} path: {name}.", nameof(name));
        return path;
    }

    private static string ReadRequired(string name) =>
        ReadResource(name) ?? throw new InvalidOperationException($"Missing embedded resource: {name}.");

    private static string? ReadResource(string name)
    {
        using var stream = typeof(TypeScriptCompiler).Assembly.GetManifestResourceStream(name);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
