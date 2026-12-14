using QuickJS.Aot;
using QuickJS.Aot.TypeScript;

var bytecode = args.Contains("--bytecode", StringComparer.Ordinal)
    ? TypeScriptCompiler.CreateCompilerBytecode()
    : [];
using var compiler = new TypeScriptCompiler(bytecode);
using var engine = new JsEngine();
using var scope = engine.OpenScope();

var declarations = new Dictionary<string, string>
{
    ["types/host.d.ts"] = "export type Pair = readonly [number, number];",
    ["host.d.ts"] = "declare function hostAdd(left: number, right: number): number;"
};
const string source = """
    import type { Pair } from "../types/host";
    const values: Pair = [19, 23];
    export const answer = hostAdd(...values);
    """;
var javascript = compiler.Compile(source, declarations, "scripts/main.ts");
engine.SetGlobal("exports", engine.NewObject());
engine.SetGlobalFunction("hostAdd", call =>
    call.Engine.From(call.Engine.ToInt32(call.Arg(0)) + call.Engine.ToInt32(call.Arg(1))), 2);
engine.Eval(javascript, "scripts/main.js");
if (engine.EvalInt32("exports.answer") != 42)
    throw new InvalidOperationException("Expected 42 from the embedded host callback.");

try
{
    compiler.Compile("const value: number = 'wrong';", fileName: "broken.ts");
    throw new InvalidOperationException("Expected TypeScript to refuse the invalid assignment.");
}
catch (TypeScriptCompilationException error) when (
    error.Diagnostics is [{ Code: 2322, FileName: "broken.ts", Line: 1, Column: > 0 }])
{
}

Console.WriteLine($"QuickJS {JsEngine.Version}, TypeScript {compiler.Version}, answer 42 and positioned error verified.");
BindingChecks.Run(engine, compiler);

var modules = compiler.CompilePackage("index.ts", new Dictionary<string, string>
{
    ["index.ts"] = "import { total } from './lib/answer'; export const answer = total;",
    ["lib/answer.ts"] = "export const total = 42;",
    ["unused.ts"] = "const wrong: number = 'not imported';",
});
if (modules.Count != 2 || !modules.ContainsKey("index.js") || !modules.ContainsKey("lib/answer.js"))
    throw new InvalidOperationException("The package must emit its entry and reachable relative modules.");
