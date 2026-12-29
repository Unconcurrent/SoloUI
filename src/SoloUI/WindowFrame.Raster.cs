using System.Drawing;
using System.Runtime.InteropServices;
using SoloUI.Drawing;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    private readonly List<RasterScroll> _rasterScrolls = new(4);
    internal long RasterPaintedPixels { get; private set; }
    internal long ScrollMovedPixels { get; private set; }

    private void RunPaintFrame(SurfaceRoot window, IPlatformSurface? surface, IDirectRasterSurface? direct,
        Canvas canvas, PresentationTracker tracker, float scale)
    {
        var design = _host.Offscreen is null ? window.Owner.ActiveDesignSurface : null;
        bool designRing = PrepareDesignMove(window, scale);
        PrepareHoverPaint(window);
        bool ordinary = _designMove is null && design?.ToolboxTreePaint is null && design?.ToolboxPopupPaint is null;
        window.StageVisualCoverage(_needsCompleteRepaint, ordinary);
        Rectangle priorRing = _visibleRing;
        if (direct is not null && !designRing) { UpdateFocusRing(window, scale); }
        if (!TryAcquireFrameRaster(window, direct, tracker, out var raster)) { return; }
        PrepareDescriptionObservation(canvas, window.Damage);
        bool rasterCommitted = false;
        _terminalScrollApplied = false;
        try
        {
            canvas.SetRaster(raster);
            var pixelSize = raster.IsEmpty ? tracker.PixelSize : raster.Size;
            if (!ordinary || _needsCompleteRepaint) { _terminalPending?.Clear(); }
            _recordTerminalPaint = ordinary;
            if (!RenderFrame(window, direct, canvas, tracker, pixelSize, scale, priorRing, designRing, out bool changed)) { return; }
            _recordTerminalPaint = false;
            bool webPlacement = window.StageWebViews();
            if (direct is not null && changed && !PublishFrameRaster(window, canvas, direct)) { return; }

            rasterCommitted = true;
            if (changed) { CompleteRasterCommit(ordinary); }
            window.FrameCompleted();
            window.FinishVisualCoverage(commit: ordinary);
            window.Router.ResolveCursor();
            CompleteFramePresentation(window, surface, direct, changed, webPlacement);
            window.TextSelection.PublishChange();
        }
        finally
        {
            FinishDescriptionObservation(window, rasterCommitted);
            _recordTerminalPaint = false;
            if (!rasterCommitted) { InvalidateFailedScrollRaster(window); }
            _terminalCandidate?.Clear();
            _terminalScrollCandidates?.Clear();
            if (!raster.IsEmpty)
            {
                canvas.SetRaster(default);
                direct?.CancelRaster();
            }
            _rasterScrolls.Clear();
        }
    }

    private void CompleteFramePresentation(SurfaceRoot window, IPlatformSurface? surface, IDirectRasterSurface? direct,
        bool changed, bool webPlacement)
    {
        if (surface is null)
        {
            PresentedPaintVersion = PaintVersion;
            IsPresentationPending = false;
            PresentTerminalPaint();
            return;
        }
        if (direct is null) { Present(surface); }
        else if (changed) { MarkHandedOff(surface); }
        CompleteWebViewGeometry(window, surface, changed, webPlacement);
    }

    private void CompleteRasterCommit(bool ordinary)
    {
        if (!ordinary) { _terminalScrollEpoch++; }
        PaintVersion++;
        CommitTerminalScrollPaint();
        CommitTerminalPaint();
    }

    private void InvalidateFailedScrollRaster(SurfaceRoot window)
    {
        _terminalScrollEpoch++;
        if (!_terminalScrollApplied) { return; }
        _needsCompleteRepaint = true;
        IsPresentationPending = false;
        window.RequestFrame();
    }

    private void CompleteWebViewGeometry(SurfaceRoot window, IPlatformSurface surface, bool changed, bool webPlacement)
    {
        if (changed || !webPlacement || IsPresentationPending) { return; }
        if (surface.TryPublishWebViewGeometry()) { window.CommitWebViews(); }
        else { window.RequestFrame(); }
    }
    private bool TryAcquireFrameRaster(SurfaceRoot window, IDirectRasterSurface? direct, PresentationTracker tracker,
        out RasterPixels raster)
    {
        raster = default;
        if (direct is null || !HasRasterWork(window)) { return true; }
        if (direct.TryAcquireRaster(tracker, out raster)) { return true; }

        _host.IsDisplayReady = false;
        _host.IsFrameRequested = true;
        window.FinishVisualCoverage(commit: false);
        return false;
    }

    private bool HasRasterWork(SurfaceRoot window) => !window.Damage.IsEmpty || window.ScrollMoves.Count != 0 ||
        window.PaintRequests.Count != 0 || _hoverPaintDamage is { IsEmpty: false };

    private bool RenderFrame(SurfaceRoot window, IDirectRasterSurface? direct, Canvas canvas, PresentationTracker tracker,
        Size pixelSize, float scale, Rectangle priorRing, bool designRing, out bool changed)
    {
        ApplyScrollMoves(window, pixelSize, _image, scale, priorRing);
        CollectPaintRequests(window);
        CollectHoverPaint(window);
        if (direct is null && !designRing) { UpdateFocusRing(window, scale); }
        ApplyTerminalScrollMoves(window, pixelSize, tracker.Generation, scale, priorRing);
        window.ScrollMoves.Clear();

        // Saved coverage can extend beyond a resized target. Preparation, paint and presentation share these bounds.
        window.Damage.ClipTo(new Rectangle(Point.Empty, pixelSize));
        if (window.Viewport is { } visible) { window.Damage.ClipTo(visible); }

        bool copied = _rasterScrolls.Count > 0;
        changed = copied || !window.Damage.IsEmpty;
        if (changed)
        {
            DiscardLivePdfCandidate();
            if (direct is not null) { direct.PrepareRaster(window.Damage, CollectionsMarshal.AsSpan(_rasterScrolls)); }
            else if (!_needsCompleteRepaint && _image is { } image
                && (_host.Graphics is not null || window.Root is Window { EffectiveBackdrop.OpacityPercent: < 100 }
                    || _host.Offscreen is not null))
            {
                RasterPixels.Clear(image.WritablePixels, pixelSize.Width * 4, window.Damage.Rectangles.Span);
            }
        }
        if (changed) { RasterPaintedPixels += ScrollFrameTrace.Area(window.Damage.Rectangles.Span); }
        if (copied)
        {
            foreach (var move in _rasterScrolls)
            {
                ScrollMovedPixels += (long)move.Destination.Width * move.Destination.Height;
            }
            tracker.AddScrolls(CollectionsMarshal.AsSpan(_rasterScrolls));
            IsPresentationPending = true;
        }
        if (!changed) { return true; }
        if (ScrollFrameTrace.Log.IsEnabled())
        {
            ScrollFrameTrace.Log.Raster(ScrollFrameTrace.Area(window.Damage.Rectangles.Span));
        }
        return window.Damage.IsEmpty || PaintDamage(window, canvas, tracker, scale, copied);
    }

    private bool PublishFrameRaster(SurfaceRoot window, Canvas canvas, IDirectRasterSurface direct)
    {
        canvas.SetRaster(default);
        if (!_geometryChanged)
        {
            if (direct.TryPublishRaster()) { return true; }
            _host.IsDisplayReady = false;
            _host.IsFrameRequested = true;
        }
        _needsCompleteRepaint = true;
        DiscardLivePdfCandidate();
        IsPresentationPending = false;
        window.FinishVisualCoverage(commit: false);
        window.RequestFrame();
        return false;
    }
}
