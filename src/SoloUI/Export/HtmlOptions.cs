using System.Drawing;

namespace SoloUI.Export;

/// <summary>Logical sizes and appearance for a self-contained HTML document.</summary>
/// <param name="Size">The displayed dimensions of each page in CSS pixels.</param>
/// <param name="AuthoredSize">When supplied, lay out at this size and fit the result uniformly into <paramref name="Size"/>.</param>
/// <param name="Theme">A theme override for the detached roots.</param>
/// <param name="RasterScale">Pixels per logical unit for sampled images and custom painting. Defaults to one.</param>
public sealed record HtmlOptions(SizeF Size, SizeF? AuthoredSize = null, Theme? Theme = null, float RasterScale = 1);

/// <summary>Describes the complete HTML document written to the caller's stream.</summary>
public readonly record struct HtmlExportResult(int PageCount, long BytesWritten);

/// <summary>Identifies the operation that prevented an HTML document from being exported.</summary>
public enum HtmlExportErrorKind
{
    /// <summary>The viewport, authored size or raster scale is invalid.</summary>
    InvalidSettings,
    /// <summary>The source does not provide eligible fresh roots, or the factory, layout or painter failed.</summary>
    InvalidSource,
    /// <summary>The content needs more room than the requested layout provides.</summary>
    Overflow,
    /// <summary>The drawing operation has no HTML representation.</summary>
    UnsupportedVisual,
    /// <summary>A required font or resource could not be resolved.</summary>
    ResourceUnavailable,
    /// <summary>The resolved font cannot be embedded as a permitted static TrueType face.</summary>
    FontNotEmbeddable,
    /// <summary>The caller's stream could not receive the document.</summary>
    DestinationFailure,
}

/// <summary>Describes an expected HTML export failure.</summary>
public sealed class HtmlExportException : Exception
{
    internal HtmlExportException(HtmlExportErrorKind kind, string message, int? pageNumber = null,
        string? controlName = null, Exception? innerException = null) : base(message, innerException)
    {
        Kind = kind;
        PageNumber = pageNumber;
        ControlName = controlName;
    }

    /// <summary>Gets the typed failure.</summary>
    public HtmlExportErrorKind Kind { get; }

    /// <summary>Gets the one-based page number when known.</summary>
    public int? PageNumber { get; }

    /// <summary>Gets the relevant control name or type when known.</summary>
    public string? ControlName { get; }
}
