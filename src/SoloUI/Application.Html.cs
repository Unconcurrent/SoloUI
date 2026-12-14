using SoloUI.Export;

namespace SoloUI;

public sealed partial class Application
{
    /// <summary>Captures fresh Window clients or Controls and writes self-contained UTF-8 HTML to the open stream.</summary>
    /// <remarks>
    /// Factories run on the application dispatcher and receive their actual logical layout size. Use an empty writable
    /// destination. The writer leaves it open. The source must provide one or more explicit fresh roots.
    /// Ordinary text uses embedded, permitted static TrueType faces. Custom paint is embedded as raster artwork.
    /// Application shutdown cancels a pending result. A write already issued to the destination can still complete.
    /// </remarks>
    public ValueTask<Result<HtmlExportResult, Exception>> WriteHtmlAsync(
        ExportSource source, Stream destination, HtmlOptions options, CancellationToken cancellationToken = default)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(options);
            VerifyRunningAccess();
            cancellationToken.ThrowIfCancellationRequested();
            CheckHtmlDestination(destination);
            if (source.CreatePage is not { } createPage)
            {
                throw new HtmlExportException(HtmlExportErrorKind.InvalidSource,
                    "HTML needs a fresh Control, fresh Window, or ordered fresh page factories.");
            }

            var geometry = HtmlGeometry.Create(options);
            var document = new HtmlDocument();
            for (int index = 0; index < source.PageCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var context = new ExportPageContext(index + 1, source.PageCount, geometry.LayoutSize);
                CaptureHtmlPage(createPage, options, geometry, context, document);
            }
            byte[] bytes = document.Encode(cancellationToken);
            var completion = new TaskCompletionSource<Result<HtmlExportResult, Exception>>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _ = WriteHtmlOutputAsync(destination, bytes, source.PageCount, completion, cancellationToken);
            return new(completion.Task);
        }
        catch (Exception error) when (error is HtmlExportException or OperationCanceledException)
        {
            return new(new Result<HtmlExportResult, Exception>(error));
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return ValueTask.FromException<Result<HtmlExportResult, Exception>>(error);
        }
    }

    private void CaptureHtmlPage(Func<ExportPageContext, Control> createPage, HtmlOptions options, HtmlGeometry geometry,
        ExportPageContext context, HtmlDocument document)
    {
        var page = new HtmlPageCapture(document, geometry, context.PageNumber);
        try
        {
            var control = createPage(context);
            if (!IsFreshExportRoot(control))
            {
                throw new HtmlExportException(HtmlExportErrorKind.InvalidSource, "Return a fresh detached control or Window.",
                    context.PageNumber, control?.Name);
            }

            _ = WithExportRoot(control, options.Theme, geometry.RasterScale, frame =>
            {
                if (!frame.LayoutExportPage(geometry.LayoutSize, geometry.RasterScale))
                {
                    throw new HtmlExportException(HtmlExportErrorKind.Overflow, "The export root exceeds its layout size.",
                        context.PageNumber, control.Name);
                }
                frame.PaintExportPage(page, geometry.Pixels, geometry.RasterScale);
                return 0;
            });
            document.AddPage(page.Finish());
        }
        catch (ResourceUnavailableException error)
        {
            throw new HtmlExportException(HtmlExportErrorKind.ResourceUnavailable, "A resource needed for HTML export is unavailable.",
                context.PageNumber, page.ControlName, error);
        }
        catch (Exception error) when (error is not (HtmlExportException or OperationCanceledException or OutOfMemoryException))
        {
            throw new HtmlExportException(HtmlExportErrorKind.InvalidSource, "The HTML page factory, layout or paint failed.",
                context.PageNumber, page.ControlName, error);
        }
    }

    private async Task WriteHtmlOutputAsync(Stream destination, byte[] bytes, int pages,
        TaskCompletionSource<Result<HtmlExportResult, Exception>> completion, CancellationToken cancellationToken)
    {
        var lifetime = ExportOutputLifetime;
        using var retirement = lifetime.UnsafeRegister(static (state, token) =>
        {
            if (state is TaskCompletionSource<Result<HtmlExportResult, Exception>> pending)
            {
                pending.TrySetResult(new(new OperationCanceledException("The Application ended during HTML output.", token)));
            }
        }, completion);
        var writing = WriteHtmlBytesAsync(destination, bytes, pages, lifetime, cancellationToken);
        await ((Task)writing).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        completion.TrySetFromTask(writing);
    }

    private static async Task<Result<HtmlExportResult, Exception>> WriteHtmlBytesAsync(Stream destination, byte[] bytes, int pages,
        CancellationToken lifetime, CancellationToken cancellationToken)
    {
        try
        {
            lifetime.ThrowIfCancellationRequested();
            cancellationToken.ThrowIfCancellationRequested();
            await destination.WriteAsync(bytes, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new(new HtmlExportResult(pages, bytes.Length));
        }
        catch (OperationCanceledException error) { return new(error); }
        catch (Exception error) when (error is IOException or NotSupportedException or ObjectDisposedException)
        {
            return new(new HtmlExportException(HtmlExportErrorKind.DestinationFailure,
                "The HTML destination rejected the document.", innerException: error));
        }
    }

    private static void CheckHtmlDestination(Stream destination)
    {
        try
        {
            if (destination.CanWrite && (!destination.CanSeek || (destination.Position == 0 && destination.Length == 0))) { return; }
        }
        catch (Exception error) when (error is IOException or NotSupportedException or ObjectDisposedException)
        {
            throw new HtmlExportException(HtmlExportErrorKind.DestinationFailure, "The HTML destination could not be checked.",
                innerException: error);
        }
        throw new HtmlExportException(HtmlExportErrorKind.DestinationFailure, "The HTML destination must be open, writable and empty.");
    }
}
