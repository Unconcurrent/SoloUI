using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace QuickJS.Aot.Generator;

public sealed partial class BindingsGenerator
{
    private static IEnumerable<INamedTypeSymbol> DiscoverViews(AttributeData? catalog)
    {
        if (catalog?.ConstructorArguments[0].Value is not INamedTypeSymbol root) yield break;
        var exclusions = catalog.NamedArguments.FirstOrDefault(item => item.Key == "Exclude").Value;
        var excluded = exclusions.Kind == TypedConstantKind.Array
            ? exclusions.Values.Select(item => (INamedTypeSymbol)item.Value!).ToArray() : [];
        foreach (var type in Types(root.ContainingAssembly.GlobalNamespace))
        {
            if (type is { TypeKind: TypeKind.Class, IsAbstract: false, IsGenericType: false, DeclaredAccessibility: Accessibility.Public } &&
                !SymbolEqualityComparer.Default.Equals(type, root) && !IsIgnored(type) && Inherits(type, root) &&
                !excluded.Any(exclusion => Inherits(type, exclusion)) &&
                type.InstanceConstructors.Any(constructor => constructor is { DeclaredAccessibility: Accessibility.Public, Parameters.Length: 0 }))
                yield return type;
        }

        static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol scope)
        {
            foreach (var symbol in scope.GetTypeMembers()) yield return symbol;
            foreach (var nested in scope.GetNamespaceMembers())
                foreach (var symbol in Types(nested)) yield return symbol;
        }

