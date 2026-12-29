using System.Drawing;
using System.Runtime.CompilerServices;
using SoloUI.Drawing;
using SoloUI.Platform;

namespace SoloUI;

/// <summary>
/// One window's frame state and frame: the window image, its canvas and the presentation tracker, and the steps of section
/// 14 run in order: layout, damage, paint, present.
/// </summary>
/// <remarks>
/// Painting runs synchronously on the UI thread. Each damaged control is painted with the canvas at its integer physical
/// origin and clipped to itself and every ancestor, in tree order, so children paint over parents. An exception from a
/// control's paint is reported through the application's event boundary. Loss of an essential framework resource ends
/// the frame before it reaches presentation.
/// </remarks>
internal sealed partial class WindowFrame : IDisposable
{
    private readonly WindowHost _host;
    private PresentationTracker? _tracker;
    private Bitmap? _image;
    private Canvas? _canvas;
    private Rectangle _ringBounds;
    private Rectangle _visibleRing;
    private Text.TextRenderer? _text;
    private Theme? _textTheme;
    private Theme? _chromeTheme;
    private long _layoutFontGeneration = -1;
    private bool _disposed;
    private bool _needsCompleteRepaint;
    private bool _geometryChanged;
    private bool _usesDirectRaster;

    public WindowFrame(WindowHost host) => _host = host;

    /// <summary>
    /// Gets the surface's text renderer, made on first use from the application's shared layout cache, and brought to the
    /// surface's current scale and the window's current effective theme on every access, so measuring between frames
    /// uses the same context the next frame paints with. Null once the surface is retired, which releases the renderer
    /// and its glyph storage however long the host stays referenced.
    /// </summary>
    public Text.TextRenderer? TextRenderer
    {
        get
        {
            if (_disposed)
            {
                return null;
            }

            var text = _text ??= CreateTextRenderer();
            UpdateTextContext(_host.Root.Scale, _host.Root.EffectiveTheme);
            return text;
        }
    }

    private Text.TextRenderer CreateTextRenderer()
    {
        _textTheme = _host.Root.EffectiveTheme;
        return new Text.TextRenderer(_host.Application.TextLayouts, _host.Root.Scale, _textTheme);
    }

    /// <summary>Gets the window image, the authoritative current picture, or <see langword="null"/> before the first frame.</summary>
    public Bitmap? Image => _image;
    internal bool StraightRgba => _canvas?.StraightRgba == true;
    internal bool HasPresentedImage => !_needsCompleteRepaint && !_geometryChanged && !_usesDirectRaster && _image is not null;

    /// <summary>Gets whether presented damage is still waiting for a free native buffer.</summary>
    public bool IsPresentationPending { get; private set; }

    /// <summary>Gets the version of the latest completed content paint.</summary>
    internal ulong PaintVersion { get; private set; }

    /// <summary>Gets the paint version of the most recent successful native handoff.</summary>
    internal ulong PresentedPaintVersion { get; private set; }

    /// <summary>Retires the old image for handoff before layout and paint run for the confirmed geometry.</summary>
    public void InvalidateGeometry() => _geometryChanged = true;

    internal void InvalidateBackdrop()
    {
        _needsCompleteRepaint = true;
        IsPresentationPending = false;
        DiscardLivePdfCandidate();
    }

    // The scene can move beneath a stationary pointer even when nothing in the control tree has changed.
    // Sample it first. Reuse the previous overlay only if it is still current after the callback.
    internal void RunGpu(IPlatformSurface surface)
    {
        if (_host.Window is not GPUWindow window) return;
        window.ThreeJSView.BeforeLayout?.Invoke();
        if (_disposed || _host.IsRetiring || _host.Native != surface) return;
        PrepareMovement();
        if (_host.Root.NeedsFrame) Run();
        else Present(surface);
    }

