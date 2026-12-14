using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Export;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    private LivePdfRequest? _livePdf;

    internal ValueTask<Result<PdfExportResult, Exception>> CaptureLivePdfAsync(PdfOptions options, Stream destination,
        CancellationToken cancellation)
    {
        if (_disposed || _livePdf is { Completion.Task.IsCompleted: false })
        {
            var error = new PdfExportException(PdfExportErrorKind.InvalidSource, "This showing cannot start another PDF capture.");
            return new(new Result<PdfExportResult, Exception>(error));
        }
        if (_livePdf is { } previous) { ReleaseLivePdf(previous); }
        var request = new LivePdfRequest(options, destination, cancellation);
        request.RegisterCancellation();
        _livePdf = request;
        return new(request.Completion.Task);
    }

    private bool PaintWithLivePdf(SurfaceRoot surface, Canvas canvas, Size pixels, float scale, bool copied)
    {
        if (_livePdf is not { WritingScheduled: false } request || request.Cancellation.IsCancellationRequested ||
            copied || surface.Owner.ActiveDesignSurface is not null || !CoversClient(surface.Damage, pixels))
        {
            return Paint(surface.Root, canvas, scale, surface.Damage);
        }
        PdfGeometry geometry;
        Rectangle client;
        try { geometry = LivePdfGeometry(request.Options, surface, pixels, scale, out client); }
        catch (PdfExportException error)
        {
            FailLivePdf(request, error);
            return Paint(surface.Root, canvas, scale, surface.Damage);
        }
        var document = new PdfDocument();
        var page = document.BeginPage(geometry, 1);
        page.ObservationBounds = client;
        page.BeginRegion(geometry.Content, geometry.Origin);

        canvas.PdfObservation = page;
        bool painted;
        try { painted = Paint(surface.Root, canvas, scale, surface.Damage); }
        finally { canvas.PdfObservation = null; }

        if (painted && _layoutFontGeneration == FontGeneration)
        {
            page.EndRegion();
            request.Candidate = new(document, page, geometry, PaintVersion + 1);
        }
        return painted;
    }

    private PdfGeometry LivePdfGeometry(PdfOptions options, SurfaceRoot surface, Size pixels, float scale, out Rectangle client)
    {
        float chrome = _host.Window?.ChromeTop ?? 0;
        SizeF size = _host.Configuration.Size;
        size.Height -= chrome;
        if ((options.AuthoredSize is { } authored && authored != size) ||
            (options.Theme is { } theme && !ReferenceEquals(theme, surface.EffectiveTheme)))
        {
            throw new PdfExportException(PdfExportErrorKind.InvalidSettings, "A shown Window uses the live client size and theme.");
        }
        var geometry = PdfGeometry.Create(options with { AuthoredSize = size });
        int top = Math.Clamp((int)Math.Round(chrome * scale, MidpointRounding.AwayFromZero), 0, pixels.Height);
        client = new Rectangle(0, top, pixels.Width, pixels.Height - top);
        float pointsPerPixel = geometry.PointsPerPixel * geometry.PixelsPerDip / scale;
        return geometry with
        {
            PointsPerPixel = pointsPerPixel,
            PixelsPerDip = scale,
            Pixels = client.Size,
            Origin = new PointF(geometry.Origin.X, geometry.Origin.Y - pointsPerPixel * client.Top)
        };
    }

    private static bool CoversClient(DamageRegion damage, Size pixels)
    {
        if (damage.Bounds != new Rectangle(Point.Empty, pixels)) { return false; }
        long area = 0;
        foreach (Rectangle rectangle in damage.Rectangles.Span) { area += (long)rectangle.Width * rectangle.Height; }
        return area == (long)pixels.Width * pixels.Height;
    }

    private void DiscardLivePdfCandidate()
    {
        if (_livePdf is { } request) { request.Candidate = null; }
    }

    private void CompleteLivePdf()
    {
        if (_livePdf is not { Candidate: { } candidate } request || candidate.Version != PresentedPaintVersion) { return; }
        if (candidate.Page.ObservationFailure is { } failure)
        {
            FailLivePdf(request, failure);
            return;
        }
        try
        {
            candidate.Page.ObservationBounds = null;
            if (candidate.Geometry.Footer.Height > 0)
            {
                CapturePdfFooter(candidate.Page, candidate.Geometry, new(1, 1, candidate.Geometry.LayoutSize));
            }
            request.Candidate = null;
            request.WritingScheduled = true;
            ScheduleLivePdfWrite(request, candidate.Document);
        }
        catch (PdfExportException error) { FailLivePdf(request, error); }
        catch (ResourceUnavailableException error) { FailLivePdf(request, error); }
    }

    // CompleteLivePdf also runs for ordinary frames. Create the callback only for accepted captures.
    private void ScheduleLivePdfWrite(LivePdfRequest request, PdfDocument document) =>
        _host.Application.Dispatcher.Post(() => WriteLivePdfAsync(request, document));

    private async ValueTask WriteLivePdfAsync(LivePdfRequest request, PdfDocument document)
    {
        if (!ReferenceEquals(_livePdf, request)) { return; }
        Stream? destination = request.TakeDestination();
        ReleaseLivePdf(request);
        if (destination is null) { return; }
        var lifetime = _host.Application.ExportOutputLifetime;
        using var retirement = lifetime.UnsafeRegister(static (state, token) =>
        {
            if (state is LivePdfRequest output)
            {
                var error = new OperationCanceledException("The Application ended during PDF output.", token);
                output.Completion.TrySetResult(new(error));
            }
        }, request);
        var writing = Application.WriteCapturedPdfAsync(document, 1, destination, request.Cancellation, lifetime).AsTask();
        await ((Task)writing).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        request.Completion.TrySetFromTask(writing);
    }

    private void RetireLivePdf()
    {
        if (_livePdf is { } request)
        {
            var error = new PdfExportException(PdfExportErrorKind.InvalidSource, "The Window closed before its PDF capture.");
            FailLivePdf(request, error);
        }
    }

    private void FailLivePdf(LivePdfRequest request, Exception error)
    {
        request.Fail(error);
        ReleaseLivePdf(request);
    }

    private void ReleaseLivePdf(LivePdfRequest request)
    {
        request.Unregister();
        if (ReferenceEquals(_livePdf, request)) { _livePdf = null; }
    }

    private sealed class LivePdfRequest(PdfOptions options, Stream destination, CancellationToken cancellation)
    {
        private Stream? _destination = destination;
        private CancellationTokenRegistration _registration;
        public PdfOptions Options { get; } = options;
        public CancellationToken Cancellation { get; } = cancellation;
        public TaskCompletionSource<Result<PdfExportResult, Exception>> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public LivePdfCandidate? Candidate { get; set; }
        public bool WritingScheduled { get; set; }

        public Stream? TakeDestination() => Interlocked.Exchange(ref _destination, null);

        public void RegisterCancellation() => _registration = Cancellation.UnsafeRegister(static state =>
        {
            if (state is LivePdfRequest request) { request.Fail(new OperationCanceledException(request.Cancellation)); }
        }, this);

        public void Unregister() => _ = _registration.Unregister();

        public void Fail(Exception error)
        {
            if (TakeDestination() is not null) { Completion.TrySetResult(new(error)); }
        }
    }

    private sealed record LivePdfCandidate(PdfDocument Document, PdfPageCapture Page, PdfGeometry Geometry, ulong Version);
}
