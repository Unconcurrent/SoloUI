using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace SoloUI.Analyzers;

internal sealed class FrameRules(ControlSymbols symbols, PaintFileOperations files)
{
    private readonly ConcurrentDictionary<IMethodSymbol, byte> _paintHandlers = new(SymbolEqualityComparer.Default);
    private readonly ConcurrentDictionary<IMethodSymbol, ImmutableArray<Diagnostic>> _handlerDiagnostics =
        new(SymbolEqualityComparer.Default);
    private readonly PaintCompletion _completion = new(symbols);

    internal void Register(CompilationStartAnalysisContext context)
    {
        context.RegisterOperationBlockAction(AnalyzeBlock);
        context.RegisterOperationAction(AnalyzeSubscription, OperationKind.EventAssignment);
        context.RegisterOperationAction(AnalyzeDesignBinding, OperationKind.Invocation);
        context.RegisterOperationAction(AnalyzeLocalFunction, OperationKind.LocalFunction);
        context.RegisterCompilationEndAction(ReportNamedPaintHandlers);
    }

    private void AnalyzeBlock(OperationBlockAnalysisContext context)
    {
        if (context.OwningSymbol is not IMethodSymbol method) { return; }
        if (GetFrameCallback(method) is { } callback)
        {
            foreach (var block in context.OperationBlocks)
            {
                Scan(block, callback, context.ReportDiagnostic, context.CancellationToken);
            }
        }
        else if (CouldBePaintHandler(method))
        {
            RememberBody(method, context.OperationBlocks, context.CancellationToken);
        }
    }

    private FrameCallback? GetFrameCallback(IMethodSymbol method)
    {
        if (symbols.IsMeasure(method)) { return FrameCallback.Measure; }
        if (symbols.IsVisualMeasure(method)) { return FrameCallback.VisualMeasure; }
        if (symbols.IsVisualPaint(method)) { return FrameCallback.VisualPaint; }
        if (!symbols.IsControlPaint(method)) { return null; }
        return method.Name == "OnPaint" ? FrameCallback.ControlPaint : FrameCallback.BackgroundPaint;
    }

    private void AnalyzeLocalFunction(OperationAnalysisContext context)
    {
        var local = (ILocalFunctionOperation)context.Operation;
        if (local.Body is { } body && CouldBePaintHandler(local.Symbol))
        {
            RememberBody(local.Symbol, ImmutableArray.Create<IOperation>(body), context.CancellationToken);
        }
    }

    private bool CouldBePaintHandler(IMethodSymbol method) =>
        method.Parameters.Length == 2 && method.Parameters[0].Type.SpecialType == SpecialType.System_Object
        && method.Parameters[1].RefKind == RefKind.In && ControlSymbols.Same(method.Parameters[1].Type, symbols.PaintContext)
        && ControlSymbols.Same(method.ReturnType, symbols.ValueTask);

    private void RememberBody(IMethodSymbol method, ImmutableArray<IOperation> blocks, CancellationToken cancellationToken)
    {
        var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        foreach (var block in blocks)
        {
            Scan(block, FrameCallback.PaintBox, diagnostic => diagnostics.Add(diagnostic), cancellationToken, method);
        }
        if (diagnostics.Count != 0) { _handlerDiagnostics.TryAdd(method.OriginalDefinition, diagnostics.ToImmutable()); }
    }

    private void AnalyzeSubscription(OperationAnalysisContext context)
    {
        var assignment = (IEventAssignmentOperation)context.Operation;
        if (!assignment.Adds || assignment.EventReference is not IEventReferenceOperation reference
            || !ControlSymbols.Same(reference.Event, symbols.Paint))
        {
            return;
        }
        AnalyzeHandler(assignment.HandlerValue, context.ReportDiagnostic, context.CancellationToken);
    }