    /// <summary>Runs one frame for the window.</summary>
    public void Run()
    {
        var window = _host.Root;
        var surface = _host.Native;
        if (_disposed || !_host.IsConfigured || surface is null && _host.Offscreen is null)
        {
            return;
        }

        var configuration = _host.Configuration;
        var direct = DirectRaster(surface);
        if (_usesDirectRaster != (direct is not null))
        {
            _usesDirectRaster = direct is not null;
            _geometryChanged = true;
        }

        var theme = window.EffectiveTheme;
        UpdateChromeTheme(window, surface, theme);
        UpdateTextContext(configuration.Scale, theme);
        EnsureImage(_host.Graphics is not null ? 1 : surface?.BufferCount ?? 1, configuration.PixelSize, window);
        Layout(window, configuration.Size);
        window.ArrangeExposed();
        _host.Window?.ArrangeClientMaterial(new Rectangle(Point.Empty, configuration.PixelSize), window.Damage);
        var design = _host.Offscreen is null ? window.Owner.ActiveDesignSurface : null;
        design?.LayoutSettled?.Invoke();
        if (window.Root is Popup) { design?.PopupLayoutSettled?.Invoke(_host); }
        window.Router.RevalidateStockDragHit();
        window.TextSelection.RebuildOrder(window.Root);
        if (surface is not null) window.PrepareWebViews(surface, configuration.PixelSize, configuration.Scale);
        if (_canvas is not { } canvas || _tracker is not { } tracker)
        {
            CompleteEmptyFrame(window, surface);
            return;
        }

        if (direct is not null && _host.IsContentLost)
        {
            _host.IsContentLost = false;
            tracker.StartGeneration(tracker.PixelSize);
            _needsCompleteRepaint = true;
        }
        if (_needsCompleteRepaint)
        {
            if (_image is { } image) { image.WritablePixels.Clear(); }
            window.Damage.Set(new Rectangle(Point.Empty, tracker.PixelSize));
        }

        RunPaintFrame(window, surface, direct, canvas, tracker, configuration.Scale);
    }

    private IDirectRasterSurface? DirectRaster(IPlatformSurface? surface) =>
        _host.Graphics is null && !IsDesignerViewZoomed && !_host.Application.IsInspectionActive
            ? surface as IDirectRasterSurface : null;

    private void UpdateChromeTheme(SurfaceRoot window, IPlatformSurface? surface, Theme theme)
    {
        if (ReferenceEquals(_chromeTheme, theme)) return;
        if (surface is IPlatformWindow native) native.SetCaptionDark(theme.PrefersLightCaptionGlyphs);
        else if (surface is IPlatformPopup nativePopup && window.Root is Popup popup)
            nativePopup.SetCornerRadius(popup.PresentationCornerRadius * _host.Zoom);
        _chromeTheme = theme;
    }

    private void CompleteEmptyFrame(SurfaceRoot window, IPlatformSurface? surface)
    {
        // Minimized and zero-size content has no raster to publish.
        _needsCompleteRepaint = false;
        window.ScrollMoves.Clear();
        window.PaintRequests.Clear();
        window.HoverPaintRequests.Clear();
        if (surface is not null && window.StageWebViews() && surface.TryPublishWebViewGeometry()) window.CommitWebViews();
        window.Damage.Clear();
        window.FrameCompleted();
        window.TextSelection.PublishChange();
    }

    private bool PaintDamage(SurfaceRoot window, Canvas canvas, PresentationTracker tracker, float scale, bool copied)
    {
        // Revalidate hover in input order when the painted scene changes beneath a stationary pointer.
        window.Router.RequestHoverRefresh();
        if (!PaintWithLivePdf(window, canvas, tracker.PixelSize, scale, copied))
        {
            window.FinishVisualCoverage(commit: false);
            window.TextSelection.PublishChange();
            return false;
        }
        if (_layoutFontGeneration != FontGeneration)
        {
            // Shaping can reject a face during paint. Keep the frame out of presentation until layout catches up.
            window.FinishVisualCoverage(commit: false);
            _needsCompleteRepaint = true;
            IsPresentationPending = false;
            window.RequestFrame();
            return false;
        }

        PaintFocusRing(window, canvas, scale, window.Damage);
        PaintToolboxPopup(window, canvas, scale);
        _host.Desktop?.Paint(canvas, scale, window.Damage);
        MaskCaptionCorners(window, scale);
        tracker.AddDamage(window.Damage.Rectangles.Span);
        window.Damage.Clear();
        _needsCompleteRepaint = false;
        IsPresentationPending = true;
        return true;
    }