        static bool Inherits(INamedTypeSymbol? type, INamedTypeSymbol ancestor)
        {
            for (; type is not null; type = type.BaseType)
                if (SymbolEqualityComparer.Default.Equals(type, ancestor)) return true;
            return false;
        }
    }

    private static IEnumerable<IPropertySymbol> PublicProperties(ITypeSymbol type) =>
        PublicMembers<IPropertySymbol>(type).GroupBy(property => property.Name, StringComparer.Ordinal)
            .Select(group => group.First()).OrderBy(property => property.Name, StringComparer.Ordinal);

    private static IEnumerable<T> PublicMembers<T>(ITypeSymbol type) where T : class, ISymbol
    {
        for (ITypeSymbol? current = type; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
        {
            foreach (var member in current.GetMembers().OfType<T>())
                if (member.DeclaredAccessibility == Accessibility.Public && !member.IsStatic && !IsIgnored(member) &&
                    !member.GetAttributes().Any(attribute => attribute.AttributeClass?.Name is
                        "ObsoleteAttribute" or "RequiresDynamicCodeAttribute" or "RequiresUnreferencedCodeAttribute" or
                        "UnsupportedOSPlatformAttribute" or "SupportedOSPlatformAttribute"))
                    yield return member;
        }
    }

    private static IEnumerable<ViewEvent> DiscoverEvents(INamedTypeSymbol type, List<ViewProperty> properties)
    {
        foreach (var item in PublicMembers<IEventSymbol>(type).GroupBy(value => value.Name, StringComparer.Ordinal)
            .Select(group => group.First()).OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            var snapshot = item.Name.EndsWith("Changed", StringComparison.Ordinal) &&
                properties.Any(property => property.Member + "Changed" == item.Name)
                ? new[] { item.Name.Substring(0, item.Name.Length - "Changed".Length) } : [];
            if (ProjectEvent(item, snapshot) is { } projected) yield return projected;
        }
    }

    private static ViewEvent? ProjectEvent(IEventSymbol symbol, string[] snapshot)
    {
        if (symbol.Type is not INamedTypeSymbol { DelegateInvokeMethod: { } invoke } handler ||
            invoke.Parameters.Length != 2 || invoke.Parameters.Any(parameter => parameter.RefKind != RefKind.None) ||
            invoke.ReturnType.ToDisplayString() != "System.Threading.Tasks.ValueTask" ||
            !invoke.Parameters[1].Type.IsReferenceType)
            return null;
        var argumentType = invoke.Parameters[1].Type;
        var arguments = PublicProperties(argumentType).Where(property => !property.IsIndexer &&
            property.GetMethod?.DeclaredAccessibility == Accessibility.Public)
            .Select(property => (property.Name, Value: ViewValue.For(property.Type)))
            .Where(property => property.Value is not null).Select(property => new ViewArgument(property.Name, property.Value!)).ToArray();
        return new(symbol.Name, symbol.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            handler.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            argumentType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), snapshot, arguments);
    }

    private static ViewAction[][] DiscoverActions(INamedTypeSymbol type) =>
        PublicMembers<IMethodSymbol>(type).Where(method =>
            method.MethodKind == MethodKind.Ordinary && !method.IsGenericMethod && !method.IsVararg && method.RefKind == RefKind.None &&
            method.Name is not ("Dispose" or "Measure" or "Arrange") &&
            !method.Parameters.Any(parameter => parameter.RefKind != RefKind.None || parameter.IsParams))
        .SelectMany(ProjectActions)
        .GroupBy(action => action.Name, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal)
        .Select(group => group.GroupBy(action => action.Signature, StringComparer.Ordinal).Select(available => available.First())
            .OrderBy(action => action.Arguments.Length).ToArray()).ToArray();

    private static IEnumerable<ViewAction> ProjectActions(IMethodSymbol method)
    {
        var resultType = method.ReturnType;
        bool awaits = resultType is INamedTypeSymbol named && named.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks" &&
            named.Name is "Task" or "ValueTask";
        var valueType = awaits ? ((INamedTypeSymbol)resultType).TypeArguments.FirstOrDefault() : resultType;
        bool nativeResult = valueType is INamedTypeSymbol namedResult && namedResult.Name == "Result" &&
            namedResult.ContainingNamespace.ToDisplayString() == "SoloUI" && namedResult.Arity is 1 or 2;
        if (nativeResult)
        {
            var typed = (INamedTypeSymbol)valueType!;
            valueType = typed.Arity == 2 ? typed.TypeArguments[0] : null;
        }
        bool isVoid = valueType is null || valueType.SpecialType == SpecialType.System_Void;
        var result = isVoid ? null : ViewValue.For(valueType!);
        if (!isVoid && result is null) yield break;
        int required = method.Parameters.Count(parameter => !parameter.IsOptional);
        int supported = 0;
        var parts = new List<ViewArgument>();
        foreach (var parameter in method.Parameters)
        {
            if (ViewValue.For(parameter.Type) is not { } value) break;
            string name = SyntaxFacts.GetKeywordKind(parameter.Name) == SyntaxKind.None ? parameter.Name : $"argument{supported}";
            parts.Add(new(name, value));
            supported++;
        }
        for (int count = required; count <= supported; count++)
        {
            var arguments = parts.Take(count).ToArray();
            string signature = $"{Lower(method.Name)}({string.Join(", ", arguments.Select(arg => $"{arg.Member}: {arg.Value.Script}"))}): " +
                $"Promise<Result<{result?.Script ?? "void"}>>";
            yield return new(method.Name, method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                arguments, result, awaits, nativeResult, signature);
        }
    }

    private static void EmitAction(StringBuilder source, ViewAction[] group)
    {
        string name = Lower(group[0].Name);
        bool asynchronously = group.Any(action => action.Awaits);
        source.AppendLine($"                new({Literal(name)}, static {(asynchronously ? "async " : "")}(owner, args) =>");
        source.AppendLine("                {");
        foreach (var action in group)
        {
            int length = action.Arguments.Length;
            source.Append($"                    if (args.GetArrayLength() == {length}");
            for (int i = 0; i < length; i++) source.Append($" && ({action.Arguments[i].Value.Matches($"args[{i}]")})");
            source.AppendLine(")").AppendLine("                    {");
            string arguments = string.Join(", ", action.Arguments.Select((arg, i) => arg.Value.Read($"args[{i}]")));
            string invocation = $"{(action.Awaits ? "await " : "")}(({action.Owner})owner).@{action.Name}({arguments})";
            if (action.NativeResult)
            {
                source.AppendLine($"                        var outcome = {invocation};");
                const string failure = "JsViewValues.Failure(outcome.Error!.Message)";
                source.AppendLine($"                        if (!outcome.IsSuccess) return {(asynchronously ? failure : $"new ValueTask<string>({failure})")};");
                invocation = "outcome.Value";
            }
            string result;
            if (action.Result is { } value)
                result = $"JsViewValues.SuccessWith({invocation}, static (w, value) => {{ {value.Write("value")} }})";
            else
            {
                if (!action.NativeResult) source.AppendLine($"                        {invocation};");
                result = "JsViewValues.Success";
            }
            source.AppendLine($"                        return {(asynchronously ? result : $"new ValueTask<string>({result})")};");
            source.AppendLine("                    }");
        }
        source.AppendLine($"                    throw new ArgumentException({Literal($"No overload of {name} matches these arguments.")});");
        source.AppendLine("                }),");
    }

    private sealed class ViewArgument(string member, ViewValue value)
    {
        internal string Member { get; } = member;
        internal ViewValue Value { get; } = value;
    }

    private sealed class ViewEvent(string name, string owner, string delegateType, string argumentType, string[] snapshot, ViewArgument[] arguments)
    {
        internal string Name { get; } = name;
        internal string Owner { get; } = owner;
        internal string DelegateType { get; } = delegateType;
        internal string ArgumentType { get; } = argumentType;
        internal string[] Snapshot { get; } = snapshot;
        internal ViewArgument[] Arguments { get; } = arguments;
    }

    private sealed class ViewAction(string name, string owner, ViewArgument[] arguments, ViewValue? result, bool awaits,
        bool nativeResult, string signature)
    {
        internal string Name { get; } = name;
        internal string Owner { get; } = owner;
        internal ViewArgument[] Arguments { get; } = arguments;
        internal ViewValue? Result { get; } = result;
        internal bool Awaits { get; } = awaits;
        internal bool NativeResult { get; } = nativeResult;
        internal string Signature { get; } = signature;
    }
}
