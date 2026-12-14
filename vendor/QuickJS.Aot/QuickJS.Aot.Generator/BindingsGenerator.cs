using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace QuickJS.Aot.Generator;

[Generator(LanguageNames.CSharp)]
public sealed partial class BindingsGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.CompilationProvider, Generate);

    private static void Generate(SourceProductionContext context, Compilation compilation)
    {
        var export = compilation.GetTypeByMetadataName("QuickJS.Aot.JsExportAttribute");
        if (export is null) return;
        var definitions = compilation.Assembly.GetAttributes()
            .Where(attribute => SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, export))
            .Where(attribute => attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Value is INamedTypeSymbol)
            .Select(attribute => (Type: (INamedTypeSymbol)attribute.ConstructorArguments[0].Value!, Attribute: attribute))
            .Where(item => item.Type is { DeclaredAccessibility: Accessibility.Public, IsGenericType: false } && !IsIgnored(item.Type))
            .ToArray();
        var names = new Dictionary<ITypeSymbol, string>(SymbolEqualityComparer.Default);
        foreach (var (type, attribute) in definitions) names.Add(type, GetName(attribute, "Name") ?? type.Name);
        var types = definitions.Select(item => ProjectType(item.Type, item.Attribute, names))
            .OrderBy(type => type.Module, StringComparer.Ordinal).ThenBy(type => type.Name, StringComparer.Ordinal).ToArray();
        if (types.Length != 0) context.AddSource("JsBindings.g.cs", Emit(types));
        EmitViewBindings(context, compilation);
    }

    private static ExportedType ProjectType(INamedTypeSymbol type, AttributeData attribute, Dictionary<ITypeSymbol, string> exports)
    {
        var allowed = new HashSet<string>(GetStrings(attribute, "Members"), StringComparer.Ordinal);
        var members = type.IsStatic ? type.GetMembers() : type.GetMembers().Concat(PublicMembers<IMethodSymbol>(type))
            .Concat(PublicProperties(type)).Distinct(SymbolEqualityComparer.Default);
        var methods = members.OfType<IMethodSymbol>().Where(method =>
            (allowed.Count == 0 || allowed.Contains(method.MethodKind == MethodKind.Constructor ? "constructor" : method.Name)) &&
            (method.MethodKind == MethodKind.Ordinary || method.MethodKind == MethodKind.Constructor && !type.IsAbstract))
            .SelectMany(method => ProjectMethod(method, exports)).GroupBy(method => (method.Name, method.IsStatic))
            .Select(group => group.GroupBy(method => method.Signature, StringComparer.Ordinal).Select(signature => signature.First())
                .OrderBy(method => method.Arguments.Length).ThenBy(method => method.Arguments.Sum(arg => arg.Type.Rank)).ToArray())
            .OrderBy(group => group[0].Name, StringComparer.Ordinal).ToArray();
        var properties = members.OfType<IPropertySymbol>().Where(property => property is
                { DeclaredAccessibility: Accessibility.Public, IsIndexer: false, GetMethod.DeclaredAccessibility: Accessibility.Public } &&
                !IsIgnored(property) && IsPortable(property) && (allowed.Count == 0 || allowed.Contains(property.Name)))
            .GroupBy(property => (property.Name, property.IsStatic)).Select(group => group.First())
            .Select(property => (Property: property, Type: ProjectValue(property.Type, exports)))
            .Where(item => item.Type is not null)
            .Select(item => new ExportedProperty(item.Property.Name, item.Property.IsStatic, item.Type!,
                item.Property.SetMethod is { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false }))
            .OrderBy(property => property.Name, StringComparer.Ordinal).ToArray();
        return new($"dotnet:{type.ContainingNamespace}", exports[type], ManagedName(type), type.IsStatic, methods, properties);
    }

    private static bool IsPortable(ISymbol member) => !member.GetAttributes().Any(attribute => attribute.AttributeClass?.Name is
        "ObsoleteAttribute" or "RequiresDynamicCodeAttribute" or "RequiresUnreferencedCodeAttribute"
        or "SupportedOSPlatformAttribute" or "UnsupportedOSPlatformAttribute" or "ObsoletedOSPlatformAttribute");

    private static IEnumerable<ExportedMethod> ProjectMethod(IMethodSymbol method, Dictionary<ITypeSymbol, string> exports)
    {
        if (method.DeclaredAccessibility != Accessibility.Public || method.IsGenericMethod || method.RefKind != RefKind.None ||
            method.IsVararg || IsIgnored(method) || !IsPortable(method) ||
            method.Parameters.Any(parameter => parameter.RefKind != RefKind.None || parameter.IsParams))
            yield break;

        bool constructor = method.MethodKind == MethodKind.Constructor;
        var returnType = method.ReturnType;
        string? task = null;
        if (returnType is INamedTypeSymbol named && named.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks" &&
            named.Name is "Task" or "ValueTask")
        {
            task = named.Name;
            if (named.TypeArguments.Length > 0) returnType = named.TypeArguments[0];
            else task += "Void";
        }
        var result = task?.EndsWith("Void", StringComparison.Ordinal) == true
            ? new BoundValue("void", "", "", "") : ProjectValue(returnType, exports);
        if (result is null) yield break;

        var parameters = method.Parameters;
        bool cancellation = parameters.Length != 0 &&
            parameters[parameters.Length - 1].Type.ToDisplayString() == "System.Threading.CancellationToken";
        int limit = parameters.Length - (cancellation ? 1 : 0);
        var arguments = new List<ExportedArgument>();
        for (int index = 0; index < limit; index++)
        {
            var parameter = parameters[index];
            if (ProjectValue(parameter.Type, exports) is not { } value) yield break;
            var name = SyntaxFacts.GetKeywordKind(parameter.Name) == SyntaxKind.None ? parameter.Name : $"argument{index}";
            arguments.Add(new(name, value));
        }
        string nameOnJs = constructor ? "constructor" : method.Name;
        // Address the exact native overload. Optional values come from the .NET declaration.
        int required = parameters.Take(limit).Count(parameter => !parameter.IsOptional);
        for (int count = required; count <= limit; count++)
        {
            var visible = arguments.Take(count).ToArray();
            var defaults = parameters.Skip(count).Take(limit - count)
                .Select(parameter => $"@{parameter.Name}: ({ManagedName(parameter.Type)}){DefaultValue(parameter)}");
            string extra = string.Join(", ", cancellation
                ? defaults.Append($"@{parameters[parameters.Length - 1].Name}: engine.Options.BindingCancellation") : defaults);
            var args = string.Join(", ", visible.Select(item => $"{item.Name}: {item.Type.TypeScript}"));
            var signature = constructor ? $"constructor({args})" :
                $"{nameOnJs}({args}): {(task is null ? result.TypeScript : $"Promise<{result.TypeScript}>")}";
            yield return new(nameOnJs, method.IsStatic, constructor, visible, result, task, extra, signature);
        }
    }

    private static string DefaultValue(IParameterSymbol parameter)
    {
        var value = parameter.ExplicitDefaultValue;
        return value is null ? "default" : Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatPrimitive(value, true, false);
    }

    private static BoundValue? ProjectValue(ITypeSymbol type, Dictionary<ITypeSymbol, string> exports)
    {
        if (type is IArrayTypeSymbol array && array.Rank == 1)
        {
            if (array.ElementType.SpecialType == SpecialType.System_Byte)
                return new("Uint8Array", "engine.IsBytes($)", "engine.ToBytes($)", "engine.From($)");
            if (array.ElementType.SpecialType == SpecialType.System_String)
                return new("string[]", "engine.IsArray($)", "Conv.ToArray(engine, $, engine.ToString)",
                    "engine.FromArray($, engine.From)");
            return null;
        }
        if (type.SpecialType == SpecialType.System_Void) return new("void", "", "", "");
        if (type.SpecialType == SpecialType.System_Boolean)
            return new("boolean", "engine.IsBoolean($)", "engine.ToBoolean($)", "engine.From($)");
        if (type.SpecialType == SpecialType.System_Int32)
            return new("number", "Conv.MatchesInt32(engine, $)", "engine.ToInt32($)", "engine.From($)");
        if (type.SpecialType == SpecialType.System_Int64)
            return new("bigint", "engine.TypeOf($) == JsType.BigInt", "engine.ToInt64($)", "engine.FromBigInt($)");
        if (type.SpecialType is SpecialType.System_Double or SpecialType.System_Single)
            return new("number", "engine.IsNumber($)", $"({ManagedName(type)})engine.ToDouble($)", "engine.From((double)$)", rank: 1);
        if (type.SpecialType == SpecialType.System_String)
            return type.NullableAnnotation == NullableAnnotation.Annotated
                ? new("string | null", "engine.IsString($) || engine.IsNull($)", "Conv.ToStringOrNull(engine, $)", "engine.From($)")
                : new("string", "engine.IsString($)", "engine.ToString($)", "engine.From($)");
        if (type.ToDisplayString() == "System.ReadOnlyMemory<byte>")
            return new("Uint8Array", "engine.IsBytes($)", "new global::System.ReadOnlyMemory<byte>(engine.ToBytes($))",
                "engine.From($.Span)");
        if (type.TypeKind == TypeKind.Enum)
        {
            // Only primitive named enums cross the boundary, so flags and numbers retain clear overloads.
            var names = type.GetMembers().OfType<IFieldSymbol>().Where(field => field.HasConstantValue).Select(field => Literal(field.Name));
            return new(string.Join(" | ", names), $"engine.IsString($) && global::System.Enum.TryParse<{ManagedName(type)}>(engine.ToString($), out _)",
                $"global::System.Enum.Parse<{ManagedName(type)}>(engine.ToString($))", "engine.From($.ToString())");
        }
        if (exports.TryGetValue(type, out var name))
        {
            var resolved = ManagedName(type);
            var script = $"import(\"dotnet:{type.ContainingNamespace}\").{name}";
            if (type.NullableAnnotation == NullableAnnotation.Annotated)
                return new(script + " | null", $"Conv.IsHostOrNull<{resolved}>(engine, $)", $"engine.ToHostObject<{resolved}>($)",
                    $"engine.FromBound($, typeof({resolved}))");
            return new(script, $"Conv.IsHost<{resolved}>(engine, $)", $"engine.ToHostObject<{resolved}>($)!",
                $"engine.FromBound($, typeof({resolved}))");
        }
        return null;
    }

    private static string ManagedName(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static bool IsIgnored(ISymbol symbol) => symbol.GetAttributes().Any(attribute =>
        attribute.AttributeClass?.ToDisplayString() == "QuickJS.Aot.JsIgnoreAttribute");

    private static string Emit(ExportedType[] types)
    {
        var source = new StringBuilder("""
            // <auto-generated/>
            #nullable enable
            using QuickJS.Aot;
            using QuickJS.Aot.Binding;
            namespace QuickJS.Aot.Generated;
            /// <summary>Bindings generated for the types exported by this assembly.</summary>
            public static class JsBindings
            {
                /// <summary>Runtime modules and their matching TypeScript declarations.</summary>
                public static global::System.Collections.Generic.IReadOnlyList<JsBindingModule> Modules { get; } =
                [

            """);
        foreach (var module in types.GroupBy(type => type.Module))
        {
            var declarations = new StringBuilder();
            foreach (var type in module)
            {
                declarations.AppendLine(type.IsStatic ? $"export const {type.Name}: {{" : $"export class {type.Name} {{");
                if (!type.IsStatic && !type.Methods.Any(group => group[0].Constructor))
                    declarations.AppendLine("  private constructor();");
                foreach (var group in type.Methods)
                    foreach (var method in group)
                    {
                        string prefix = method.IsStatic && !type.IsStatic ? "static " : "";
                        declarations.AppendLine($"  {prefix}{method.Signature};");
                    }
                foreach (var property in type.Properties)
                    declarations.AppendLine($"  {PropertySignature(type, property)};");
                if (type.Methods.Any(group => group[0].Name == "Dispose" && group[0].Arguments.Length == 0))
                    declarations.AppendLine("  [Symbol.dispose](): void;");
                if (type.Methods.Any(group => group[0].Name == "DisposeAsync" && group[0].Arguments.Length == 0))
                    declarations.AppendLine("  [Symbol.asyncDispose](): Promise<void>;");
                declarations.AppendLine(type.IsStatic ? "};" : "}");
            }
            source.AppendLine($"        new({Literal(module.Key)}, {Literal(declarations.ToString().Replace("\r\n", "\n"))}, [");
            foreach (var type in module)
            {
                source.AppendLine($"            new({Literal(type.Name)}, [");
                foreach (var group in type.Methods.GroupBy(group => group[0].Name, StringComparer.Ordinal))
                    source.AppendLine($"                new({Literal(group.Key)}, [{string.Join(", ", group.SelectMany(methods => methods)
                        .Select(method => Literal(method.Signature)).Distinct(StringComparer.Ordinal))}]),");
                foreach (var property in type.Properties)
                    source.AppendLine($"                new({Literal(property.Name)}, [{Literal(PropertySignature(type, property))}]),");
                if (type.Methods.Any(group => group[0].Name == "Dispose" && group[0].Arguments.Length == 0))
                    source.AppendLine("                new(\"[Symbol.dispose]\", [\"[Symbol.dispose](): void\"]),");
                if (type.Methods.Any(group => group[0].Name == "DisposeAsync" && group[0].Arguments.Length == 0))
                    source.AppendLine("                new(\"[Symbol.asyncDispose]\", [\"[Symbol.asyncDispose](): Promise<void>\"]),");
                string managed = type.IsStatic ? "null" : $"typeof({type.CSharpName})";
                source.AppendLine($"            ], Create{Array.IndexOf(types, type)}, {managed}),");
            }
            source.AppendLine("        ]),");
        }
        source.AppendLine("    ];");
        for (var index = 0; index < types.Length; index++) EmitType(source, types[index], index);
        return source.AppendLine("}").ToString();
    }

    private static string PropertySignature(ExportedType type, ExportedProperty property) =>
        $"{(property.IsStatic && !type.IsStatic ? "static " : "")}{(property.Writable ? "" : "readonly ")}{property.Name}: {property.Type.TypeScript}";

    private static void EmitType(StringBuilder source, ExportedType type, int index)
    {
        source.AppendLine($"    private static JsValue Create{index}(JsEngine engine)");
        source.AppendLine("    {");
        if (type.IsStatic) source.AppendLine("        var exports = engine.NewObject();");
        else if (type.Methods.SingleOrDefault(group => group[0].Constructor) is { } constructors)
        {
            source.AppendLine($"        var cls = engine.DefineClass({Literal(type.Name)}, static call =>");
            source.AppendLine("        {");
            EmitOverloads(source, type, constructors);
            source.AppendLine($"        }}, dotnetType: typeof({type.CSharpName}));");
        }
        else source.AppendLine($"        var cls = engine.DefineClass({Literal(type.Name)}, null, dotnetType: typeof({type.CSharpName}));");
        foreach (var group in type.Methods.Where(group => !group[0].Constructor))
        {
            var name = Literal(group[0].Name);
            var length = group.Min(method => method.Arguments.Length);
            string target = type.IsStatic ? $"var function{group[0].Name} = engine.NewFunction" :
                group[0].IsStatic ? "cls.StaticMethod" : "cls.Method";
            source.AppendLine($"        {target}({name}, static call =>");
            source.AppendLine("        {");
            EmitOverloads(source, type, group);
            source.AppendLine($"        }}, {length});");
            if (type.IsStatic)
            {
                source.AppendLine($"        engine.DefineConstant(exports, {name}, function{group[0].Name});");
                source.AppendLine($"        engine.Release(function{group[0].Name});");
            }
        }
        foreach (var property in type.Properties)
        {
            string target = property.IsStatic ? type.CSharpName : $"call.ThisAs<{type.CSharpName}>()";
            string owner = $"{target}.@{property.Name}";
            string expression = property.Type.Write.Replace("$", owner);
            string setter = property.Writable
                ? $", static call => {{ var engine = call.Engine; {owner} = {property.Type.Read.Replace("$", "call.Arg(0)")}; return null; }}"
                : "";
            if (!type.IsStatic)
                source.AppendLine($"        cls.{(property.IsStatic ? "StaticProperty" : "Property")}({Literal(property.Name)}, " +
                    $"static call => {{ var engine = call.Engine; return {expression}; }}{setter});");
            else
                source.AppendLine($"        engine.SetProperty(exports, {Literal(property.Name)}, {expression});");
        }
        if (!type.IsStatic && type.Methods.Any(group => group[0].Name is "Dispose" or "DisposeAsync"))
            source.AppendLine("        engine.InstallBindingDisposal(cls);");
        source.AppendLine(type.IsStatic ? "        return exports;" : "        return engine.Retain(cls.Constructor);");
        source.AppendLine("    }");
    }

    private static void EmitOverloads(StringBuilder source, ExportedType type, ExportedMethod[] methods)
    {
        source.AppendLine("            var engine = call.Engine;");
        foreach (var method in methods)
        {
            source.Append($"            if (call.Count == {method.Arguments.Length}");
            for (var index = 0; index < method.Arguments.Length; index++)
                source.Append($" && ({method.Arguments[index].Type.Match.Replace("$", $"call.Arg({index})")})");
            source.AppendLine(")").AppendLine("            {");
            var arguments = method.Arguments.Select((item, index) => item.Type.Read.Replace("$", $"call.Arg({index})")).ToList();
            if (method.Extra.Length != 0) arguments.Add(method.Extra);
            string args = string.Join(", ", arguments);
            string target = method.IsStatic ? type.CSharpName : $"call.ThisAs<{type.CSharpName}>()";
            string call = method.Constructor ? $"new {type.CSharpName}({args})" : $"{target}.@{method.Name}({args})";
            string write = method.Result.Write.Replace("$", "value");
            if (method.Constructor)
                source.AppendLine($"                return engine.OwnBinding({call});");
            else if (!method.IsStatic && method.Arguments.Length == 0 && method.Name is "Close" or "Dispose")
                source.AppendLine($"                engine.DisposeBinding({target}); return null;");
            else if (!method.IsStatic && method.Arguments.Length == 0 && method.Name == "DisposeAsync")
                source.AppendLine($"                return engine.FromValueTask(engine.DisposeBindingAsync({target}));");
            else if (method.Task?.EndsWith("Void", StringComparison.Ordinal) == true)
                source.AppendLine($"                return Conv.FromTask(engine, {call});");
            else if (method.Task is not null)
                source.AppendLine($"                return Conv.FromTask(engine, {call}, static (engine, value) => {write});");
            else if (method.Result.TypeScript == "void")
                source.AppendLine($"                {call}; return null;");
            else
                source.AppendLine($"                var value = {call}; return {write};");
            source.AppendLine("            }");
        }
        source.AppendLine($"            throw Conv.NoOverload({Literal(type.Name + "." + methods[0].Name)}, call);");
    }

    private static string Literal(string value) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(value, quote: true);

    private sealed class BoundValue(string typeScript, string match, string read, string write, int rank = 0)
    {
        public string TypeScript { get; } = typeScript;
        public string Match { get; } = match;
        public string Read { get; } = read;
        public string Write { get; } = write;
        public int Rank => rank;
    }

    private sealed class ExportedArgument(string name, BoundValue type)
    {
        public string Name { get; } = name;
        public BoundValue Type { get; } = type;
    }

    private sealed class ExportedMethod(string name, bool isStatic, bool constructor, ExportedArgument[] arguments,
        BoundValue result, string? task, string extra, string signature)
    {
        public string Name { get; } = name;
        public bool IsStatic { get; } = isStatic;
        public bool Constructor { get; } = constructor;
        public ExportedArgument[] Arguments { get; } = arguments;
        public BoundValue Result { get; } = result;
        public string? Task { get; } = task;
        public string Extra { get; } = extra;
        public string Signature { get; } = signature;
    }

    private sealed class ExportedProperty(string name, bool isStatic, BoundValue type, bool writable)
    {
        public string Name { get; } = name;
        public bool IsStatic { get; } = isStatic;
        public BoundValue Type { get; } = type;
        public bool Writable { get; } = writable;
    }

    private sealed class ExportedType(string module, string name, string csName, bool isStatic, ExportedMethod[][] methods,
        ExportedProperty[] properties)
    {
        public string Module { get; } = module;
        public string Name { get; } = name;
        public string CSharpName { get; } = csName;
        public bool IsStatic { get; } = isStatic;
        public ExportedMethod[][] Methods { get; } = methods;
        public ExportedProperty[] Properties { get; } = properties;
    }
}