    /// <summary>Hands pending damage to a free native buffer, after a frame or when the system freed one.</summary>
    public void Present(IPlatformSurface surface)
    {
        // Buffer availability may reach this path before layout. Only a fully painted image for the current geometry
        // can be submitted or reused to restore lost native storage.
        if (_usesDirectRaster || _geometryChanged || _needsCompleteRepaint) { return; }
        // Lost content is restored before anything is handed over, so a freed buffer never receives an older generation's
        // partial damage over a blank surface.
        RestoreLostContent();
        if (_host.Graphics is { } gpu && _image is not null && _tracker is not null)
        {
            if (!_host.IsDisplayReady)
            {
                IsPresentationPending = true;
                return;
            }
            gpu.Present(_host, _tracker, _image.Pixels);
            if (!_host.IsRetiring) { MarkHandedOff(surface); }
            return;
        }
        if (!IsPresentationPending || _image is null || _tracker is null)
        {
            return;
        }

        _host.Root.StageWebViews();
        if (surface.TryPresent(_tracker, ReadViewPixels(_image, _tracker))) { MarkHandedOff(surface); }
    }

    private void MarkHandedOff(IPlatformSurface surface)
    {
        _host.Root.CommitWebViews();
        PresentedPaintVersion = PaintVersion;
        _cyclesWindow = 0;
        if (_cycleSubmission is { } native && native.Version == PresentedPaintVersion && TerminalCyclesTrace.Log.IsEnabled())
        {
            _cyclesWindow = native.Window;
            TerminalCyclesTrace.Log.Accepted(_cyclesWindow, (long)PresentedPaintVersion, native.Width, native.Height, native.Route);
        }
        _cycleSubmission = null;
        PresentTerminalPaint();
        CompleteLivePdf();
        PresentedToolboxPopupRevision = _paintedToolboxPopupRevision;
        IsPresentationPending = false;
        _host.IsDisplayReady = false;
        surface.RequestFrame();
    }

    private long _cyclesWindow;
    private (long Window, ulong Version, int Width, int Height, int Route)? _cycleSubmission;

    internal void NoteCyclesSubmission(nint handle, Size size, int route)
    {
        if (size.Width > 0 && size.Height > 0)
            _cycleSubmission = ((long)handle, PaintVersion, size.Width, size.Height, route);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // Terminal: a suspended handler may keep the host alive, but nothing the surface owned stays with it. The
        // application's layout cache is shared and stays.
        _disposed = true;
        EndMovement();
        var failures = _host.Root.RetireWebViews();
        _terminalPending?.Clear();
        _terminalCandidate?.Clear();
        RetireDescriptionObservation();
        RetireLivePdf();
        _image?.Dispose();
        RetireDesignerImage();
        _image = null;
        _canvas = null;
        _text = null;
        _textTheme = null;
        _designMove = null;
        failures.ThrowIfAny();
    }

    // The renderer's glyph masks follow the surface scale and its theme metrics the window's theme; the shared logical
    // layouts stay as they are.
    private void UpdateTextContext(float scale, Theme theme)
    {
        if (_text is not { } text)
        {
            return;
        }

        if (text.Scale != scale)
        {
            text.SetScale(scale);
        }

        if (!ReferenceEquals(_textTheme, theme))
        {
            text.SetTheme(theme);
            _textTheme = theme;
        }
    }

