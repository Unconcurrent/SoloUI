using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace SoloUI.Analyzers;

internal static class DesignAdapters
{
    internal static void Check(IInvocationOperation entry, string kind, ISymbol member, Action<Location, string> report)
    {
        switch (kind)
        {
            case "Value":
            case "RevisionedValue":
            case "Slot":
            case "Reference":
                CheckArgument(entry, "get", member, WrongGet, report);
                CheckArgument(entry, "set", member, WrongSet, report);
                break;
            case "Collection":
                CheckArgument(entry, "get", member, WrongGet, report);
                CheckArgument(entry, "insert", member, WrongInsert, report);
                CheckArgument(entry, "removeAt", member, WrongRemoveAt, report);
                break;
            case "Event":
            case "PaintEvent":
                CheckArgument(entry, "add", member, WrongAdd, report);
                CheckArgument(entry, "remove", member, WrongRemove, report);
                break;
        }
    }

    private static void CheckArgument(IInvocationOperation entry, string argument, ISymbol member,
        Func<IOperation, IMethodSymbol, ISymbol, bool> isWrong, Action<Location, string> report)
    {
        var expression = entry.Arguments.FirstOrDefault(item => item.Parameter?.Name == argument)?.Value;
        if (expression is not null && ControlSymbols.Unwrap(expression) is IAnonymousFunctionOperation lambda
            && Contains(lambda.Body, operation => isWrong(operation, lambda.Symbol, member)))
        {
            report(expression.Syntax.GetLocation(),
                $"Use the runtime {argument} operation for '{member.Name}' with the supplied arguments");
        }
    }

    private static bool WrongGet(IOperation operation, IMethodSymbol adapter, ISymbol member)
    {
        if (operation is not IReturnOperation { ReturnedValue: { } result }) { return false; }
        return ControlSymbols.Unwrap(result) switch
        {
            IMemberReferenceOperation reference => WrongMember(reference, member, adapter.Parameters[0]),
            { ConstantValue.HasValue: true } or IObjectCreationOperation => true,
            _ => false,
        };
    }

    private static bool WrongSet(IOperation operation, IMethodSymbol adapter, ISymbol member) =>
        operation is ISimpleAssignmentOperation { Target: IPropertyReferenceOperation reference } assignment
        && (WrongMember(reference, member, adapter.Parameters[0]) || WrongArgument(assignment.Value, adapter.Parameters[1]));

    private static bool WrongAdd(IOperation operation, IMethodSymbol adapter, ISymbol member) =>
        WrongEvent(operation, adapter, member, adds: true);

    private static bool WrongRemove(IOperation operation, IMethodSymbol adapter, ISymbol member) =>
        WrongEvent(operation, adapter, member, adds: false);

    private static bool WrongEvent(IOperation operation, IMethodSymbol adapter, ISymbol member, bool adds) =>
        operation is IEventAssignmentOperation { EventReference: IEventReferenceOperation reference } assignment
        && (assignment.Adds != adds || WrongMember(reference, member, adapter.Parameters[0])
            || WrongArgument(assignment.HandlerValue, adapter.Parameters[1]));

    private static bool WrongInsert(IOperation operation, IMethodSymbol adapter, ISymbol member) =>
        WrongCollectionCall(operation, adapter, member, "Insert", 2);

    private static bool WrongRemoveAt(IOperation operation, IMethodSymbol adapter, ISymbol member) =>
        WrongCollectionCall(operation, adapter, member, "RemoveAt", 1);

    private static bool WrongCollectionCall(IOperation operation, IMethodSymbol adapter, ISymbol member, string name, int count)
    {
        if (operation is not IInvocationOperation { Instance: { } receiver } call
            || call.TargetMethod.Name != name || call.TargetMethod.Parameters.Length != count
            || ControlSymbols.Unwrap(receiver) is not IPropertyReferenceOperation property)
        {
            return false;
        }
        if (WrongMember(property, member, adapter.Parameters[0])) { return true; }
        foreach (var argument in call.Arguments)
        {
            if (argument.Parameter is { Ordinal: var index } && WrongArgument(argument.Value, adapter.Parameters[index + 1]))
            {
                return true;
            }
        }
        return false;
    }

    private static bool WrongMember(IMemberReferenceOperation reference, ISymbol member, IParameterSymbol owner) =>
        !ControlSymbols.Same(reference.Member, member) || WrongArgument(reference.Instance, owner);

    private static bool WrongArgument(IOperation? operation, IParameterSymbol parameter)
    {
        if (operation is null) { return true; }
        return ControlSymbols.Unwrap(operation) switch
        {
            IParameterReferenceOperation reference => !ControlSymbols.Same(reference.Parameter, parameter),
            IMemberReferenceOperation or IObjectCreationOperation or IAnonymousFunctionOperation or IInstanceReferenceOperation => true,
            { ConstantValue.HasValue: true } => true,
            _ => false,
        };
    }

    private static bool Contains(IOperation operation, Func<IOperation, bool> matches)
    {
        if (operation is IAnonymousFunctionOperation or ILocalFunctionOperation) { return false; }
        if (matches(operation)) { return true; }
        foreach (var child in operation.ChildOperations)
        {
            if (Contains(child, matches)) { return true; }
        }
        return false;
    }
}
