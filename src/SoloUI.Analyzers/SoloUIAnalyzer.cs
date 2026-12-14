using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace SoloUI.Analyzers;

/// <summary>Checks the public control-authoring contracts.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SoloUIAnalyzer : DiagnosticAnalyzer
{
    private static readonly ImmutableArray<DiagnosticDescriptor> _supported = ImmutableArray.Create(
        DiagnosticRules.NullForgiving, DiagnosticRules.FieldEvent, DiagnosticRules.LiteralColor, DiagnosticRules.FrameMutation,
        DiagnosticRules.PaintSuspension, DiagnosticRules.DesignTable, DiagnosticRules.DesignBridge, DiagnosticRules.DesignMember,
        DiagnosticRules.PaintFileAccess,
        DiagnosticRules.PaintBounds);

    /// <summary>Creates the shared control-authoring analyzer.</summary>
    public SoloUIAnalyzer() { }

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => _supported;

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        if (context is null) { throw new ArgumentNullException(nameof(context)); }
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(static node =>
            node.ReportDiagnostic(Diagnostic.Create(DiagnosticRules.NullForgiving, node.Node.GetLocation())),
            SyntaxKind.SuppressNullableWarningExpression);
        context.RegisterCompilationStartAction(static compilation =>
        {
            if (compilation.Compilation.GetTypeByMetadataName("SoloUI.Control") is not { } control) { return; }
            var symbols = new ControlSymbols(compilation.Compilation, control);
            compilation.RegisterSyntaxNodeAction(node => AnalyzeEvent(node, symbols), SyntaxKind.EventFieldDeclaration);
            ColorRules.Register(compilation, symbols);
            new FrameRules(symbols, new PaintFileOperations(compilation.Compilation)).Register(compilation);
            MetadataRules.Register(compilation, symbols);
        });
    }

    private static void AnalyzeEvent(SyntaxNodeAnalysisContext context, ControlSymbols symbols)
    {
        var field = (EventFieldDeclarationSyntax)context.Node;
        foreach (var variable in field.Declaration.Variables)
        {
            if (context.SemanticModel.GetDeclaredSymbol(variable, context.CancellationToken) is IEventSymbol symbol
                && symbols.IsControl(symbol.ContainingType))
            {
                context.ReportDiagnostic(Diagnostic.Create(DiagnosticRules.FieldEvent, variable.Identifier.GetLocation(), symbol.Name));
            }
        }
    }
}