    // Section 14: content lost without a size or scale change starts a new presentation generation at the same size, so
    // every buffer gets full damage and fresh native buffers, and the authoritative image is presented again as it is.
    private void RestoreLostContent()
    {
        if (!_host.IsContentLost)
        {
            return;
        }

        _host.IsContentLost = false;
        if (_tracker is { } tracker && _image is { } image)
        {
            tracker.StartGeneration(new Size(image.Width, image.Height));
            IsPresentationPending = true;
        }
    }

    private long FontGeneration => _text?.FontGeneration ?? 0;

    internal void SettleCurrentLayout(SurfaceRoot window) => Layout(window, _host.Configuration.Size);

    private void Layout(SurfaceRoot window, SizeF size)
    {
        long generation = FontGeneration;
        if (_layoutFontGeneration < 0) { _layoutFontGeneration = generation; }
        do
        {
            if (_layoutFontGeneration != generation)
            {
                // A rejected face can change intrinsic sizes throughout the tree under the same font requests.
                window.Root.Invalidate(Affects.Inherited);
                _needsCompleteRepaint = true;
                _layoutFontGeneration = generation;
            }

            LayoutTree(window, size);
            generation = FontGeneration;
        }
        while (_layoutFontGeneration != generation);
    }

    private static void LayoutTree(SurfaceRoot window, SizeF size)
    {
        // The window's size comes from the system, so it is measured and arranged at exactly that size.
        if (NeedsRootArrangement(window.Root, size))
        {
            window.Root.MeasureSurface(size);
            window.Root.ArrangeExact(new RectangleF(PointF.Empty, size));
            return;
        }

        window.Root.LayoutChanges();
    }

    // Match the configured slot before device rounding so fixed-size descendants can settle through incremental layout.
    internal static bool NeedsRootArrangement(Control root, SizeF size) =>
        !root.HasSurfaceMeasure(size) || !root.HasExactLayoutSlot(new RectangleF(PointF.Empty, size));

    private void CollectPaintRequests(SurfaceRoot window)
    {
        foreach (var control in window.PaintRequests)
        {
            if (control.Surface == window && control.Visible)
            {
                window.AddDamage(DesignMoveClip(control));
            }
        }

        window.PaintRequests.Clear();
    }

    private void EnsureImage(int buffers, Size pixelSize, SurfaceRoot window)
    {
        if (!_geometryChanged) { return; }

        // The geometry change owns a fresh image and native buffer generation, including equal-pixel scale changes.
        // Providers retire their old storage as slots become free.
        _image?.Dispose();
        RetireDesignerImage();
        _image = null;
        _canvas = null;
        _tracker ??= new PresentationTracker(buffers, rectangleCapacity: 64);
        _tracker.StartGeneration(pixelSize);
        _host.IsContentLost = false;
        _geometryChanged = false;
        IsPresentationPending = false;
        if (pixelSize.Width <= 0 || pixelSize.Height <= 0)
        {
            return;
        }

        var text = TextRenderer;
        if (_usesDirectRaster) { _canvas = new Canvas(pixelSize, text); }
        else
        {
            _image = new Bitmap(pixelSize.Width, pixelSize.Height);
            _canvas = text is not null ? new Canvas(_image, text) : new Canvas(_image);
            _canvas.StraightRgba = _host.Native?.PresentsStraightRgba == true && !IsDesignerViewZoomed;
        }
        window.Root.MarkMeasureDirty();
        _needsCompleteRepaint = true;
    }

