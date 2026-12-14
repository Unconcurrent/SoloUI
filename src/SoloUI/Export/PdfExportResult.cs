namespace SoloUI.Export;

/// <summary>Describes the complete PDF written to the caller's stream.</summary>
public readonly record struct PdfExportResult(int PageCount, long BytesWritten);

/// <summary>Identifies the operation that prevented a PDF from being exported.</summary>
public enum PdfExportErrorKind
{
    /// <summary>The paper, layout or raster settings are invalid.</summary>
    InvalidSettings,
    /// <summary>A factory did not provide an eligible fresh root or it failed during capture.</summary>
    InvalidSource,
    /// <summary>The content cannot fit the available page.</summary>
    Overflow,
    /// <summary>The painter uses drawing unsupported by the PDF target.</summary>
    UnsupportedVisual,
    /// <summary>The shaped font could not be resolved.</summary>
    FontUnavailable,
    /// <summary>The shaped font cannot be embedded in the supported format or under its embedding permissions.</summary>
    FontNotEmbeddable,
    /// <summary>The destination rejected PDF bytes.</summary>
    DestinationFailure,
}

/// <summary>Describes an expected PDF export failure.</summary>
public sealed class PdfExportException : Exception
{
    internal PdfExportException(PdfExportErrorKind kind, string message, int? pageNumber = null,
        string? controlName = null, Exception? innerException = null) : base(message, innerException)
    {
        Kind = kind;
        PageNumber = pageNumber;
        ControlName = controlName;
    }

    /// <summary>Gets the typed failure.</summary>
    public PdfExportErrorKind Kind { get; }

    /// <summary>Gets the one-based page number when known.</summary>
    public int? PageNumber { get; }

    /// <summary>Gets the relevant control name or type when known.</summary>
    public string? ControlName { get; }
}
