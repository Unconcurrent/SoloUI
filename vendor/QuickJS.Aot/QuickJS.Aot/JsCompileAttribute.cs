namespace QuickJS.Aot;

/// <summary>Compiles constant JavaScript into static data exposed by a parameterless static partial
/// method returning ReadOnlySpan of byte. No JavaScript is executed by the generator.</summary>
[AttributeUsage(AttributeTargets.Method)]
[System.Diagnostics.Conditional("QUICKJS_KEEP_COMPILE_ATTRIBUTES")]
public sealed class JsCompileAttribute(string code) : Attribute
{
    public string Code { get; } = code;
    public string? FileName { get; set; }
    public bool Module { get; set; }
    public bool Strict { get; set; }
}

/// <summary>Compiles a JavaScript AdditionalFiles input into a static bytecode span.</summary>
[AttributeUsage(AttributeTargets.Method)]
[System.Diagnostics.Conditional("QUICKJS_KEEP_COMPILE_ATTRIBUTES")]
public sealed class JsCompileFileAttribute(string path) : Attribute
{
    public string Path { get; } = path;
    public bool Module { get; set; }
    public bool Strict { get; set; }
}
