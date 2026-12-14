using System.Runtime.Versioning;
using SoloUI.Input;
using SoloUI.Platform.Linux;
using SoloUI.Text;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal abstract partial class X11Surface : IWpeWebViewHost, ILinuxAccessibilitySurface
{
    private readonly X11PixelBuffer[] _buffers;
    private bool _frame;
    private bool _available;
    private bool _contentLost;
    private bool _configuration;
    private int _nextBuffer;
    private X11ExternalMovePeer _nextExternalMove;

    protected X11Surface(X11Platform platform, uint window, uint graphics, X11Visual visual, ISurfaceEvents events)
    {
        Platform = platform;
        Window = window;
        Graphics = graphics;
        Visual = visual;
        Events = events;
        _buffers = [new(platform.Desktop.Connection), new(platform.Desktop.Connection)];
    }

    internal X11Platform Platform { get; }

    internal uint Window { get; }

    internal uint Graphics { get; }

    internal X11Visual Visual { get; }

    internal ISurfaceEvents Events { get; }

    internal bool IsDisposed { get; private set; }

    internal bool Mapped
    {
        get;
        set
        {
            field = value;
            if (!value) { _nextExternalMove = default; }
        }
    }

    internal SurfaceConfiguration Configuration { get; private set; }

    internal abstract X11Surface? Owner { get; }

    internal TextInputState TextInput { get; private set; }

    internal Cursor Cursor { get; set; } = Cursor.Arrow;

    internal Cursor? PresentedCursor { get; set; }

    internal float CursorScale { get; set; }

    public int BufferCount => _buffers.Length;
    public bool SupportsLocalDesignerDrag => true;
    public bool SupportsRenderedDesignerDrag => true;
    public bool SupportsLocalTextRotation => true;

    // The owned protocol fixture supplies both XIDs for one next source attempt.
    internal void QualifyNextExternalTextMove(uint receiver, uint requestor)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentOutOfRangeException.ThrowIfZero(receiver);
        ArgumentOutOfRangeException.ThrowIfZero(requestor);
        _nextExternalMove = new(receiver, requestor);
    }

    internal X11ExternalMovePeer TakeExternalTextMovePeer()
    {
        var peer = _nextExternalMove;
        _nextExternalMove = default;
        return peer;
    }

    bool IWpeWebViewHost.IsWebViewHostClosed => IsDisposed;

    WpeWebRuntime IWpeWebViewHost.WebRuntime => Platform.Desktop.WebRuntime;

    public ValueTask<Result<IWebViewSession, WebViewException>> OpenWebViewAsync(IWebViewSite site, WebViewOptions options,
        CancellationToken cancellationToken) => WpeWebView.Open(this, site, options, cancellationToken);

    public void SetCursor(Cursor cursor)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(cursor);
        Platform.Cursors.Set(this, cursor);
    }

    public void SetPointerCapture(bool captured, InputOrigin continuingPress = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        // XI2 keeps delivering to the pressed surface through its implicit
        // button grab. The core alone decides which control owns capture.
    }

    public void SetTextInput(in TextInputState state)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        TextInput = state;
        Platform.TextInputChanged(this);
    }

    // XIM consumes the text-input state without reading the surrounding text.
    public void SetTextInput(in TextInputState state, ReadOnlySpan<char> surrounding) => SetTextInput(state);

    public Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartDrag(
        DragData data, DragEffects allowedEffects, InputOrigin origin)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(data);
        return Platform.Drag.Start(this, data, allowedEffects, origin);
    }

    public void AcceptDrag(DragSessionId session, DragEffects effect) => AcceptDrag(session, effect, null);

    public void AcceptDrag(DragSessionId session, DragEffects effect, LocalTextRotation? rotation)
    {
        if (!IsDisposed)
        {
            Platform.Drag.Accept(this, session, effect, rotation);
        }
    }

    public void CompleteDrop(DragSessionId session, bool accept)
    {
        if (!IsDisposed)
        {
            Platform.Drag.Complete(this, session, accept);
        }
    }

    public void RequestFrame()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        _frame = true;
        Platform.Wake();
    }

    public bool TryPresent(PresentationTracker presentation, ReadOnlySpan<byte> pixels)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (!Mapped || presentation.PixelSize.Width <= 0 || presentation.PixelSize.Height <= 0)
        {
            return false;
        }

        for (int offset = 0; offset < _buffers.Length; offset++)
        {
            int index = (_nextBuffer + offset) % _buffers.Length;
            var buffer = _buffers[index];
            if (buffer.Busy)
            {
                continue;
            }

            var prepared = buffer.Ensure(presentation.PixelSize, presentation.Generation, Platform.SharedPixels);
            if (!prepared.IsSuccess)
            {
                Platform.ReportFailure(prepared.Error);
                return false;
            }

            buffer.Copy(pixels, presentation.PendingDamage(index));
            var presented = buffer.Present(Window, Graphics, Visual.Depth, presentation.ChangedSinceLastPresent);
            if (!presented.IsSuccess)
            {
                Platform.ReportFailure(presented.Error);
                return false;
            }

            presentation.MarkPresented(index);
            _nextBuffer = (index + 1) % _buffers.Length;
            return true;
        }

        return false;
    }

    internal void Configure(in SurfaceConfiguration configuration, bool force = false)
    {
        if (force || Configuration != configuration)
        {
            Configuration = configuration;
            _configuration = true;
            _frame = true;
        }
    }

    internal bool CompletePixels(uint segment)
    {
        foreach (var buffer in _buffers)
        {
            if (buffer.Segment == segment && segment != 0)
            {
                buffer.Completed();
                _available = true;
                return true;
            }
        }

        return false;
    }

    internal void Exposed()
    {
        _contentLost = true;
        _frame = true;
    }

    internal virtual void EmitPending()
    {
        if (IsDisposed)
        {
            return;
        }

        if (_configuration)
        {
            _configuration = false;
            Platform.RecordEvent();
            Events.Configured(Configuration);
        }

        if (!Mapped)
        {
            return;
        }

        if (_contentLost)
        {
            _contentLost = false;
            Platform.RecordEvent();
            Events.NativeContentLost();
        }

        if (_available)
        {
            _available = false;
            Platform.RecordEvent();
            Events.PresentationAvailable();
        }

        if (_frame && Configuration.State != WindowState.Minimized)
        {
            _frame = false;
            Platform.RecordEvent();
            Events.FrameReady();
        }
    }

    internal unsafe void OfferXdnd()
    {
        var desktop = Platform.Desktop;
        uint version = 5;
        _ = XcbWindowNative.SetProperty(desktop.Connection.Handle, 0, Window, desktop.Atoms["XdndAware"], 4, 32, 1, &version);
    }

    internal abstract void NativeEvent(byte kind, nint nativeEvent);

    protected abstract void DisposeNative();

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
        _nextExternalMove = default;
        var failures = default(CleanupFailures);
        foreach (var child in Platform.ChildrenOf(this)) { failures.Capture(child, static surface => surface.Dispose()); }
        failures.Capture(this, static surface => surface.Platform.Unregister(surface));
        foreach (var buffer in _buffers) { failures.Capture(buffer, static pixels => pixels.Dispose()); }
        failures.Capture(this, static surface => surface.DisposeNative());
        failures.ThrowIfAny();
    }
}
