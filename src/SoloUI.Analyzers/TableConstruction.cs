using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace SoloUI.Analyzers;

internal sealed class TableConstruction(INamedTypeSymbol table, INamedTypeSymbol builder, Func<IMethodSymbol, IBlockOperation?> body)
{
    private const int _depthLimit = 128;

    internal Definition? Read(IOperation value) => ReadTable(value, locals: null, _depthLimit);

    private Definition? ReadTable(IOperation value, Locals? locals, int remaining)
    {
        if (remaining == 0) { return null; }
        switch (ControlSymbols.Unwrap(value))
        {
            case ILocalReferenceOperation local:
                return locals is not null && locals.Tables.TryGetValue(local.Local, out var saved) ? saved : null;
            case IInvocationOperation call when IsBuilder(call) && call.TargetMethod.Name == "Build" && call.Instance is { } receiver:
                var definition = ReadBuilder(receiver, locals, remaining - 1);
                return definition is null ? null : new Definition(definition.Extend, definition.Entries.ToArray());
            case IInvocationOperation { TargetMethod: { IsStatic: true } method, Arguments.Length: 0 } when body(method) is { } block:
                return ReadMethod(block, remaining - 1);
            default:
                return null;
        }
    }

    private Builder? ReadBuilder(IOperation value, Locals? locals, int remaining)
    {
        if (remaining == 0) { return null; }
        switch (ControlSymbols.Unwrap(value))
        {
            case ILocalReferenceOperation local:
                return locals is not null && locals.Builders.TryGetValue(local.Local, out var saved) ? saved : null;
            case IInvocationOperation call when ControlSymbols.Same(call.TargetMethod.ContainingType, table)
                && call.TargetMethod.Name == "Extend":
                return new Builder(call);
            case IInvocationOperation call when IsBuilder(call) && call.TargetMethod.Name != "Build" && call.Instance is { } receiver:
                var definition = ReadBuilder(receiver, locals, remaining - 1);
                definition?.Entries.Add(call);
                return definition;
            default:
                return null;
        }
    }

    private Definition? ReadMethod(IBlockOperation block, int remaining)
    {
        var locals = new Locals();
        foreach (var statement in block.Operations)
        {
            switch (statement)
            {
                case IVariableDeclarationGroupOperation declaration when ReadDeclarations(declaration, locals, remaining):
                case IExpressionStatementOperation expression when ReadBuilder(expression.Operation, locals, remaining) is not null:
                    break;
                case IReturnOperation { ReturnedValue: { } value }:
                    return ReadTable(value, locals, remaining);
                default:
                    // A helper or branch can add entries or expose a mutable builder. Its coverage is opaque.
                    return null;
            }
        }
        return null;
    }

    private bool ReadDeclarations(IVariableDeclarationGroupOperation group, Locals locals, int remaining)
    {
        foreach (var declaration in group.Declarations)
        {
            foreach (var variable in declaration.Declarators)
            {
                if (variable.Initializer is not { Value: { } value }) { return false; }
                if (ControlSymbols.Same(variable.Symbol.Type.OriginalDefinition, builder)
                    && ReadBuilder(value, locals, remaining) is { } localBuilder)
                {
                    locals.Builders.Add(variable.Symbol, localBuilder);
                }
                else if (ReadTable(value, locals, remaining) is { } localTable)
                {
                    locals.Tables.Add(variable.Symbol, localTable);
                }
                else { return false; }
            }
        }
        return true;
    }

    private bool IsBuilder(IInvocationOperation call) => ControlSymbols.Same(call.TargetMethod.ContainingType.OriginalDefinition, builder);

    internal sealed class Definition(IInvocationOperation extend, IInvocationOperation[] entries)
    {
        internal IInvocationOperation Extend { get; } = extend;
        internal IInvocationOperation[] Entries { get; } = entries;
    }

    private sealed class Builder(IInvocationOperation extend)
    {
        internal IInvocationOperation Extend { get; } = extend;
        internal List<IInvocationOperation> Entries { get; } = [];
    }

    private sealed class Locals
    {
        internal Dictionary<ILocalSymbol, Builder> Builders { get; } = new(SymbolEqualityComparer.Default);
        internal Dictionary<ILocalSymbol, Definition> Tables { get; } = new(SymbolEqualityComparer.Default);
    }
}
