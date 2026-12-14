using System.Runtime.Versioning;
using SoloUI.Input;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal abstract partial class WaylandSurfaceAdapter : IWpeWebViewHost, ILinuxAccessibilitySurface
{
    private WaylandInputSurface? _input;

    protected WaylandSurfaceAdapter(WaylandPlatform platform, WaylandSurfaceEvents events)
    {
        Platform = platform;
        Events = events;
    }

    internal WaylandPlatform Platform { get; }

    protected WaylandSurfaceEvents Events { get; }

    internal bool IsDisposed { get; private set; }

    internal WaylandInputSurface? Input => _input;

    internal nint InputHandle => _input?.Handle ?? 0;

    internal bool HasNativeInput => !IsDisposed && Surface.IsBound && _input is { } input
        && input.IsRegistered(Platform.Desktop.InputSurfaces);

    internal Cursor Cursor { get; private set; } = Cursor.Arrow;

    internal abstract IWaylandPopupParent Native { get; }

    internal abstract WaylandProxy Surface { get; }

    internal abstract float Scale { get; }

    internal abstract bool HasLiveStorage { get; }

    internal abstract PlatformException? Failure { get; }

    public abstract int BufferCount { get; }

    bool IWpeWebViewHost.IsWebViewHostClosed => IsDisposed;

    WpeWebRuntime IWpeWebViewHost.WebRuntime => Platform.Desktop.WebRuntime;

    public ValueTask<Result<IWebViewSession, WebViewException>> OpenWebViewAsync(IWebViewSite site, WebViewOptions options,
        CancellationToken cancellationToken) => WpeWebView.Open(this, site, options, cancellationToken);

    public void SetCursor(Cursor cursor)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(cursor);
        Cursor = cursor;
    }

    public void SetPointerCapture(bool captured, InputOrigin continuingPress = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        // wl_pointer already keeps delivering to the pressed surface until the
        // implicit grab ends. Capture policy and cancellation belong to core.
    }

    public bool SupportsLocalDesignerDrag => true;

    public bool SupportsRenderedDesignerDrag
    {
        get
        {
            var globals = Platform.Desktop.Globals;
            if (!globals.Compositor.IsBound || !globals.SharedMemory.IsBound) { return false; }
            if (globals.Viewporter is { IsBound: true }) { return true; }
            float scale = Scale;
            return scale == 1 || (scale == MathF.Truncate(scale) && globals.Compositor.Version >= 3);
        }
    }

    public Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartDrag(
        DragData data, DragEffects allowedEffects, InputOrigin origin)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(data);
        var input = _input ?? throw new InvalidOperationException("The native input surface is not registered.");
        return Platform.StartDrag(this, input, data, allowedEffects, origin);
    }

    public void SetTextInput(in TextInputState state) => SetTextInput(state, state.SurroundingText.AsSpan());

    public void SetTextInput(in TextInputState state, ReadOnlySpan<char> surrounding)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        var input = _input ?? throw new InvalidOperationException("The native input surface is not registered.");
        input.SetTextInput(state, surrounding);
        Platform.UpdateTextInput(input);
    }

    public void AcceptDrag(DragSessionId session, DragEffects effect)
    {
        if (HasNativeInput)
        {
            Platform.AcceptDrag(this, session, effect);
        }
    }

    public void CompleteDrop(DragSessionId session, bool accept)
    {
        if (HasNativeInput)
        {
            Platform.CompleteDrop(this, session, accept);
        }
    }

    public abstract void RequestFrame();

    public abstract bool TryPresent(PresentationTracker presentation, ReadOnlySpan<byte> pixels);

    internal abstract void EmitPending();

    internal abstract void OutputsChanged();

    internal abstract void ReleaseAfterDisconnect();

    protected abstract void DisposeNative();

    protected void Register(WaylandPopup? popup = null)
    {
        _input = new(Surface.Handle, Events) { Popup = popup };
        Platform.Register(this, _input);
    }

    protected void RegisterReplacement(WaylandPopup popup)
    {
        var replacement = new WaylandInputSurface(Surface.Handle, Events) { Popup = popup };
        _input?.MoveTextInputTo(replacement);
        _input = replacement;
        Platform.RegisterInput(replacement);
    }

    public void Dispose()
    {
        if (!IsDisposed)
        {
            Platform.DisposePopupChildren(this);
            IsDisposed = true;
            Platform.Unregister(this);
            _input = null;
            DisposeNative();
        }
    }
}
