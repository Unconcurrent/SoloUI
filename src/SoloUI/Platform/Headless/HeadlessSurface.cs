using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Platform.Headless;

/// <summary>A headless window or popup: it records every contract call and presents into in-memory buffers.</summary>
/// <remarks>
/// Presentation follows the contract exactly: a free buffer copies its pending rectangles from the image, the changed
/// region is recorded as the system damage, and a buffer held with <see cref="HoldBuffers"/> stays busy until
/// <see cref="ReleaseBuffer"/>, so tests exercise missed-damage accumulation and the busy path.
/// </remarks>
internal abstract partial class HeadlessSurface : IPlatformSurface
{
    private static int Buffers => 2;

    private readonly byte[]?[] _buffers = new byte[]?[Buffers];
    private readonly Size[] _bufferSizes = new Size[Buffers];
    private readonly int[] _bufferGenerations = new int[Buffers];
    private readonly bool[] _bufferBusy = new bool[Buffers];
    private readonly List<Rectangle> _lastChanged = new(16);
    private int _screenBuffer = -1;
    private bool _presentationBlocked;
    private bool _frameRequested;
    private bool _frameReadyQueued;
    private TextInputState _textInput;
    private char[] _surrounding = [];
    private int _surroundingLength;
    private bool _surroundingBorrowed;

    protected HeadlessSurface(HeadlessPlatform platform, ISurfaceEvents events)
    {
        Platform = platform;
        Events = events;
    }

    /// <summary>Gets the platform that created the surface.</summary>
    public HeadlessPlatform Platform { get; }

    /// <summary>Gets the framework sink.</summary>
    public ISurfaceEvents Events { get; }

    /// <inheritdoc/>
    public int BufferCount => Buffers;

