using System.Drawing;
using SoloUI.Export;

namespace SoloUI;

public sealed partial class Application
{
    /// <summary>Captures pages on the UI thread and writes a PDF to the caller's open stream.</summary>
    /// <remarks>
    /// A seekable stream must be empty. The writer leaves the destination open.
    /// Application shutdown cancels output from a shown Window. An issued write can still leave a partial destination.
    /// </remarks>
    public ValueTask<Result<PdfExportResult, Exception>> WritePdfAsync(
        ExportSource source, Stream destination, PdfOptions options, CancellationToken cancellationToken = default)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(options);
            VerifyRunningAccess();
            cancellationToken.ThrowIfCancellationRequested();
            var destinationFailure = CheckPdfDestination(destination);
            if (destinationFailure is not null) { return PdfFailure(destinationFailure); }
            if (source.LiveWindow is not { } window) { return WriteOwnedPdfAsync(source, destination, options, cancellationToken); }

            if (options.Layout != PdfPageLayout.Fit)
            {
                return PdfFailure(new PdfExportException(PdfExportErrorKind.InvalidSettings, "A shown Window requires Fit layout."));
            }
            _ = PdfGeometry.Create(options with { AuthoredSize = options.AuthoredSize ?? new SizeF(1, 1) });
            if (window.Host is not { } host || !ReferenceEquals(host.Application, this))
            {
                return PdfFailure(new PdfExportException(PdfExportErrorKind.InvalidSource, "Use a Window shown by this Application."));
            }
            return host.Frame.CaptureLivePdfAsync(options, destination, cancellationToken);
        }
        catch (Exception error) when (error is PdfExportException or OperationCanceledException) { return PdfFailure(error); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return ValueTask.FromException<Result<PdfExportResult, Exception>>(error);
        }
    }

    private static ValueTask<Result<PdfExportResult, Exception>> PdfFailure(Exception error) =>
        new(new Result<PdfExportResult, Exception>(error));

    private async ValueTask<Result<PdfExportResult, Exception>> WriteOwnedPdfAsync(ExportSource source, Stream destination,
        PdfOptions options, CancellationToken cancellationToken)
    {
        var pdf = new PdfDocument();
        int pageCount = source.PageCount;
        try
        {
            var geometry = PdfGeometry.Create(options);
            if (source.CreateFlow is { } createFlow)
            {
                pageCount = CapturePdfFlow(createFlow, options, geometry, pdf, cancellationToken);
            }
            else if (source.CreatePage is { } createPage)
            {
                for (int index = 0; index < pageCount; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var context = new ExportPageContext(index + 1, pageCount, geometry.LayoutSize);
                    CapturePdfPage(createPage, options, geometry, context, pdf);
                }
            }
        }
        catch (Exception error) when (error is PdfExportException or OperationCanceledException) { return new(error); }
        return await WriteCapturedPdfAsync(pdf, pageCount, destination, cancellationToken);
    }

    internal static async ValueTask<Result<PdfExportResult, Exception>> WriteCapturedPdfAsync(PdfDocument pdf, int pageCount,
        Stream destination, CancellationToken cancellationToken, CancellationToken outputLifetime = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            outputLifetime.ThrowIfCancellationRequested();
            pdf.Seal(cancellationToken);
            long bytes = await pdf.WriteAsync(destination, cancellationToken, outputLifetime);
            return new(new PdfExportResult(pageCount, bytes));
        }
        catch (Exception error) when (error is PdfExportException or OperationCanceledException) { return new(error); }
        catch (Exception error) when (error is IOException or NotSupportedException or ObjectDisposedException)
        {
            return new(new PdfExportException(PdfExportErrorKind.DestinationFailure, "The PDF destination rejected the document.",
                innerException: error));
        }
    }

    private static PdfExportException? CheckPdfDestination(Stream destination)
    {
        try
        {
            return destination.CanWrite && (!destination.CanSeek || (destination.Position == 0 && destination.Length == 0))
                ? null
                : new(PdfExportErrorKind.DestinationFailure, "The PDF destination must be open, writable and empty.");
        }
        catch (Exception error) when (error is IOException or NotSupportedException or ObjectDisposedException)
        {
            return new(PdfExportErrorKind.DestinationFailure, "The PDF destination could not be checked.", innerException: error);
        }
    }

    private void CapturePdfPage(Func<ExportPageContext, Control> createPage, PdfOptions options, PdfGeometry geometry,
        ExportPageContext context, PdfDocument pdf)
    {
        var capture = pdf.BeginPage(geometry, context.PageNumber);
        try
        {
            _ = WithPdfRoot(createPage(context), options, geometry, context.PageNumber, frame =>
            {
                frame.CapturePdf(capture, geometry, context);
                return 1;
            });
        }
        catch (ResourceUnavailableException error)
        {
            throw new PdfExportException(PdfExportErrorKind.FontUnavailable, "A resource needed to lay out the PDF is unavailable.",
                context.PageNumber, capture.ControlName, error);
        }
        catch (Exception error) when (error is not (PdfExportException or OperationCanceledException or OutOfMemoryException))
        {
            throw new PdfExportException(PdfExportErrorKind.InvalidSource, "The page factory, layout or paint failed.",
                context.PageNumber, capture.ControlName, error);
        }
    }

    private int CapturePdfFlow(Func<ExportFlowDocument> createFlow, PdfOptions options, PdfGeometry geometry,
        PdfDocument pdf, CancellationToken cancellationToken)
    {
        if (options.Layout != PdfPageLayout.Reflow)
        {
            throw new PdfExportException(PdfExportErrorKind.InvalidSettings, "A flow document needs Reflow layout.");
        }
        PdfPageCapture? capture = null;
        int pageNumber = 1;
        try
        {
            var document = createFlow();
            return WithPdfRoot(document?.Root, options, geometry, pageNumber, frame =>
            {
                if (document?.Blocks is not { } blocks)
                {
                    throw new PdfExportException(PdfExportErrorKind.InvalidSource, "Declare the flow document's blocks.", 1);
                }
                ExportFlowBlock[] declarations = [.. blocks];
                frame.LayoutPdfFlow(geometry);
                var pages = PdfFlowPlanner.Plan(document.Root, declarations, frame, geometry, cancellationToken);
                for (int index = 0; index < pages.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    pageNumber = index + 1;
                    capture = pdf.BeginPage(geometry, pageNumber);
                    frame.CapturePdfFlowPage(capture, geometry, new(pageNumber, pages.Count, geometry.LayoutSize), pages[index]);
                }
                return pages.Count;
            });
        }
        catch (ResourceUnavailableException error)
        {
            throw new PdfExportException(PdfExportErrorKind.FontUnavailable, "A resource needed to lay out the PDF is unavailable.",
                pageNumber, capture?.ControlName, error);
        }
        catch (Exception error) when (error is not (PdfExportException or OperationCanceledException or OutOfMemoryException))
        {
            throw new PdfExportException(PdfExportErrorKind.InvalidSource, "The flow factory, layout or paint failed.",
                pageNumber, capture?.ControlName, error);
        }
    }

    private int WithPdfRoot(Control? control, PdfOptions options, PdfGeometry geometry, int pageNumber,
        Func<WindowFrame, int> capture)
    {
        if (!IsFreshExportRoot(control))
        {
            throw new PdfExportException(PdfExportErrorKind.InvalidSource, "Return a fresh detached control or Window.",
                pageNumber, control?.Name);
        }
        return WithExportRoot(control, options.Theme, geometry.PixelsPerDip, capture);
    }
}
