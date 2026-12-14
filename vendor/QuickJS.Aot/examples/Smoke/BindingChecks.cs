using QuickJS.Aot;
using QuickJS.Aot.Binding;
using QuickJS.Aot.Generated;
using QuickJS.Aot.TypeScript;

[assembly: JsExport(typeof(File))]

internal static class BindingChecks
{
    internal static void Run(JsEngine runtime, TypeScriptCompiler compiler)
    {
        using var catalog = new JsBindingCatalog(runtime, JsBindings.Modules);
        runtime.SetGlobalFunction("require", call => catalog.Require(call.Engine.ToString(call.Arg(0))), 1);
        runtime.SetGlobal("fixturePath", Environment.ProcessPath!);

        if (runtime.EvalInt32("+(typeof Object.getOwnPropertyDescriptor(require('dotnet:System.IO'), 'File').get === 'function')") != 1)
            throw new InvalidOperationException("Import must leave the file binding lazy.");

        var declarations = JsBindings.Modules.ToDictionary(
            module => module.Name.Replace(':', '/') + ".d.ts",
            module => AsAmbient(module.Name, module.Declarations));
        declarations.Add("dotnet.d.ts", AsAmbient("dotnet", JsBindingCatalog.InspectionDeclarations));
        declarations.Add("fixture.d.ts", "declare const fixturePath: string;");

        var source = compiler.Compile("""
            import { File } from "dotnet:System.IO";
            import { members } from "dotnet";
            const exists = members("dotnet:System.IO", "File").find(member => member.name === "Exists");
            export const found = File.Exists(fixturePath) && !File.Exists(null);
            export const signature = exists?.signatures[0];
            """, declarations, "binding.ts");
        runtime.Eval(source, "binding.js");
        if (runtime.EvalInt32("+exports.found") != 1 ||
            runtime.EvalInt32("+(exports.signature === 'Exists(path: string | null): boolean')") != 1 ||
            runtime.EvalInt32("+(require('dotnet:System.IO').File === require('dotnet:System.IO').File)") != 1)
            throw new InvalidOperationException("Expected the native result, the matching signature, and stable lazy identity.");

        try
        {
            compiler.Compile("import { File } from 'dotnet:System.IO'; File.Exists(42);", declarations, "binding-invalid.ts");
            throw new InvalidOperationException("TypeScript must reject an integer file path.");
        }
        catch (TypeScriptCompilationException error) when (error.Diagnostics is [{ Code: 2345 }]) { }

        try
        {
            runtime.Eval("require('dotnet:System.IO').File.Exists(42)");
            throw new InvalidOperationException("JavaScript must reject an integer file path.");
        }
        catch (JsException error) when (error.Name == "TypeError") { }

        Console.WriteLine("Generated File.Exists executed, agreed with TypeScript and the live inspector, and stayed lazy.");
    }

    private static string AsAmbient(string name, string declarations) =>
        $"declare module \"{name}\" {{\n{declarations}\n}}";
}
