using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace SoloUI.Analyzers;

internal sealed class ControlSymbols(Compilation compilation, INamedTypeSymbol control)
{
    internal INamedTypeSymbol Control { get; } = control;
    internal INamedTypeSymbol? Color { get; } = compilation.GetTypeByMetadataName("System.Drawing.Color");
    internal object? TransparentKnownColor { get; } = compilation.GetTypeByMetadataName("System.Drawing.KnownColor")?
        .GetMembers("Transparent").OfType<IFieldSymbol>().FirstOrDefault()?.ConstantValue;
    internal INamedTypeSymbol? PaintContext { get; } = compilation.GetTypeByMetadataName("SoloUI.PaintContext");
    internal INamedTypeSymbol? ValueTask { get; } = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask");
    internal INamedTypeSymbol? Task { get; } = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
    internal INamedTypeSymbol? TimeSpan { get; } = compilation.GetTypeByMetadataName("System.TimeSpan");
    internal INamedTypeSymbol? GenericTask { get; } = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
    internal INamedTypeSymbol? GenericValueTask { get; } = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");
    internal INamedTypeSymbol? DesignInitialization { get; } = compilation.GetTypeByMetadataName("SoloUI.DesignInitialization");
    internal INamedTypeSymbol? DesignTable { get; } = compilation.GetTypeByMetadataName("SoloUI.DesignTable`1");
    internal INamedTypeSymbol? ControlCollection { get; } = compilation.GetTypeByMetadataName("SoloUI.ControlCollection");
    internal INamedTypeSymbol? PopupCollection { get; } = compilation.GetTypeByMetadataName("SoloUI.PopupCollection");
    internal INamedTypeSymbol? TabPageCollection { get; } = compilation.GetTypeByMetadataName("SoloUI.Controls.TabPageCollection");
    internal INamedTypeSymbol? Composition { get; } = compilation.GetTypeByMetadataName("SoloUI.ControlComposition");
    internal IMethodSymbol? MeasureCore { get; } = control.GetMembers("MeasureCore").OfType<IMethodSymbol>().FirstOrDefault();
    private IMethodSymbol? ControlPaint { get; } = control.GetMembers("OnPaint").OfType<IMethodSymbol>().FirstOrDefault();
    private IMethodSymbol? BackgroundPaint { get; } = control.GetMembers("OnPaintBackground").OfType<IMethodSymbol>().FirstOrDefault();
    private IMethodSymbol? VisualPaint { get; } = compilation.GetTypeByMetadataName("SoloUI.VisualPart")?
        .GetMembers("Paint").OfType<IMethodSymbol>().FirstOrDefault();
    private IMethodSymbol? VisualMeasure { get; } = compilation.GetTypeByMetadataName("SoloUI.VisualPart")?
        .GetMembers("Measure").OfType<IMethodSymbol>().FirstOrDefault();
    private IMethodSymbol? VisualArrange { get; } = compilation.GetTypeByMetadataName("SoloUI.VisualPart")?
        .GetMembers("Arrange").OfType<IMethodSymbol>().FirstOrDefault();
    internal INamedTypeSymbol? VisualPart { get; } = compilation.GetTypeByMetadataName("SoloUI.VisualPart");
    internal IEventSymbol? Paint { get; } = compilation.GetTypeByMetadataName("SoloUI.Controls.PaintBox")?
        .GetMembers("Paint").OfType<IEventSymbol>().FirstOrDefault();

    internal bool IsControl(INamedTypeSymbol? type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (Same(current, Control)) { return true; }
        }
        return false;
    }

    internal bool IsMeasure(IMethodSymbol method) => IsOverrideOf(method, MeasureCore);

    internal bool IsVisualPaint(IMethodSymbol method) => IsOverrideOf(method, VisualPaint);
    internal bool IsVisualMeasure(IMethodSymbol method) => IsOverrideOf(method, VisualMeasure);
    internal bool IsVisualArrange(IMethodSymbol method) => IsOverrideOf(method, VisualArrange);
    internal bool IsControlPaint(IMethodSymbol method) => IsOverrideOf(method, ControlPaint) || IsOverrideOf(method, BackgroundPaint);

    private static bool IsOverrideOf(IMethodSymbol method, IMethodSymbol? declaration)
    {
        for (IMethodSymbol? current = method; current is not null; current = current.OverriddenMethod)
        {
            if (Same(current, declaration)) { return true; }
        }
        return false;
    }

    internal bool IsTask(ITypeSymbol? type)
    {
        var definition = type?.OriginalDefinition;
        return Same(definition, Task) || Same(definition, ValueTask) || Same(definition, GenericTask)
            || Same(definition, GenericValueTask);
    }

    internal static bool Same(ISymbol? left, ISymbol? right) =>
        left is not null && right is not null && SymbolEqualityComparer.Default.Equals(left, right);

    internal static IOperation Unwrap(IOperation operation)
    {
        while (true)
        {
            switch (operation)
            {
                case IConversionOperation conversion:
                    operation = conversion.Operand;
                    break;
                case IDelegateCreationOperation creation:
                    operation = creation.Target;
                    break;
                default:
                    return operation;
            }
        }
    }
}
