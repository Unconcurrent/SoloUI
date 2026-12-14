using System.Drawing;

namespace SoloUI.Export;

/// <summary>Fresh export content or a shown Window to capture on the application dispatcher.</summary>
public sealed class ExportSource
{
    private ExportSource(int pageCount, Func<ExportPageContext, Control> createPage)
    {
        PageCount = pageCount;
        CreatePage = createPage;
    }

    private ExportSource(Func<ExportFlowDocument> createDocument) => CreateFlow = createDocument;

    private ExportSource(Window window)
    {
        LiveWindow = window;
        PageCount = 1;
    }

    /// <summary>Fits the client area from the next complete frame presented by a shown Window into a PDF page.</summary>
    /// <remarks>
    /// Use Fit with the frame's size and theme. A quiet window may not produce a complete frame until it is resized.
    /// Cancellation and closing the showing settle a pending capture.
    /// </remarks>
    public static ExportSource FromWindow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return new(window);
    }

    /// <summary>Exports a fresh, detached control or the client area of a fresh Window.</summary>
    public static ExportSource FromControl(Func<Control> createRoot)
    {
        ArgumentNullException.ThrowIfNull(createRoot);
        return new(1, _ => createRoot());
    }

    /// <summary>Creates and lays out each page independently, in one-based page order.</summary>
    public static ExportSource FromPages(int pageCount, Func<ExportPageContext, Control> createPage)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageCount);
        ArgumentNullException.ThrowIfNull(createPage);
        return new(pageCount, createPage);
    }

    /// <summary>Creates one fresh PDF document and reflows it at the printable width before planning its pages.</summary>
    public static ExportSource FromFlow(Func<ExportFlowDocument> createDocument)
    {
        ArgumentNullException.ThrowIfNull(createDocument);
        return new(createDocument);
    }

    internal int PageCount { get; }
    internal Func<ExportPageContext, Control>? CreatePage { get; }
    internal Func<ExportFlowDocument>? CreateFlow { get; }
    internal Window? LiveWindow { get; }
}

/// <summary>The one-based page number, total page count, and actual logical size offered to layout.</summary>
public readonly record struct ExportPageContext(int PageNumber, int PageCount, SizeF LayoutSize);