    public ValueTask<Result<IWebViewSession, WebViewException>> OpenWebViewAsync(
        IWebViewSite site, WebViewOptions options, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new(new Result<IWebViewSession, WebViewException>(
                new WebViewException(WebViewFailure.Cancelled, "The request was cancelled.")));
        }
        return Platform.CreateWebView is { } create
            ? new(new Result<IWebViewSession, WebViewException>(create(site)))
            : new(new Result<IWebViewSession, WebViewException>(
                new WebViewException(WebViewFailure.EngineUnavailable, "This showing has no supported web view engine.")));
    }

    /// <summary>Gets whether the surface was disposed.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Gets whether the surface is shown.</summary>
    public bool IsVisible { get; protected set; }

    /// <summary>Gets the configuration last delivered to the framework.</summary>
    public SurfaceConfiguration Configuration { get; private set; }

    /// <summary>Gets the cursor the framework last set.</summary>
    public Cursor Cursor { get; private set; } = Cursor.Arrow;

    /// <summary>Gets whether the framework holds pointer capture.</summary>
    public bool IsPointerCaptured { get; private set; }

    /// <summary>Gets the text-input state the framework last sent.</summary>
    public TextInputState TextInput
    {
        get
        {
            if (_surroundingBorrowed)
            {
                _textInput = _textInput with { SurroundingText = new(_surrounding.AsSpan(0, _surroundingLength)) };
                _surroundingBorrowed = false;
            }
            return _textInput;
        }
    }

    /// <summary>Gets or sets the largest size the "system" suggests, reported with every configuration; empty for none.</summary>
    public SizeF SuggestedBounds { get; set; }

    /// <summary>Gets or sets whether frame requests wait for <see cref="SignalFrameReady"/> instead of being answered at once.</summary>
    public bool HoldFrames { get; set; }

    /// <summary>Gets or sets whether presented buffers stay busy until <see cref="ReleaseBuffer"/>.</summary>
    public bool HoldBuffers { get; set; }
    internal bool HoldWebViewPresentation { get; set; }

    public bool TryPublishWebViewGeometry() => !HoldWebViewPresentation;

    /// <summary>Gets the number of images handed to the "system".</summary>
    public int PresentCount { get; private set; }

    /// <summary>Gets the changed rectangles reported to the "system" with the last presented image.</summary>
    public IReadOnlyList<Rectangle> LastChangedDamage => _lastChanged;

    /// <summary>Gets the size of the image on "screen": the buffer presented last.</summary>
    public Size ScreenSize => _screenBuffer < 0 ? Size.Empty : _bufferSizes[_screenBuffer];

    /// <summary>Gets the pixels on "screen", premultiplied BGRA8, tightly packed; empty before the first presentation.</summary>
    public ReadOnlySpan<byte> ScreenPixels => _screenBuffer < 0 ? default : _buffers[_screenBuffer];

    /// <summary>Gets whether a frame request is waiting for <see cref="SignalFrameReady"/>.</summary>
    public bool IsFrameRequested => _frameRequested;

    /// <summary>Gets whether buffer <paramref name="buffer"/> is still busy.</summary>
    public bool IsBufferBusy(int buffer) => _bufferBusy[buffer];

    /// <inheritdoc/>
    public void SetCursor(Cursor cursor)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(cursor);
        Cursor = cursor;
    }

    /// <inheritdoc/>
    public void SetPointerCapture(bool captured, InputOrigin continuingPress = default)
    {
        ThrowIfDisposed();
        IsPointerCaptured = captured;
    }

    internal Exception? DisableTextInputFailure { get; set; }

    /// <inheritdoc/>
    public void SetTextInput(in TextInputState state)
    {
        ThrowIfDisposed();
        if (!state.Enabled && DisableTextInputFailure is { } failure)
        {
            DisableTextInputFailure = null;
            throw failure;
        }

        _textInput = state;
        _surroundingBorrowed = false;
    }

    /// <inheritdoc/>
    public void SetTextInput(in TextInputState state, ReadOnlySpan<char> surrounding)
    {
        SetTextInput(state);
        if (_surrounding.Length < surrounding.Length)
        {
            Array.Resize(ref _surrounding, Math.Max(surrounding.Length, Math.Max(32, _surrounding.Length * 2)));
        }
        surrounding.CopyTo(_surrounding);
        _surroundingLength = surrounding.Length;
        _surroundingBorrowed = true;
    }

    /// <inheritdoc/>
    public void RequestFrame()
    {
        ThrowIfDisposed();
        // Repeated requests before the answer produce one answer.
        if (_frameRequested)
        {
            return;
        }

        _frameRequested = true;
        if (!HoldFrames)
        {
            SignalFrameReady();
        }
    }

    /// <summary>Answers a waiting frame request, as a display callback would.</summary>
    /// <remarks>The request stays outstanding until the readiness event is delivered, so requests meanwhile coalesce into it.</remarks>
    public void SignalFrameReady()
    {
        if (!_frameRequested || _frameReadyQueued)
        {
            return;
        }

        _frameReadyQueued = true;
        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.FrameReady, this));
    }

    /// <summary>Ends the outstanding frame request as its readiness event reaches the framework.</summary>
    internal void FrameReadyDelivered()
    {
        _frameRequested = false;
        _frameReadyQueued = false;
    }

    /// <inheritdoc/>
    public bool TryPresent(PresentationTracker presentation, ReadOnlySpan<byte> pixels)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        var size = presentation.PixelSize;
        if (pixels.Length != size.Width * size.Height * 4)
        {
            throw new ArgumentException("The image does not match the tracker's pixel size.", nameof(pixels));
        }

        var buffer = Array.IndexOf(_bufferBusy, false);
        if (buffer < 0 || HoldWebViewPresentation)
        {
            // Edge case: every buffer busy. Damage keeps accumulating in the tracker until a release.
            _presentationBlocked = true;
            return false;
        }

        if (_buffers[buffer] is null || _bufferSizes[buffer] != size || _bufferGenerations[buffer] != presentation.Generation)
        {
            // A stale buffer is recreated; the tracker gives it full damage for the new generation.
            _buffers[buffer] = new byte[pixels.Length];
            _bufferSizes[buffer] = size;
            _bufferGenerations[buffer] = presentation.Generation;
        }

        CopyRectangles(pixels, _buffers[buffer], size.Width, presentation.PendingDamage(buffer));
        _lastChanged.Clear();
        foreach (var changed in presentation.ChangedSinceLastPresent)
        {
            _lastChanged.Add(changed);
        }

        presentation.MarkPresented(buffer);
        _screenBuffer = buffer;
        _bufferBusy[buffer] = HoldBuffers;
        PresentCount++;
        return true;
    }

    /// <summary>
    /// Loses every native buffer's content, as an older shell recreating a popup does, and reports it, so a test sees the
    /// framework present its image again.
    /// </summary>
    public void LoseNativeContent()
    {
        ThrowIfDisposed();
        foreach (var buffer in _buffers)
        {
            if (buffer is not null)
            {
                Array.Clear(buffer);
            }
        }

        Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.NativeContentLost, this));
    }

    /// <summary>Releases a held buffer, as the system does when it stops reading it.</summary>
    /// <param name="buffer">The buffer index.</param>
    public void ReleaseBuffer(int buffer)
    {
        _bufferBusy[buffer] = false;
        if (_presentationBlocked)
        {
            _presentationBlocked = false;
            Platform.Enqueue(new HeadlessEvent(HeadlessEventKind.PresentationAvailable, this));
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        // Terminal state: everything this surface owns ends now, so nothing waits on it. Owned popups go first, as the
        // contract requires popups to end before their owner; incoming drag sessions retire, the outgoing drag ends with
        // None, and waiting dialog answers are cancelled.
        IsDisposed = true;
        IsVisible = false;
        foreach (var popup in Platform.PopupsOwnedBy(this))
        {
            popup.Dispose();
        }

        EndIncomingDragSessions();
        EndDrag(DragEffects.None);
        Platform.TestServices.CancelFor(this);
        Platform.Forget(this);
    }

    /// <summary>Throws when the framework calls a disposed surface, which the contract forbids.</summary>
    protected void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(IsDisposed, this);

    /// <summary>Records the configuration the framework receives.</summary>
    internal void ApplyConfiguration(in SurfaceConfiguration configuration) => Configuration = configuration;

    // Native requests compose with the latest simulated system state, even before the framework receives it.
    internal SurfaceConfiguration DeviceConfiguration { get; private set; }

    /// <summary>Queues a configuration with the pixel size derived from the size and scale.</summary>
    protected void QueueConfiguration(SizeF size, float scale, WindowState state, bool systemTitleBar, int placementRevision = 0)
    {
        var pixels = new Size(PixelExtent(size.Width, scale), PixelExtent(size.Height, scale));
        DeviceConfiguration = new SurfaceConfiguration(size, pixels, scale, state, systemTitleBar, SuggestedBounds, placementRevision);
        var configured = new HeadlessEvent(HeadlessEventKind.Configured, this)
        {
            Configuration = DeviceConfiguration,
        };
        Platform.Enqueue(configured);
    }

    private static int PixelExtent(float logical, float scale) => (int)MathF.Round(logical * scale, MidpointRounding.AwayFromZero);

    private static void CopyRectangles(ReadOnlySpan<byte> source, Span<byte> destination, int width, ReadOnlySpan<Rectangle> rectangles)
    {
        var stride = width * 4;
        foreach (var rectangle in rectangles)
        {
            for (var row = rectangle.Top; row < rectangle.Bottom; row++)
            {
                var start = (row * stride) + (rectangle.Left * 4);
                source.Slice(start, rectangle.Width * 4).CopyTo(destination[start..]);
            }
        }
    }
}
