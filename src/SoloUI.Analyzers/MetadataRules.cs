using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SoloUI.Analyzers;

internal sealed class MetadataRules(
    ControlSymbols symbols,
    INamedTypeSymbol table,
    INamedTypeSymbol typedTable,
    INamedTypeSymbol builder,
    INamedTypeSymbol? eventHandler,
    INamedTypeSymbol? initialization)
{
    private readonly ConcurrentDictionary<INamedTypeSymbol, byte> _types = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<ISymbol, IOperation> _values = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<ISymbol, ImmutableArray<IOperation>> _getters = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<IMethodSymbol, IBlockOperation> _staticBodies = new(SymbolEqualityComparer.Default);

    internal static void Register(CompilationStartAnalysisContext context, ControlSymbols symbols)
    {
        var compilation = context.Compilation;
        if (compilation.GetTypeByMetadataName("SoloUI.DesignTable") is { } table
            && compilation.GetTypeByMetadataName("SoloUI.DesignTable`1") is { } typedTable
            && compilation.GetTypeByMetadataName("SoloUI.DesignTableBuilder`1") is { } builder)
        {
            new MetadataRules(symbols, table, typedTable, builder, compilation.GetTypeByMetadataName("SoloUI.UIHandler`1"),
                compilation.GetTypeByMetadataName("SoloUI.DesignInitialization")).Register(context);
        }
    }

    private void Register(CompilationStartAnalysisContext context)
    {
        context.RegisterSymbolAction(CollectType, SymbolKind.NamedType);
        context.RegisterOperationAction(CollectInitializer, OperationKind.PropertyInitializer, OperationKind.FieldInitializer);
        context.RegisterOperationAction(CollectAuthoredType, OperationKind.Invocation);
        context.RegisterOperationBlockAction(CollectGetter);
        context.RegisterCompilationEndAction(Report);
    }

    private void CollectType(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class) { return; }
        bool control = symbols.IsControl(type);
        bool hasTable = type.GetMembers("DesignInfo").Any(member => control || IsTypedTable(MemberType(member)));
        bool bridge = control && type.GetMembers("Design").OfType<IPropertySymbol>().Any(IsBridge);
        if (control && EffectivelyPublic(type) || hasTable || bridge) { _types.TryAdd(type, 0); }
    }

    private void CollectAuthoredType(OperationAnalysisContext context)
    {
        var method = ((IInvocationOperation)context.Operation).TargetMethod;
        bool creates = ControlSymbols.Same(method.ContainingType, initialization) && method.Name == "Create";
        bool owns = ControlSymbols.Same(method.ContainingType.OriginalDefinition, builder) && method.Name is "Collection" or "Slot";
        if ((creates || owns) && method.TypeArguments.Length == 1
            && method.TypeArguments[0] is INamedTypeSymbol { TypeKind: TypeKind.Class } type
            && ControlSymbols.Same(type.ContainingAssembly, context.Compilation.Assembly))
        {
            _types.TryAdd(type.OriginalDefinition, 0);
        }
    }

    private void CollectInitializer(OperationAnalysisContext context)
    {
        switch (context.Operation)
        {
            case IPropertyInitializerOperation property:
                foreach (var member in property.InitializedProperties)
                {
                    if (IsTypedTable(member.Type) || IsBridge(member)
                        || member.IsStatic && ControlSymbols.Same(member.Type, member.ContainingType))
                    {
                        _values.TryAdd(member, property.Value);
                    }
                }
                break;
            case IFieldInitializerOperation field:
                foreach (var member in field.InitializedFields)
                {
                    if (IsTypedTable(member.Type)) { _values.TryAdd(member, field.Value); }
                }
                break;
        }
    }

    private void CollectGetter(OperationBlockAnalysisContext context)
    {
        if (context.OwningSymbol is not IMethodSymbol method) { return; }
        if (method is { MethodKind: MethodKind.PropertyGet, AssociatedSymbol: IPropertySymbol property }
            && (IsBridge(property) || IsTypedTable(property.Type)))
        {
            _getters.TryAdd(property, GetReturns(context.OperationBlocks));
        }
        else if (method.IsStatic && method.Parameters.IsEmpty
            && (IsTypedTable(method.ReturnType) || ControlSymbols.Same(method.ReturnType, method.ContainingType))
            && context.OperationBlocks.OfType<IBlockOperation>().FirstOrDefault() is { } body)
        {
            _staticBodies.TryAdd(method.OriginalDefinition, body);
        }
    }

    private static ImmutableArray<IOperation> GetReturns(ImmutableArray<IOperation> blocks)
    {
        var returns = ImmutableArray.CreateBuilder<IOperation>();
        foreach (var block in blocks) { CollectReturns(block, returns); }
        return returns.ToImmutable();
    }

    private static void CollectReturns(IOperation operation, ImmutableArray<IOperation>.Builder returns)
    {
        if (operation is IAnonymousFunctionOperation or ILocalFunctionOperation) { return; }
        if (operation is IReturnOperation { ReturnedValue: { } value }) { returns.Add(value); }
        foreach (var child in operation.ChildOperations) { CollectReturns(child, returns); }
    }

    private void Report(CompilationAnalysisContext context)
    {
        var construction = new TableConstruction(table, builder, LookupBody);
        var inspection = new TableInspection(eventHandler, LookupBody, _values.ContainsKey, context.ReportDiagnostic);
        foreach (var type in _types.Keys)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var member = OwnTable(type);
            if (member is null)
            {
                context.ReportDiagnostic(Diagnostic.Create(DiagnosticRules.DesignTable, SourceLocation(type),
                    $"Declare an immutable public static DesignTable<{type.Name}> DesignInfo on '{type.Name}'"));
                continue;
            }
            if (symbols.IsControl(type)) { ReportBridge(type, member, context); }
            IOperation? value = TableValue(member);
            if (value is not null && construction.Read(value) is { } definition)
            {
                inspection.Check(type, member, definition, BaseTable(type.BaseType));
            }
            else if (value?.ConstantValue is { HasValue: true, Value: null } || BuildsOnEveryAccess(member, construction))
            {
                context.ReportDiagnostic(Diagnostic.Create(DiagnosticRules.DesignTable, SourceLocation(member),
                    $"Publish one immutable DesignInfo instance for '{type.Name}'"));
            }
        }
    }

    private IBlockOperation? LookupBody(IMethodSymbol method) =>
        _staticBodies.TryGetValue(method.OriginalDefinition, out var body) ? body : null;

    private bool BuildsOnEveryAccess(ISymbol member, TableConstruction construction) =>
        _getters.TryGetValue(member, out var values)
        && values.Any(value => construction.Read(value) is not null
            || ControlSymbols.Unwrap(value) is IInvocationOperation call && call.TargetMethod.Name == "Build"
            && ControlSymbols.Same(call.TargetMethod.ContainingType.OriginalDefinition, builder));

    private void ReportBridge(INamedTypeSymbol type, ISymbol member, CompilationAnalysisContext context)
    {
        var bridge = type.GetMembers("Design").OfType<IPropertySymbol>().FirstOrDefault(IsBridge);
        var values = bridge is not null && _values.TryGetValue(bridge, out var initializer)
            ? ImmutableArray.Create(initializer)
            : bridge is not null && _getters.TryGetValue(bridge, out var returns) ? returns : ImmutableArray<IOperation>.Empty;
        if (values.IsEmpty || values.Any(value => !ControlSymbols.Same(ReferencedMember(value), member)))
        {
            context.ReportDiagnostic(Diagnostic.Create(DiagnosticRules.DesignBridge, SourceLocation(bridge ?? (ISymbol)type), type.Name));
        }
    }

    private IOperation? TableValue(ISymbol member)
    {
        if (_values.TryGetValue(member, out var value)) { return value; }
        if (_getters.TryGetValue(member, out var returns) && returns.Length == 1
            && ReferencedMember(returns[0]) is IFieldSymbol { IsStatic: true, IsReadOnly: true } field
            && ControlSymbols.Same(field.ContainingType, member.ContainingType))
        {
            return _values.TryGetValue(field, out value) ? value : null;
        }
        return null;
    }

    private ISymbol? OwnTable(INamedTypeSymbol type) => type.GetMembers("DesignInfo").FirstOrDefault(member =>
        member.IsStatic && member.DeclaredAccessibility == Accessibility.Public && IsTypedTable(MemberType(member))
        && MemberType(member) is INamedTypeSymbol typed && typed.TypeArguments.Length == 1
        && ControlSymbols.Same(typed.TypeArguments[0], type)
        && member is IPropertySymbol { SetMethod: null } or IFieldSymbol { IsReadOnly: true });

    private ISymbol? BaseTable(INamedTypeSymbol? type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (OwnTable(current) is { } member) { return member; }
        }
        return null;
    }

    private bool IsBridge(IPropertySymbol property)
    {
        if (property.Name != "Design" || property.IsStatic || !ControlSymbols.Same(property.Type, table)) { return false; }
        for (IPropertySymbol? current = property; current is not null; current = current.OverriddenProperty)
        {
            if (ControlSymbols.Same(current.ContainingType, symbols.Control)) { return true; }
        }
        return false;
    }

    private bool IsTypedTable(ITypeSymbol? type) =>
        type is INamedTypeSymbol named && ControlSymbols.Same(named.OriginalDefinition, typedTable);

    private static ITypeSymbol? MemberType(ISymbol member) => member switch
    {
        IPropertySymbol property => property.Type,
        IFieldSymbol field => field.Type,
        _ => null,
    };

    private static bool EffectivelyPublic(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
        {
            if (current.DeclaredAccessibility != Accessibility.Public) { return false; }
        }
        return true;
    }

    internal static Location SourceLocation(ISymbol symbol) => symbol.Locations.FirstOrDefault(static location => location.IsInSource)
        ?? Location.None;

    internal static ISymbol? ReferencedMember(IOperation operation) =>
        (ControlSymbols.Unwrap(operation) as IMemberReferenceOperation)?.Member;
}
