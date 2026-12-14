using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SoloUI.Analyzers;

internal static class ColorRules
{
    internal static void Register(CompilationStartAnalysisContext context, ControlSymbols symbols)
    {
        context.RegisterOperationAction(operation => Analyze(operation, symbols),
            OperationKind.PropertyReference, OperationKind.Invocation);
    }

    private static void Analyze(OperationAnalysisContext context, ControlSymbols symbols)
    {
        var literal = context.Operation switch
        {
            IPropertyReferenceOperation { Property: { IsStatic: true } property }
                when ControlSymbols.Same(property.ContainingType, symbols.Color) && property.Name is not ("Empty" or "Transparent")
                => property.Name,
            IInvocationOperation { TargetMethod: { IsStatic: true } method } call
                when ControlSymbols.Same(method.ContainingType, symbols.Color)
                    && method.Name is "FromArgb" or "FromName" or "FromKnownColor"
                    && call.Arguments.All(static argument => argument.Value.ConstantValue.HasValue)
                    && !MakesTransparent(call, symbols)
                => method.Name,
            _ => null,
        };
        var owner = context.ContainingSymbol;
        if (literal is null || !symbols.IsControl(owner.ContainingType)) { return; }
        bool defaultRole = owner is IMethodSymbol ownerMethod && IsDefaultColor(ownerMethod, symbols);
        if (!ReachesRole(context.Operation, defaultRole, symbols)) { return; }
        context.ReportDiagnostic(Diagnostic.Create(DiagnosticRules.LiteralColor, context.Operation.Syntax.GetLocation(), literal));
    }

    private static bool MakesTransparent(IInvocationOperation call, ControlSymbols symbols)
    {
        if (call.Arguments.Length != 1) { return false; }
        var value = call.Arguments[0].Value.ConstantValue.Value;
        return call.TargetMethod.Name switch
        {
            "FromName" => value is string name && name.Equals("Transparent", StringComparison.OrdinalIgnoreCase),
            "FromKnownColor" => symbols.TransparentKnownColor is { } transparent && Equals(value, transparent),
            _ => false,
        };
    }

    private static bool ReachesRole(IOperation operation, bool defaultRole, ControlSymbols symbols,
        HashSet<ILocalSymbol>? visited = null)
    {
        for (var value = operation; value.Parent is { } current; value = current)
        {
            switch (current)
            {
                case INameOfOperation:
                case IAnonymousFunctionOperation:
                case ILocalFunctionOperation:
                    return false;
                case IConditionalOperation choice when choice.Condition == value:
                case ISwitchExpressionOperation selection when selection.Value == value:
                case ISwitchExpressionArmOperation arm when arm.Value != value:
                case IBinaryOperation binary when !ControlSymbols.Same(binary.Type, symbols.Color):
                case IInvocationOperation comparison when comparison.TargetMethod.Name == "Equals"
                    && ControlSymbols.Same(comparison.TargetMethod.ContainingType, symbols.Color):
                    return false;
                case IVariableInitializerOperation { Parent: IVariableDeclaratorOperation local }:
                    return LocalReachesRole(local.Symbol, null, current, defaultRole, symbols, ref visited);
                case ISimpleAssignmentOperation { IsRef: false } assignment when assignment.Value == value:
                    return OwnAppearanceProperty(assignment.Target, symbols)
                        || assignment.Target is ILocalReferenceOperation write
                        && LocalReachesRole(write.Local, write, current, defaultRole, symbols, ref visited);
                case IAssignmentOperation:
                    return false;
                case IReturnOperation:
                    return defaultRole;
            }
        }
        return false;
    }

    private static bool LocalReachesRole(ILocalSymbol local, ILocalReferenceOperation? write, IOperation definition,
        bool defaultRole, ControlSymbols symbols, ref HashSet<ILocalSymbol>? visited)
    {
        if (local.RefKind != RefKind.None) { return false; }
        visited ??= new(SymbolEqualityComparer.Default);
        if (!visited.Add(local)) { return false; }

        var root = definition;
        while (root.Parent is { } parent) { root = parent; }
        var operations = root.Descendants();
        if (write is not null && operations.OfType<IVariableDeclaratorOperation>()
            .Any(declaration => declaration.Initializer is not null && ControlSymbols.Same(declaration.Symbol, local)))
        {
            return false;
        }

        // Use only a single, non-escaping definition. Reassignment needs reaching-definition analysis.
        var reads = operations.OfType<ILocalReferenceOperation>()
            .Where(reference => reference != write && ControlSymbols.Same(reference.Local, local));
        var seen = visited;
        return reads.All(IsRead) && reads.Any(reference => ReachesRole(reference, defaultRole, symbols, seen));
    }

    private static bool IsRead(ILocalReferenceOperation reference)
    {
        IOperation current = reference;
        while (current.Parent is ITupleOperation or IConversionOperation or IDeclarationExpressionOperation)
        {
            current = current.Parent;
        }
        return current.Parent switch
        {
            ISimpleAssignmentOperation { IsRef: true } => false,
            IAssignmentOperation assignment => assignment.Target != current,
            IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } => false,
            IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.RefKind: not RefKind.None } } => false,
            IAddressOfOperation => false,
            _ => true,
        };
    }

    private static bool OwnAppearanceProperty(IOperation target, ControlSymbols symbols)
    {
        if (target is not IPropertyReferenceOperation
            {
                Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance },
            } property)
        {
            return false;
        }
        for (IPropertySymbol? current = property.Property; current is not null; current = current.OverriddenProperty)
        {
            if (ControlSymbols.Same(current.ContainingType, symbols.Control) && current.Name is "ForeColor" or "BackColor")
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsDefaultColor(IMethodSymbol method, ControlSymbols symbols)
    {
        for (IMethodSymbol? current = method; current is not null; current = current.OverriddenMethod)
        {
            if (ControlSymbols.Same(current.ContainingType, symbols.Control) && current.Name is "DefaultForeColor" or "DefaultBackColor")
            {
                return true;
            }
        }
        return false;
    }
}