    private void AnalyzeDesignBinding(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        if (call.TargetMethod.Name != "Bind" || !ControlSymbols.Same(call.TargetMethod.ContainingType, symbols.DesignInitialization)
            || symbols.Paint is not { } paint || Argument(call, "entry") is not IInvocationOperation entry
            || entry.TargetMethod.Name != "PaintEvent"
            || !ControlSymbols.Same(entry.TargetMethod.ContainingType.OriginalDefinition, symbols.DesignTable)
            || entry.Instance is not IPropertyReferenceOperation { Property: { Name: "DesignInfo" } property }
            || !ControlSymbols.Same(property.ContainingType, paint.ContainingType)
            || Argument(entry, "name")?.ConstantValue is not { HasValue: true, Value: string eventName }
            || eventName != paint.Name || Argument(call, "handler") is not { } handler)
        {
            return;
        }
        AnalyzeHandler(handler, context.ReportDiagnostic, context.CancellationToken);
    }

    private static IOperation? Argument(IInvocationOperation call, string name) =>
        call.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == name)?.Value;

    private void AnalyzeHandler(IOperation operation, Action<Diagnostic> report, CancellationToken cancellationToken)
    {
        switch (ControlSymbols.Unwrap(operation))
        {
            case IAnonymousFunctionOperation handler:
                Scan(handler.Body, FrameCallback.PaintBox, report, cancellationToken);
                break;
            case IMethodReferenceOperation method:
                _paintHandlers.TryAdd(method.Method.OriginalDefinition, 0);
                break;
        }
    }

    private void ReportNamedPaintHandlers(CompilationAnalysisContext context)
    {
        foreach (var method in _paintHandlers.Keys)
        {
            if (!_handlerDiagnostics.TryGetValue(method, out var diagnostics)) { continue; }
            foreach (var diagnostic in diagnostics) { context.ReportDiagnostic(diagnostic); }
        }
    }

    private void Scan(IOperation root, FrameCallback callback, Action<Diagnostic> report, CancellationToken cancellationToken,
        IMethodSymbol? method = null)
    {
        HashSet<IMethodSymbol>? visited = null;
        Visit(root, handlerBody: true);

        void Visit(IOperation operation, bool handlerBody)
        {
            if (operation is ILocalFunctionOperation or IAnonymousFunctionOperation or INameOfOperation) { return; }
            if (callback is FrameCallback.ControlPaint or FrameCallback.BackgroundPaint or
                FrameCallback.VisualPaint or FrameCallback.PaintBox
                && operation is IPropertyReferenceOperation { Property.Name: "Bounds" } read
                && ControlSymbols.Same(read.Property.ContainingType, symbols.Control))
            {
                report(Diagnostic.Create(DiagnosticRules.PaintBounds, read.Syntax.GetLocation()));
            }
            CheckMutation(operation, callback, report);
            if (callback == FrameCallback.PaintBox) { CheckPaintWork(operation, handlerBody, report); }
            if (operation is IInvocationOperation { TargetMethod: { MethodKind: MethodKind.LocalFunction, IsAsync: false } target } call
                && !ControlSymbols.Same(target.OriginalDefinition, method?.OriginalDefinition))
            {
                visited ??= new(SymbolEqualityComparer.Default);
                var local = target.OriginalDefinition;
                if (visited.Add(local) && local.DeclaringSyntaxReferences.FirstOrDefault() is { } declaration
                    && call.SemanticModel?.GetOperation(declaration.GetSyntax(cancellationToken), cancellationToken)
                        is ILocalFunctionOperation { Body: { } localBody } && !IsIterator(localBody))
                {
                    Visit(localBody, handlerBody: false);
                }
            }
            foreach (var child in operation.ChildOperations) { Visit(child, handlerBody); }
        }
    }

    private static bool IsIterator(IOperation body) => body.Syntax.DescendantNodes(
        static node => node is not (LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax))
        .Any(static node => node is YieldStatementSyntax);

    private void CheckMutation(IOperation operation, FrameCallback callback, Action<Diagnostic> report)
    {
        switch (operation)
        {
            case IAssignmentOperation assignment:
                AnalyzeTarget(assignment.Target, callback, report);
                break;
            case IIncrementOrDecrementOperation change:
                AnalyzeTarget(change.Target, callback, report);
                break;
            case IInvocationOperation call
                when IsFrameMutation(call, callback is not (FrameCallback.Measure or FrameCallback.VisualMeasure)):
                ReportMutation(call, "call '" + call.TargetMethod.Name + "'", callback, report);
                break;
        }
    }

    private void CheckPaintWork(IOperation operation, bool handlerBody, Action<Diagnostic> report)
    {
        if (files.Identify(operation) is { } access)
        {
            string name = access is IMethodSymbol { MethodKind: MethodKind.Constructor }
                ? access.ContainingType.Name : access.ContainingType.Name + "." + access.Name;
            report(Diagnostic.Create(DiagnosticRules.PaintFileAccess, operation.Syntax.GetLocation(), name));
        }
        // A local helper's return or await is not itself the return of the paint handler.
        if (handlerBody) { _completion.Check(operation, report); }
    }

    private bool IsFrameMutation(IInvocationOperation call, bool painting)
    {
        var method = call.TargetMethod;
        if (symbols.IsVisualArrange(method)) { return true; }
        bool ownerReceiver = call.Instance is { } receiver && ControlSymbols.Unwrap(receiver)
            is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance };
        if (symbols.IsVisualMeasure(method)) { return painting || ownerReceiver; }
        if (ControlSymbols.Same(method.ContainingType, symbols.VisualPart))
        {
            return method.Name is "InvalidateVisual" or "SetPaintBounds";
        }
        if (!ControlSymbols.Same(method.ContainingType, symbols.Control)) { return IsContentMutation(call); }
        return method.Name is "Invalidate" or "Set" or "SetPlacement" or "Arrange" or "ArrangeExact" or "ArrangeAligned"
            || method.DeclaredAccessibility == Accessibility.Public && method.Name.StartsWith("Reset", StringComparison.Ordinal)
            || method.Name == "Measure" && (painting || ownerReceiver);
    }

    private bool IsContentMutation(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        if (ControlSymbols.Same(method.ContainingType, symbols.Composition)) { return method.Name is "Add" or "Remove"; }
        if (method.Name is not ("Add" or "Insert" or "Remove" or "RemoveAt" or "Move" or "Clear")
            || call.Instance is null || ControlSymbols.Unwrap(call.Instance) is IObjectCreationOperation)
        {
            return false;
        }
        return ControlSymbols.Same(method.ContainingType, symbols.ControlCollection)
            || ControlSymbols.Same(method.ContainingType, symbols.PopupCollection)
            || ControlSymbols.Same(method.ContainingType, symbols.TabPageCollection);
    }

    private void AnalyzeTarget(IOperation target, FrameCallback callback, Action<Diagnostic> report)
    {
        switch (target)
        {
            case IPropertyReferenceOperation property when symbols.IsControl(property.Property.ContainingType):
                ReportMutation(target, "set control property '" + property.Property.Name + "'", callback, report);
                break;
            case ITupleOperation tuple:
                foreach (var element in tuple.Elements) { AnalyzeTarget(element, callback, report); }
                break;
            case IConversionOperation conversion:
                AnalyzeTarget(conversion.Operand, callback, report);
                break;
        }
    }

    private static void ReportMutation(IOperation operation, string action, FrameCallback callback, Action<Diagnostic> report) =>
        report(Diagnostic.Create(DiagnosticRules.FrameMutation, operation.Syntax.GetLocation(), action, callback switch
        {
            FrameCallback.PaintBox => "PaintBox.Paint",
            FrameCallback.VisualPaint => "VisualPart.Paint",
            FrameCallback.ControlPaint => "Control.OnPaint",
            FrameCallback.BackgroundPaint => "Control.OnPaintBackground",
            FrameCallback.VisualMeasure => "VisualPart.Measure",
            _ => "MeasureCore",
        }));

    private enum FrameCallback
    {
        Measure,
        VisualMeasure,
        PaintBox,
        VisualPaint,
        ControlPaint,
        BackgroundPaint,
    }
}
