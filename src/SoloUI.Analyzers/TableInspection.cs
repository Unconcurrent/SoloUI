using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace SoloUI.Analyzers;

internal sealed class TableInspection(INamedTypeSymbol? eventHandler, Func<IMethodSymbol, IBlockOperation?> body,
    Func<ISymbol, bool> hasInitializer, Action<Diagnostic> report)
{
    internal void Check(INamedTypeSymbol type, ISymbol member, TableConstruction.Definition definition, ISymbol? baseTable)
    {
        CheckBaseAndFactory(type, member, definition.Extend, baseTable);
        var entries = new Dictionary<string, IInvocationOperation>(StringComparer.Ordinal);
        foreach (var entry in definition.Entries) { AddEntry(entries, entry); }
        foreach (var entry in entries) { CheckEntry(type, entry.Key, entry.Value); }
        CheckCoverage(type, entries);
    }

    private void CheckBaseAndFactory(INamedTypeSymbol type, ISymbol member, IInvocationOperation call, ISymbol? baseTable)
    {
        IOperation? inherited = Argument(call, "baseTable");
        if (inherited is null || (baseTable is null ? !IsNull(inherited) : !ControlSymbols.Same(
            MetadataRules.ReferencedMember(inherited), baseTable)))
        {
            TableError(member, $"DesignInfo on '{type.Name}' must extend the nearest base type's own table");
        }
        IOperation? factory = Argument(call, "factory");
        if (factory is null || (type.IsAbstract ? !IsNull(factory) : !IsParameterlessFactory(factory, type)))
        {
            string requirement = type.IsAbstract ? "omit the factory on the abstract type"
                : "create a fresh instance with its public parameterless constructor";
            TableError(member, $"DesignInfo on '{type.Name}' must {requirement}");
        }
    }

    private bool IsParameterlessFactory(IOperation expression, INamedTypeSymbol type)
    {
        if (IsNull(expression) || !type.InstanceConstructors.Any(static constructor =>
            constructor.Parameters.IsEmpty && constructor.DeclaredAccessibility == Accessibility.Public))
        {
            return false;
        }
        var result = FactoryValue(expression);
        return result switch
        {
            IObjectCreationOperation { Constructor: { } constructor } => constructor.Parameters.IsEmpty
                && ControlSymbols.Same(constructor.ContainingType, type),
            IFieldReferenceOperation or ILocalReferenceOperation => false,
            IPropertyReferenceOperation { Property: { IsStatic: true } property } when hasInitializer(property) => false,
            { ConstantValue: { HasValue: true, Value: null } } => false,
            _ => true,
        };
    }

    private IOperation? FactoryValue(IOperation expression)
    {
        IBlockOperation? implementation = ControlSymbols.Unwrap(expression) switch
        {
            IAnonymousFunctionOperation factory => factory.Body,
            IMethodReferenceOperation method => body(method.Method),
            _ => null,
        };
        for (int depth = 0; depth < 32 && implementation is not null; depth++)
        {
            var result = StraightLineReturn(implementation);
            if (result is not IInvocationOperation { TargetMethod: { IsStatic: true } method, Arguments.Length: 0 })
            {
                return result;
            }
            implementation = body(method);
        }
        return null;
    }

    private static IOperation? StraightLineReturn(IBlockOperation implementation)
    {
        var locals = new Dictionary<ILocalSymbol, IOperation>(SymbolEqualityComparer.Default);
        foreach (var operation in implementation.Operations)
        {
            if (operation is IReturnOperation { ReturnedValue: { } result }) { return ResolveLocal(result, locals); }
            if (operation is not IVariableDeclarationGroupOperation declaration) { return null; }
            foreach (var variable in declaration.Declarations.SelectMany(static group => group.Declarators))
            {
                if (variable.Initializer is not { Value: { } value }) { return null; }
                locals.Add(variable.Symbol, ResolveLocal(value, locals));
            }
        }
        return null;
    }

    private static IOperation ResolveLocal(IOperation expression, Dictionary<ILocalSymbol, IOperation> locals) =>
        ControlSymbols.Unwrap(expression) is ILocalReferenceOperation local && locals.TryGetValue(local.Local, out var value)
            ? value : ControlSymbols.Unwrap(expression);

    private void AddEntry(Dictionary<string, IInvocationOperation> entries, IInvocationOperation call)
    {
        if (Argument(call, "name")?.ConstantValue is not { HasValue: true, Value: string name } || string.IsNullOrWhiteSpace(name))
        {
            MemberError(call.Syntax.GetLocation(), "Use the actual member's constant name in the design table");
            return;
        }
        if (entries.ContainsKey(name))
        {
            MemberError(call.Syntax.GetLocation(), $"Declare '{name}' only once in this design table");
            return;
        }
        entries.Add(name, call);
    }

    private void CheckEntry(INamedTypeSymbol type, string name, IInvocationOperation call)
    {
        string kind = call.TargetMethod.Name;
        ISymbol? member = FindMember(type, name);
        bool correctKind = kind switch
        {
            "CodeOnly" => member is not null && Argument(call, "reason")?.ConstantValue
                is { HasValue: true, Value: string reason } && !string.IsNullOrWhiteSpace(reason),
            "Event" => member is IEventSymbol @event && EventTypeMatches(@event, call),
            "PaintEvent" => member is IEventSymbol paint && call.TargetMethod.Parameters[1].Type is INamedTypeSymbol adapter
                && ControlSymbols.Same(paint.Type, adapter.TypeArguments[1]),
            "Value" or "RevisionedValue" or "Slot" or "Reference" => member is IPropertySymbol property
                && ControlSymbols.Same(property.Type, call.TargetMethod.TypeArguments.FirstOrDefault()),
            "Collection" => member is IPropertySymbol,
            _ => false,
        };
        if (!correctKind)
        {
            MemberError(call.Syntax.GetLocation(),
                $"Describe the actual public member '{name}' with its type or a specific code-only reason");
            return;
        }
        if (member is not null) { DesignAdapters.Check(call, kind, member, MemberError); }
    }

    private bool EventTypeMatches(IEventSymbol @event, IInvocationOperation call) =>
        @event.Type is INamedTypeSymbol type && type.TypeArguments.Length == 1
        && ControlSymbols.Same(type.OriginalDefinition, eventHandler)
        && ControlSymbols.Same(type.TypeArguments[0], call.TargetMethod.TypeArguments.FirstOrDefault());

    private void CheckCoverage(INamedTypeSymbol type, Dictionary<string, IInvocationOperation> entries)
    {
        foreach (var member in type.GetMembers())
        {
            if (member.IsStatic || member.DeclaredAccessibility != Accessibility.Public || entries.ContainsKey(member.Name)) { continue; }
            if (member is IEventSymbol { OverriddenEvent: null } || member is IPropertySymbol property && IsConfigurable(property))
            {
                MemberError(MetadataRules.SourceLocation(member),
                    $"Describe '{member.Name}' in '{type.Name}.DesignInfo' or record a code-only reason");
            }
        }
    }

    private static bool IsConfigurable(IPropertySymbol property)
    {
        if (property.OverriddenProperty is not null || property.IsIndexer) { return false; }
        if (property.SetMethod?.DeclaredAccessibility == Accessibility.Public) { return true; }
        if (property.GetMethod?.DeclaredAccessibility != Accessibility.Public || property.Type is not INamedTypeSymbol type)
        {
            return false;
        }
        return type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IList_T
            || CollectionOperation(type, "Insert", 2) && CollectionOperation(type, "RemoveAt", 1)
            && type.AllInterfaces.Any(static contract =>
                contract.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IReadOnlyList_T);
    }

    private static bool CollectionOperation(INamedTypeSymbol type, string name, int parameterCount)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (current.GetMembers(name).OfType<IMethodSymbol>().Any(method => !method.IsStatic
                && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == parameterCount
                && method.Parameters[0].Type.SpecialType == SpecialType.System_Int32))
            {
                return true;
            }
        }
        return false;
    }

    private static ISymbol? FindMember(INamedTypeSymbol type, string name)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers(name))
            {
                if (member is IPropertySymbol or IEventSymbol && !member.IsStatic && member.DeclaredAccessibility == Accessibility.Public)
                {
                    return member;
                }
            }
        }
        return null;
    }

    private static IOperation? Argument(IInvocationOperation call, string name) =>
        call.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == name)?.Value;

    private static bool IsNull(IOperation operation) => operation.ConstantValue is { HasValue: true, Value: null };

    private void TableError(ISymbol member, string message) =>
        report(Diagnostic.Create(DiagnosticRules.DesignTable, MetadataRules.SourceLocation(member), message));

    private void MemberError(Location location, string message) =>
        report(Diagnostic.Create(DiagnosticRules.DesignMember, location, message));
}
