using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace SoloUI.Analyzers;

internal sealed class PaintCompletion(ControlSymbols symbols)
{
    internal void Check(IOperation operation, Action<Diagnostic> report)
    {
        switch (operation)
        {
            case IAwaitOperation awaited when !IsKnownComplete(awaited.Operation):
                Report(awaited, report);
                break;
            case IReturnOperation { ReturnedValue: { } result }:
                CheckResult(result, report);
                break;
        }
    }

    private void CheckResult(IOperation result, Action<Diagnostic> report)
    {
        switch (ControlSymbols.Unwrap(result))
        {
            case IConditionalOperation { Condition.ConstantValue: { HasValue: true, Value: bool takeFirst } } constant:
                if ((takeFirst ? constant.WhenTrue : constant.WhenFalse) is { } arm) { CheckResult(arm, report); }
                break;
            case IConditionalOperation choice:
                CheckResult(choice.WhenTrue, report);
                if (choice.WhenFalse is { } otherwise) { CheckResult(otherwise, report); }
                break;
            case ISwitchExpressionOperation choice:
                CheckSwitch(choice, report);
                break;
            case IObjectCreationOperation { Arguments.Length: 1 } creation
                when ControlSymbols.Same(creation.Type, symbols.ValueTask) && IsPendingTask(creation.Arguments[0].Value):
                Report(creation, report);
                break;
        }
    }

    private void CheckSwitch(ISwitchExpressionOperation choice, Action<Diagnostic> report)
    {
        var input = choice.Value.ConstantValue;
        foreach (var branch in choice.Arms)
        {
            bool? matches = branch.Pattern switch
            {
                IConstantPatternOperation pattern when input.HasValue && pattern.Value.ConstantValue.HasValue =>
                    Equals(input.Value, pattern.Value.ConstantValue.Value),
                IDiscardPatternOperation or IDeclarationPatternOperation { MatchedType: null } => true,
                _ => null,
            };
            bool? guard = branch.Guard is null ? true
                : branch.Guard.ConstantValue is { HasValue: true, Value: bool condition } ? condition : null;
            if (matches == false || guard == false) { continue; }
            // An unresolved pattern on a constant input may exclude its arm or shadow every later arm.
            if (input.HasValue && matches is null) { break; }
            CheckResult(branch.Value, report);
            if (matches == true && guard == true) { break; }
        }
    }

    private bool IsPendingTask(IOperation operation)
    {
        return ControlSymbols.Unwrap(operation) switch
        {
            IArrayCreationOperation { Initializer: { } array } => array.ElementValues.Any(IsPendingTask),
            IInvocationOperation call when ControlSymbols.Same(call.TargetMethod.ContainingType, symbols.Task) =>
                call.TargetMethod.Name switch
                {
                    "Run" => true,
                    "Delay" => !IsKnownComplete(call),
                    "WhenAll" => call.Arguments.Any(argument => IsPendingTask(argument.Value)),
                    "WhenAny" => call.Arguments.Length != 0 && call.Arguments.All(argument => AllPending(argument.Value)),
                    _ => false,
                },
            _ => false,
        };
    }

    private bool AllPending(IOperation operation) => ControlSymbols.Unwrap(operation) switch
    {
        IArrayCreationOperation { Initializer: { } array } =>
            !array.ElementValues.IsEmpty && array.ElementValues.All(IsPendingTask),
        _ => IsPendingTask(operation),
    };

    private bool IsKnownComplete(IOperation operation)
    {
        operation = ControlSymbols.Unwrap(operation);
        return operation switch
        {
            IDefaultValueOperation when ControlSymbols.Same(operation.Type, symbols.ValueTask)
                || ControlSymbols.Same(operation.Type?.OriginalDefinition, symbols.GenericValueTask) => true,
            IPropertyReferenceOperation { Property: { Name: "CompletedTask" } property }
                when ControlSymbols.Same(property.ContainingType, symbols.Task)
                    || ControlSymbols.Same(property.ContainingType, symbols.ValueTask)
                => true,
            IInvocationOperation { TargetMethod.Name: "ConfigureAwait", Instance: { } instance }
                when symbols.IsTask(instance.Type)
                => IsKnownComplete(instance),
            IInvocationOperation { TargetMethod.Name: "FromResult" or "FromException" or "FromCanceled" } call
                when ControlSymbols.Same(call.TargetMethod.ContainingType, symbols.Task)
                    || ControlSymbols.Same(call.TargetMethod.ContainingType, symbols.ValueTask) => true,
            IInvocationOperation { TargetMethod.Name: "Delay" } delay
                when ControlSymbols.Same(delay.TargetMethod.ContainingType, symbols.Task) => delay.Arguments.Any(IsZeroDelay),
            IObjectCreationOperation creation when ControlSymbols.Same(operation.Type, symbols.ValueTask) => creation.Arguments.IsEmpty
                || creation.Arguments.Length == 1 && IsKnownComplete(creation.Arguments[0].Value),
            _ => false,
        };
    }

    private bool IsZeroDelay(IArgumentOperation argument) => argument.Parameter?.Name switch
    {
        "millisecondsDelay" => argument.Value.ConstantValue is { HasValue: true, Value: 0 },
        "delay" => ControlSymbols.Unwrap(argument.Value) is IFieldReferenceOperation { Field: { Name: "Zero" } field }
            && ControlSymbols.Same(field.ContainingType, symbols.TimeSpan),
        _ => false,
    };

    private static void Report(IOperation operation, Action<Diagnostic> report) =>
        report(Diagnostic.Create(DiagnosticRules.PaintSuspension, operation.Syntax.GetLocation()));
}
