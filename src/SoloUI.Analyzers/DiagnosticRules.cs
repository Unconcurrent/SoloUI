using Microsoft.CodeAnalysis;

namespace SoloUI.Analyzers;

internal static class DiagnosticRules
{
    internal static readonly DiagnosticDescriptor NullForgiving = new(
        "SUI1001", "Keep nullable analysis active", "Replace the null-forgiving operator with a checked value",
        "SoloUI", DiagnosticSeverity.Error, isEnabledByDefault: true,
        description: "Keep nullable facts explicit with flow checks, contracts or a relevant exception.");

    internal static readonly DiagnosticDescriptor FieldEvent = new(
        "SUI1002", "Use observed UI handlers", "Control event '{0}' needs explicit add and remove accessors",
        "SoloUI", DiagnosticSeverity.Error, isEnabledByDefault: true,
        description: "Controls use explicit event storage so asynchronous handlers have the framework's observation and lifetime.");

    internal static readonly DiagnosticDescriptor LiteralColor = new(
        "SUI1003", "Resolve control colours from their roles", "Resolve '{0}' through the effective theme or control colour",
        "SoloUI", DiagnosticSeverity.Error, isEnabledByDefault: true,
        description: "Control implementations use effective theme roles. Empty and Transparent represent intentional absence.");

    internal static readonly DiagnosticDescriptor FrameMutation = new(
        "SUI1004", "Keep painting and measurement free of control mutation", "Do not {0} in '{1}'",
        "SoloUI", DiagnosticSeverity.Error, isEnabledByDefault: true,
        description: "Painting and measurement cannot write control properties or invalidate; painting cannot run control layout.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor PaintSuspension = new(
        "SUI1005", "Complete painting synchronously", "PaintBox.Paint handlers must finish before returning to the frame",
        "SoloUI", DiagnosticSeverity.Error, isEnabledByDefault: true,
        description: "Do not await or return work that can suspend a handler while it borrows the paint context.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor DesignTable = new(
        "SUI1006", "Declare an owned immutable design table", "{0}",
        "SoloUI", DiagnosticSeverity.Error, isEnabledByDefault: true,
        description: "Each authored type declares a typed table, its inherited metadata, and its factory when creatable.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor DesignBridge = new(
        "SUI1007", "Expose the type's own design table", "The instance Design bridge on '{0}' must return its own DesignInfo table",
        "SoloUI", DiagnosticSeverity.Error, isEnabledByDefault: true,
        description: "The instance bridge selects the same design metadata that authoring discovers statically.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor DesignMember = new(
        "SUI1008", "Describe configurable members", "{0}",
        "SoloUI", DiagnosticSeverity.Error, isEnabledByDefault: true,
        description: "List authored values, content and events in the owning typed table or record a code-only reason.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor PaintBounds = new(
        "SUI1010", "Prefer local dimensions when painting",
        "Reading Bounds during paint prevents scroll reuse. Use LocalBounds for arranged dimensions or Size for requested dimensions.",
        "SoloUI", DiagnosticSeverity.Warning, isEnabledByDefault: true,
        description: "Use Bounds only when the drawing depends on placement in the parent.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor PaintFileAccess = new(
        "SUI1009", "Keep file access outside synchronous painting", "Move '{0}' out of the PaintBox.Paint handler",
        "SoloUI", DiagnosticSeverity.Error, isEnabledByDefault: true,
        description: "Load and save files outside the synchronous paint boundary and draw from prepared data.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);
}
