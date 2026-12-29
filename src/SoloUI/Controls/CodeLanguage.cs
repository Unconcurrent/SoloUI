using SoloUI.Text;

namespace SoloUI.Controls;

/// <summary>An immutable snapshot. Offsets and lengths are UTF-16 code units in Text.</summary>
public sealed record CodeRequest(string Text, long Revision, int Caret, long EnvironmentVersion, bool Complete)
{
    /// <summary>Whether the editor is using a dark background.</summary>
    public bool Dark { get; init; }
}

/// <summary>A suggested edit and its display label. Start and Length replace a range in the request text.</summary>
public sealed record CodeCompletion(string Label, string InsertText, int Start, int Length)
{
    /// <summary>Member category such as method, property or variable.</summary>
    public string? Kind { get; init; }
    /// <summary>Short type or result displayed beside the name.</summary>
    public string? Type { get; init; }
    /// <summary>Full declaration or overload signatures.</summary>
    public string? Signature { get; init; }
    /// <summary>Explanation for the selected member.</summary>
    public string? Documentation { get; init; }
    /// <summary>Optional domain information such as an index indicator.</summary>
    public string? Annotation { get; init; }
}

/// <summary>A language diagnostic with the affected range in the request text.</summary>
public sealed record CodeDiagnostic(int Start, int Length, string Message)
{
    /// <summary>Indicates a non-blocking warning instead of an error.</summary>
    public bool IsWarning { get; init; }
}

/// <summary>Results for one request. Collections must remain unchanged after the provider returns.</summary>
public sealed class CodeAnalysis
{
    /// <summary>Ordered, non-overlapping syntax styles.</summary>
    public IReadOnlyList<TextStyleRange> Colors { get; init; } = [];

    /// <summary>Contextual edits in preferred order.</summary>
    public IReadOnlyList<CodeCompletion> Completions { get; init; } = [];

    /// <summary>Problems in the document.</summary>
    public IReadOnlyList<CodeDiagnostic> Diagnostics { get; init; } = [];

    /// <summary>Documentation for the symbol at the request position.</summary>
    public string? Documentation { get; init; }

    /// <summary>Symbol information at the caret.</summary>
    public string? Symbol { get; init; }

    /// <summary>Call signature at the caret, including the active argument when available.</summary>
    public string? Signature { get; init; }
}

/// <summary>Supplies editor assistance without a dependency on a particular language runtime.</summary>
public interface ICodeLanguageProvider
{
    /// <summary>Prefix for the line comment command. Return null to disable it.</summary>
    string? LineComment => "//";

    /// <summary>Returns promptly on the UI thread. Schedule expensive analysis in the provider and observe cancellation.
    /// Requests may overlap. Only the result matching the current snapshot is applied.</summary>
    ValueTask<CodeAnalysis> AnalyzeAsync(CodeRequest request, CancellationToken cancellationToken);
}
