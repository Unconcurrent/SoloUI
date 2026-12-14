# QuickJS.Aot

.NET 10 libraries for running JavaScript and compiling TypeScript inside [QuickJS-ng](https://github.com/quickjs-ng/quickjs). The core includes managed bindings, the native C shim, and matching native libraries for Linux x64, Linux ARM hard-float, macOS ARM64 and Windows x64. The TypeScript companion embeds the compiler and its standard declarations.

## Build and run

```sh
dotnet build QuickJS.Aot -c Release
dotnet run -c Release --project examples/Smoke
dotnet run -c Release --project examples/Smoke -- --bytecode
```

The TypeScript project embeds the checked-in TypeScript 5.9.3 compiler and declarations from `vendor/typescript/`. Build and run with .NET alone. Use `-p:TypeScriptDirectory=/path/to/typescript` to test a different local compiler distribution.

When upgrading TypeScript, update the pinned npm package and lockfile, then run `npm ci` once. Copy `lib/typescript.js`, `lib/lib*.d.ts`, `LICENSE.txt` and `ThirdPartyNoticeText.txt` from `node_modules/typescript` into `vendor/typescript/` with the same layout. Remove any declarations that the new version no longer ships. The project embeds and packages these files directly.

Reference `QuickJS.Aot/QuickJS.Aot.csproj` for JavaScript, or `QuickJS.Aot.TypeScript/QuickJS.Aot.TypeScript.csproj` for both. Prebuilt native files are copied into the application's runtime directories. A direct project reference in a Native AOT executable also needs the included targets imported from that executable:

```xml
<Import Project="../QuickJS.Aot/QuickJS.Aot.targets" />
```

The relative path depends on the checkout layout. The targets statically link the matching native archive. A NuGet package made with `dotnet pack` supplies the targets automatically, including when the TypeScript package brings in the core transitively.

## Compile TypeScript

```csharp
using QuickJS.Aot;
using QuickJS.Aot.TypeScript;

using var compiler = new TypeScriptCompiler();
var js = compiler.Compile(
    "export const total: number = hostTotal(20, 22);",
    new Dictionary<string, string>
    {
        ["host.d.ts"] = "declare function hostTotal(left: number, right: number): number;"
    });

using var runtime = new JsEngine();
using var scope = runtime.OpenScope();
runtime.SetGlobal("exports", runtime.NewObject());
runtime.SetGlobalFunction("hostTotal", call => call.Engine.From(
    call.Engine.ToInt32(call.Arg(0)) + call.Engine.ToInt32(call.Arg(1))), 2);
runtime.Eval(js, "main.js");
Console.WriteLine(runtime.EvalInt32("exports.total"));
```

The compiler checks types in strict mode against ES2020 and emits CommonJS. Use `Compile` for a single entry or `CompilePackage` to emit the entry and its relative imports from a virtual source tree. Diagnostics include the TypeScript code and, where available, the filename and one-based line and column. Declarations describe host capabilities. The execution host supplies those bindings and resolves runtime imports.

Use an engine or compiler on the thread that created it. Use scopes for raw JavaScript values. Retain values beyond a scope with a root and dispose it when its owner releases it. An optional compiler bytecode cache can be created with `TypeScriptCompiler.CreateCompilerBytecode()` and supplied to the constructor. Rebuild the cache when the bundled compiler, QuickJS build, or runtime architecture changes.

## Generate .NET bindings

Reference `QuickJS.Aot.Generator` as an analyzer and select a type with an assembly export declaration.

```xml
<ProjectReference Include="../QuickJS.Aot.Generator/QuickJS.Aot.Generator.csproj"
                  OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
```

```csharp
[assembly: QuickJS.Aot.JsExport(typeof(System.IO.File))]
```

The generator creates `QuickJS.Aot.Generated.JsBindings.Modules`. Each module contains plain external-module TypeScript declarations, introspection signatures, and direct C# call stubs from the same supported members. Give those modules and the current engine to `JsBindingCatalog`. Use `catalog.Require(name)` from the host's module loader. The catalog creates a namespace on first load and binds an exported type on first access. The `dotnet` inspection module lists namespaces, types and member signatures without loading their bindings. The smoke example compiles and runs `File.Exists` and inspects its generated signature.

The generator currently projects assembly-exported static types and ordinary public static methods with required `string`, `bool` or `int` parameters and `string`, `bool`, `int` or `void` results. It retains string nullability and avoids platform-specific, obsolete and dynamic-code methods in that projection. Namespace exports, instance members, events and asynchronous method generation have separate adapter work.

## Native maintenance

QuickJS-ng is pinned to 0.16.2. The native libraries include both QuickJS-ng and the pointer-based shim used by the managed binding. Use the same shim and upstream version for static and shared builds.

- Linux x64 uses `bash QuickJS.Aot/native/build.sh linux-x64`. The shipped x64 shared library uses Ubuntu glibc, and both supplied Linux shared libraries require glibc 2.38 or later. The Linux ARM build takes a matching ARM hard-float sysroot through `SYSROOT`.
- Windows x64 uses `XWIN_ROOT=/path/to/xwin bash QuickJS.Aot/native/build-windows.sh`. This builds the MSVC archive and DLL with LLVM against the Windows CRT and SDK supplied by cargo-xwin.
- Both scripts accept `QJS_SRC` to use a prepared upstream source tree. The .NET builds use the checked-in native binaries.

## Licenses

The managed wrapper, generator, TypeScript integration and C shim use the [MIT license](LICENSE).
The native binaries include [QuickJS-ng](licenses/QuickJS-ng.txt). The embedded compiler and declarations retain
the [TypeScript license](vendor/typescript/LICENSE.txt) and [third-party notices](vendor/typescript/ThirdPartyNoticeText.txt).
