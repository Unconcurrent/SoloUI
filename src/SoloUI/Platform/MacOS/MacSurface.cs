using System.Drawing;
using SoloUI.Input;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal abstract partial class MacSurface : IDirectRasterSurface
{
    protected MacPlatform Platform { get; }
    protected ISurfaceEvents Events { get; }
    protected nint ContentView { get; }
    internal nint View => ContentView;
    internal MacDragSource? DragSource => Platform.DragFor(this);
    internal MacDragTarget DragTarget { get; }
    public bool SupportsLocalDesignerDrag => true;
    internal nint NativeWindow { get; }
    private readonly nint _layer;
    private readonly nint _transaction = Class("CATransaction");
    private readonly nint _colorSpace;
    private SurfaceConfiguration _configuration;
    private bool _shown;
    private bool _configurationPending;
    private bool _framePending;
    private bool _closePending;
    private bool _active;
    private bool _disposed;
    private Cursor? _cursor;
    private nint _nativeCursor;

    protected MacSurface(MacPlatform platform, ISurfaceEvents events, nint window, nint view, nint layer, nint colorSpace)
    {
        Platform = platform;
        Events = events;
        NativeWindow = window;
        ContentView = view;
        _layer = layer;
        _colorSpace = colorSpace;
        DragTarget = new(platform, this, events);
    }

    protected bool IsShown => _shown;
    internal bool CanBecomeKey => (this is not MacPopup popup || popup.GrabsInput)
        && TopLevel is not MacWindow { IsModalBlocked: true };
    internal bool CanAcceptKeyHandoff => IsShown && CanBecomeKey &&
        Events is not WindowHost { CanAcceptKeyHandoff: false } &&
        ConfirmedState != WindowState.Minimized && Boolean(NativeWindow, Selector("isVisible")) != 0;
    internal MacSurface TopLevel
    {
        get
        {
            MacSurface surface = this;
            while (surface is MacPopup popup) { surface = popup.Owner; }
            return surface;
        }
    }

    internal bool ContainsShowing(MacSurface? candidate)
    {
        while (candidate is MacPopup popup)
        {
            if (popup == this) { return true; }
            candidate = popup.Owner;
        }
        return candidate == this;
    }
    internal MacRect ContentOnScreen => Rect(NativeWindow, Selector("contentRectForFrameRect:"),
        Rect(NativeWindow, Selector("frame")));
    protected virtual bool HasSurfaceEvents => false;
    protected virtual void DeliverSurfaceEvents() { }
    internal bool IsInLiveResize => Boolean(ContentView, Selector("inLiveResize")) != 0;
    internal bool HasPendingDelivery => _configurationPending || _framePending || _closePending || HasSurfaceEvents;

    protected abstract WindowState ConfirmedState { get; }
    protected abstract bool SystemTitleBar { get; }
    protected abstract SizeF SuggestedBounds { get; }
    protected virtual NativeCaptionLayout NativeCaption => default;
    protected virtual DesktopWindowPosition? DesktopPosition => null;

    protected void ConfirmVisibility(bool shown)
    {
        _shown = shown;
        _configurationPending = shown;
        _framePending = shown;
    }

    internal void RequestClose() => _closePending = _shown && TopLevel is not MacWindow { IsModalBlocked: true };

    internal void ResizeCallback(MacPlatform platform)
    {
        _accessibility?.QueueRefresh();
        _configurationPending = _shown;
        if (_shown) { platform.DeliverResize(this); }
    }

    internal void Deliver()
    {
        if (!_shown) { return; }
        var bounds = Rect(ContentView, Selector("bounds"));
        var backing = Rect(ContentView, Selector("convertRectToBacking:"), bounds);
        var scale = (float)Number(NativeWindow, Selector("backingScaleFactor"));
        var next = new SurfaceConfiguration(new((float)bounds.Size.Width, (float)bounds.Size.Height),
            new(LayoutRounding.RoundPhysical(backing.Size.Width), LayoutRounding.RoundPhysical(backing.Size.Height)), scale,
            ConfirmedState, SystemTitleBar, SuggestedBounds)
        {
            NativeCaption = _configuration.NativeCaption,
            DesktopPosition = DesktopPosition,
        };
        if (_configurationPending || _configuration != next)
        {
            next = next with { NativeCaption = NativeCaption };
            _configurationPending = false;
            _configuration = next;
            Events.Configured(next);
        }

        DeliverSurfaceEvents();
        bool active = Platform.IsActiveShowing(this);
        if (active != _active)
        {
            _active = active;
            if (!active) { ReleaseInput(); }
            Events.ActivationChanged(active);
        }

        if (_closePending)
        {
            _closePending = false;
            Events.CloseRequested();
        }
        if (_framePending)
        {
            _framePending = false;
            Events.FrameReady();
        }
        if (_bufferRetry != long.MaxValue && Platform.Time.GetTimestamp() >= _bufferRetry)
        {
            _bufferRetry = long.MaxValue;
            Events.PresentationAvailable();
            Events.FrameReady();
        }
    }

    public void RequestFrame() => _framePending = true;

    public void SetCursor(Cursor cursor)
    {
        if (_cursor != cursor)
        {
            using var pool = new MacAutoreleasePool();
            nint next = MacCursors.Create(cursor, _colorSpace);
            Send(_nativeCursor, Selector("release"));
            _nativeCursor = next;
            _cursor = cursor;
        }
        RefreshCursor();
    }

    internal void RefreshCursor()
    {
        if (_webViewCursor) { return; }
        nint active = _nativeCursor == 0 ? Get(Class("NSCursor"), Selector("arrowCursor")) : _nativeCursor;
        Send(active, Selector("set"));
    }

    public void SetPointerCapture(bool captured, InputOrigin continuingPress = default)
    {
        // AppKit routes mouse drag and mouse-up to the view that received the button down.
    }

    public void SetTextInput(in TextInputState state) => SetTextInput(state, state.SurroundingText);

    public void SetTextInput(in TextInputState state, ReadOnlySpan<char> surrounding)
    {
        using var pool = new MacAutoreleasePool();
        TextInput.SetState(state, surrounding, ContentView);
    }

    public Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartDrag(
        DragData data, DragEffects allowedEffects, InputOrigin origin) =>
        Platform.QueueDrag(this, data, allowedEffects, origin);

    public void AcceptDrag(DragSessionId session, DragEffects effect) => DragTarget.Accept(session, effect);

    public void CompleteDrop(DragSessionId session, bool accept) { }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _shown = false;
        _accessibility?.Dispose();
        Platform.Unregister(this);
        RetirePresses();
        RetireDirectTouches();
        DragTarget.Clear();
        using var scope = new MacAutoreleasePool();
        DetachWebViews();
        Send(NativeWindow, Selector("setDelegate:"), (nint)0);
        if (this is MacPopup popup) { Platform.RestorePopupOwnerKey(popup); }
        Send(NativeWindow, Selector("orderOut:"), (nint)0);
        Send(_layer, Selector("setContents:"), (nint)0);
        Send(_nativeCursor, Selector("release"));
        DisposeRasterBuffers();
        MacSurfaceNative.Release(NativeWindow, _layer, _colorSpace);
    }
}
