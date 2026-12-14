using QuickJS.Aot.TypeScript;

namespace SoloUI.Terminal.Extensions;

internal sealed class ExtensionCompilation(ExtensionPackage package, string entry)
{
    internal const string DesktopEntry = "index.ts";
    private const string _contract = "__soloterm.d.ts";

    internal static IReadOnlyDictionary<string, string> HostDeclarations { get; } = ReadHostDeclarations();

    internal string Path => package.Path;
    internal string Entry => entry;
    internal IReadOnlyDictionary<string, string> Sources { get; } = package.ReadSources();
    internal IReadOnlyDictionary<string, string> PackageDeclarations { get; } = package.ReadDeclarations();

    internal IReadOnlyDictionary<string, string> Compile(TypeScriptCompiler compiler)
    {
        var declarations = new Dictionary<string, string>(PackageDeclarations, StringComparer.Ordinal)
        {
            [_contract] = HostDeclarations[_contract],
        };
        foreach (var (name, declaration) in HostDeclarations)
        {
            if (name != _contract) declarations.Add(name, declaration);
        }
        return compiler.CompilePackage(Entry, Sources, declarations);
    }

    private static Dictionary<string, string> ReadHostDeclarations()
    {
        var declarations = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [_contract] = "/// <reference lib=\"esnext.disposable\" />\ndeclare module \"soloterm\" {\n" +
                ExtensionRuntime.ReadResource("soloterm.d.ts") + "\n}",
        };
        ExtensionBindings.AddDeclarations(declarations);
        return declarations;
    }
}
