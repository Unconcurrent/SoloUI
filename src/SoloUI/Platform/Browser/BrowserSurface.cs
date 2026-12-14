using System.Drawing;
using System.Runtime.Versioning;
using SoloUI.Input;

namespace SoloUI.Platform.Browser;

[SupportedOSPlatform("browser")]
internal abstract partial class BrowserSurface(BrowserPlatform platform, int id, BrowserSurface? owner, ISurfaceEvents events)
    : IPlatformSurface, IScrollChain
{
    private long? _wheelTime;
    private bool _consumed;
    internal bool Scrolled { get; private set; }

    internal bool Wheel(PointF position, float dx, float dy, WheelUnit unit, KeyModifiers modifiers, bool inertial = false)
    {
        long time = Platform.Time.GetTimestamp();
        _wheelTime = time;
        Scrolled = _consumed = false;
        try
        {
            Platform.Enqueue(new(BrowserPlatform.EventKind.Wheel, this)
            {
                Wheel = new(position, dx, dy, unit, modifiers, time, default, IsInertial: inertial),
            });
            Platform.Pump();
            return _consumed;
        }
        finally { _wheelTime = null; }
    }

    void IScrollChain.FinishWheel(in WheelInput input, WheelEventArgs result)
    {
        if (_wheelTime != input.Timestamp) { return; }
        Scrolled = result.Scrolled != default;
        _consumed = result.Handled || result.DeltaX != input.DeltaX || result.DeltaY != input.DeltaY;
        if (_consumed && !result.Handled)
        {
            BrowserInterop.ScrollParent(Id, result.DeltaX, result.DeltaY, (int)input.Unit, touch: false);
        }
    }

    PointF IScrollChain.ContinuePan(PointF remaining)
    {
        int axes = BrowserInterop.ScrollParent(Id, remaining.X, remaining.Y, (int)WheelUnit.Pixels, touch: true);
        return new((axes & 1) == 0 ? remaining.X : 0, (axes & 2) == 0 ? remaining.Y : 0);
    }

    private bool _waitingForFrame;
    internal BrowserPlatform Platform { get; } = platform;
    internal int Id { get; } = id;
    internal BrowserSurface? Owner { get; } = owner;
    internal ISurfaceEvents Events { get; } = events;
    internal bool Disposed { get; private set; }
    internal TextInputState TextState { get; private set; }
    internal BrowserDescriptions? Descriptions { get; private set; }
    internal bool HasPresented { get; private set; }
    internal bool IsModal { get; set; }
    private bool _semanticConnected = true;
    internal SizeF ClientSize { get; private set; }
    internal float Scale { get; private set; } = 1;
    internal BrowserWindow Window => this as BrowserWindow ?? Owner?.Window ??
        throw new InvalidOperationException("A browser popup needs a window owner.");
    public int BufferCount => 1;

    public ValueTask<Result<IWebViewSession, WebViewException>> OpenWebViewAsync(
        IWebViewSite site, WebViewOptions options, CancellationToken cancellationToken) =>
        new(BrowserWebViewSession.Open(this, site, options, cancellationToken));

    public void SetCursor(Cursor cursor) => BrowserInterop.Cursor(Id, cursor.ToString());
    public void SetPointerCapture(bool captured, InputOrigin continuingPress = default) => BrowserInterop.Capture(Id, captured);

    public void SetTextInput(in TextInputState state)
    {
        TextState = state with { SurroundingText = string.Empty };
        var caret = state.CaretBounds;
        int contentFocus = (Events as WindowHost)?.Root.ContentFocusEpoch ?? 0;
        BrowserInterop.TextState(Id, state.Enabled, state.Purpose == TextInputPurpose.Password, caret.X, caret.Bottom, contentFocus);
        Descriptions?.Invalidate();
        BrowserInterop.EditorRevision(Id, state.Enabled && state.DocumentSelection.HasValue ? state.Revision : 0);
    }

    public void SetTextInput(in TextInputState state, ReadOnlySpan<char> surrounding) => SetTextInput(state);

    public void RequestFrame()
    {
        if (_waitingForFrame) { return; }
        _waitingForFrame = true;
        Platform.Enqueue(new(BrowserPlatform.EventKind.Frame, this));
    }

    internal void FrameReady()
    {
        _waitingForFrame = false;
        if (_semanticConnected && Descriptions is null && Events is WindowHost { IsRetiring: false } host)
        { Descriptions = new(this, host); }
        Events.FrameReady();
        Descriptions?.Invalidate();
    }

    internal void SemanticConnection(bool connected)
    {
        if (Disposed || _semanticConnected == connected) { return; }
        _semanticConnected = connected;
        if (!connected) { Descriptions?.Dispose(); Descriptions = null; }
        else { RequestFrame(); }
    }

    public unsafe bool TryPresent(PresentationTracker presentation, ReadOnlySpan<byte> pixels)
    {
        var size = presentation.PixelSize;
        presentation.EnableScrollCopies();
        var changed = presentation.PendingDamage(0);
        if (!presentation.Copies.IsEmpty)
        {
            bool copied = true;
            foreach (var move in presentation.Copies)
            {
                var to = move.Destination;
                copied &= BrowserInterop.Copy(Id, size.Width, size.Height, to.X, to.Y, to.Width, to.Height, move.Offset.X, move.Offset.Y);
            }
            if (copied) { changed = presentation.Repairs; }
        }
        // JavaScript reads the borrowed WASM memory synchronously and retains only its own canvas pixels.
        fixed (byte* address = pixels)
        {
            var visible = (Events as WindowHost)?.Root.Viewport;
            foreach (var damage in changed)
            {
                var rectangle = visible is { } clip ? Rectangle.Intersect(damage, clip) : damage;
                if (rectangle.Width <= 0 || rectangle.Height <= 0) { continue; }
                BrowserInterop.Paint(Id, size.Width, size.Height, (nint)address,
                    rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);
            }
        }
        presentation.MarkPresented(0);
        HasPresented = true;
        Descriptions?.Invalidate();
        Owner?.Descriptions?.Invalidate();
        return true;
    }

    internal void Configure(SizeF size, float scale, int placementRevision = 0)
    {
        if (Disposed || size.Width <= 0 || size.Height <= 0 || !float.IsFinite(scale) || scale <= 0) { return; }
        ClientSize = size;
        Scale = scale;
        var pixels = new Size(Math.Max(1, (int)MathF.Floor(size.Width * scale + 0.5f)),
            Math.Max(1, (int)MathF.Floor(size.Height * scale + 0.5f)));
        Platform.Enqueue(new(BrowserPlatform.EventKind.Configure, this)
        {
            Configuration = new(size, pixels, scale, WindowState.Normal, this is BrowserWindow, size, placementRevision),
        });
    }

    public bool SupportsLocalDesignerDrag => true;
    public bool SupportsRenderedDesignerDrag => true;

    public Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartDrag(
        DragData data, DragEffects allowedEffects, InputOrigin origin) =>
        Platform.StartTextDrag(this, data, allowedEffects, origin);

    public void AcceptDrag(DragSessionId session, DragEffects effect) => Platform.AcceptTextDrag(this, session, effect);
    public void CompleteDrop(DragSessionId session, bool accept) => Platform.CompleteTextDrop(this, session, accept);

    public void Dispose()
    {
        if (Disposed) { return; }
        Disposed = true;
        var failures = default(CleanupFailures);
        failures.Capture(Descriptions, static descriptions => descriptions?.Dispose());
        Descriptions = null;
        failures.Capture(this, static surface => surface.Platform.Retire(surface));
        failures.ThrowIfAny();
    }
}