    // Tree traversal and raster loops run many times in the first frame, before tiered compilation catches up.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool Paint(Control control, Canvas canvas, float scale, DamageRegion damage, Point shift = default,
        Rectangle? parentClip = null)
    {
        var bounds = DesignPaintBounds(control, ref shift);
        if ((!control.Visible && _designMove?.Geometry?.ShowsScrollPart(control) != true) ||
            bounds.Width <= 0 || bounds.Height <= 0 || !damage.Bounds.IntersectsWith(bounds))
        {
            return true;
        }

        var clip = parentClip is { } parent ? Rectangle.Intersect(parent, bounds) : bounds;
        if (clip.Width <= 0 || clip.Height <= 0 || !damage.Intersects(clip)) { return true; }

        if (control.RetainsLayer && CanComposite(canvas, control, bounds, shift) && LayerFor(control) is { } layer)
        {
            return PaintMoving(layer, canvas, scale, damage, bounds, clip);
        }

        bool composed = control.HasVisualComposition;
        if (!PaintLayer(control, canvas, scale, damage, clip, shift, composed, false)) { return false; }
        foreach (Control child in control.Children)
        {
            if (!Paint(child, canvas, scale, damage, shift, clip)) { return false; }
        }
        return !composed || !HasFrameOverlay(control) || PaintLayer(control, canvas, scale, damage, clip, shift, true, true);
    }

    // Keep the canvas state and the application paint exception boundary local
    // to one layer. Neither needs to stay on the stack for child traversal.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool PaintLayer(Control control, Canvas canvas, float scale, DamageRegion damage, Rectangle clip,
        Point shift, bool composed, bool overlay)
    {
        var nativeOrigin = control.Visible ? control.LayoutPhysicalOrigin
            : (X: (long)control.PhysicalBounds.X, Y: (long)control.PhysicalBounds.Y);
        var origin = (X: nativeOrigin.X + shift.X, Y: nativeOrigin.Y + shift.Y);
        var clippedDamage = Rectangle.Intersect(clip, damage.Bounds);
        var localDamage = new RectangleF((float)(LayoutRounding.SubtractPhysical(clippedDamage.X, origin.X) / scale),
            (float)(LayoutRounding.SubtractPhysical(clippedDamage.Y, origin.Y) / scale),
            clippedDamage.Width / scale, clippedDamage.Height / scale);
        canvas.ExportTarget?.EnterControl(control);
        canvas.BeginPaintAt(new PhysicalPoint(origin.X, origin.Y), scale, damage.Rectangles);
        try
        {
            try
            {
                using (canvas.ClipPhysical(clip))
                {
                    using var observationScope = new Control.PaintScope(control, overlay, damage, clip);
                    var state = DesignMovePaintState(control);
                    var context = new PaintContext(canvas, localDamage, _host.Root.EffectiveTheme, state, control.Font);
                    if (overlay) { PaintProjectedOverlay(control, context); }
                    else if (composed) { PaintContent(control, context); }
                    // Behaviour-only controls keep their existing painter until it is migrated to visual parts.
                    else if (!PaintProjectedBackground(control, context, scale))
                    {
                        if (canvas.ExportCapture is { } capture && !control.HasInvariantHoverPaint)
                        {
                            capture.PaintRaster(control, context);
                        }
                        else if (canvas.PdfObservation is { } observation && !control.HasInvariantHoverPaint)
                        {
                            observation.ObserveRaster(control, context);
                        }
                        else { control.PaintForFrame(context); }
                    }
                }
                canvas.EndPaint();
            }
            finally { canvas.AbortPaint(); }
        }
        catch (Exception exception) when (canvas.ExportCapture is null &&
            exception is not ResourceUnavailableException { IsFrameworkFailure: true })
        {
            var root = _host.Root;
            _needsCompleteRepaint = true;
            IsPresentationPending = false;
            root.Damage.Clear();
            root.FrameCompleted();
            // A handler can schedule recovery. Keep that request, but do not retry a bad painter unprompted.
            _host.Application.Boundary.ReportCaught(exception);
            return false;
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void PaintContent(Control control, in PaintContext context)
    {
        if (PaintProjectedLocal(control, context) || PaintProjectedLeaf(control, context) ||
            PaintProjectedContent(control, context)) { return; }
        bool hasBackground = control.CompositionIfAny?.HasVisualLayer(CompositionLayer.Background) == true;
        if (!hasBackground && control is Window)
        {
            // The window's sealed painter owns its backdrop and caption even while client overlays are present.
            control.PaintForFrame(context);
        }
        else if (!hasBackground && control.BackColor is { IsEmpty: false } background &&
            (control is not Controls.TableView || !PaintProjectedBackground(control, context, context.Canvas.Scale)))
        {
            context.Canvas.FillRectangle(control.LocalBounds, background);
        }
        control.PaintCompositionLayer(CompositionLayer.Background, context);
        if (_designMove?.Geometry?.TryGetFill(control, out var fill) == true)
        {
            if (!fill.IsEmpty) { context.Canvas.FillRectangle(control.LocalBounds, fill); }
        }
        else { control.PaintCompositionLayer(CompositionLayer.Content, context); }
    }

    // Section 11: a ring outline of the theme's ring width with a gap of its offset between it and the focused control,
    // drawn on top of the tree. The outline is drawn inside these bounds, so they reach the offset plus the width.
    private Rectangle RingBounds(SurfaceRoot window, float scale)
    {
        // Sections 9 and 11: the ring shows while the control receives the keyboard, never on display text, whose focus
        // only carries its selection.
        if (window.FocusedControl is not { HasKeyboardFocus: true } focused || !focused.IsVisibleInTree
            || focused.PhysicalBounds.IsEmpty || focused.PaintsOwnFocusIndicator
            || focused is { HasActivation: false, TextEditing.TakesFocusOnlyBySelection: true }
            || (focused is { HasActivation: false, PointerFocusable: false } && window.TextSelection.HasCaret))
        {
            return Rectangle.Empty;
        }

        var theme = window.EffectiveTheme;
        var metrics = theme.Metrics;
        if (focused is Controls.Menu && _host.Native is IPlatformPopup { HasRoundedCorners: true })
        {
            // The menu row supplies focus feedback without a ring against the clipped edge.
            return Rectangle.Empty;
        }

        var inflate = LayoutRounding.PhysicalEdge(metrics.FocusRingOffset + metrics.FocusRingWidth, scale);
        var bounds = PresentedBounds(focused);
        bounds.Inflate(inflate, inflate);
        return bounds;
    }

    private void PaintFocusRing(SurfaceRoot window, Canvas canvas, float scale, DamageRegion damage)
    {
        if (_visibleRing.IsEmpty || !damage.Intersects(_visibleRing))
        {
            return;
        }

        var theme = window.EffectiveTheme;
        var ring = new RectangleF(_ringBounds.X / scale, _ringBounds.Y / scale, _ringBounds.Width / scale, _ringBounds.Height / scale);
        canvas.BeginPaint(Point.Empty, scale, damage.Rectangles);
        try
        {
            var metrics = theme.Metrics;
            using (canvas.ClipPhysical(_visibleRing))
            {
                if (metrics.RoundedOuterFocus)
                {
                    canvas.DrawRoundedRectangle(ring, metrics.CornerRadius + metrics.FocusRingWidth, theme.Ring, metrics.FocusRingWidth);
                }
                else { canvas.DrawRectangle(ring, theme.Ring, metrics.FocusRingWidth); }
            }
            canvas.EndPaint();
        }
        finally { canvas.AbortPaint(); }
    }

    // Section 14 scroll by copy: a valid move shifts the viewport's pixels in the window image and only the exposed strips
    // are painted. The viewport requires a proven opaque, uniform backdrop behind all of its moving content.
    // Anything that could make the copied pixels wrong repaints the whole viewport instead: unknown painting,
    // an ancestor clipping it, other damage already touching it, a move as large
    // as the viewport, a scale change since the move, or a control or the focus ring drawn above it.
    // A control paints inside its own bounds and every ancestor's, the clip chain of section 14.
    internal static Rectangle ClipOf(Control control)
    {
        var clip = control.PhysicalBounds;
        for (var ancestor = control.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            clip = Rectangle.Intersect(clip, ancestor.PhysicalBounds);
        }

        return clip;
    }
}
