using System.Drawing;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal sealed partial class MacWindow(
    MacPlatform platform, ISurfaceEvents events, nint window, nint view, nint layer, nint colorSpace,
    bool hostsCaption, SizeF captionMinimum)
    : MacSurface(platform, events, window, view, layer, colorSpace), IPlatformWindow
{
    private const nuint _titledClosableMiniaturizable = 7;
    private const nuint _resizable = 8;
    private const nuint _fullScreen = 1 << 14;
    private const nuint _fullSizeContentView = 1 << 15;
    private readonly bool _hostsCaption = hostsCaption;
    private WindowState _requested;
    private WindowState? _fullScreenTransition;
    private bool _statePending;

    internal bool IsModalBlocked { get; private set; }
    internal string? CycleGroup { get; private init; }
    internal bool CanCycle => IsShown && !IsModalBlocked && CycleGroup is not null &&
        Boolean(NativeWindow, Selector("isMiniaturized")) == 0;
    internal int WindowNumber => (int)Get(NativeWindow, Selector("windowNumber"));

    public WindowCapabilities Capabilities => new(false, false, false, true) { Activation = true };

    public ValueTask<Result<PlatformException>> RequestActivationAsync(IPlatformSurface? source, InputOrigin origin)
    {
        if (!IsShown || IsModalBlocked)
        {
            return new(new Result<PlatformException>(new PlatformException("AppKit cannot activate this window showing.")));
        }
        using var scope = new MacAutoreleasePool();
        Send(NativeWindow, Selector("makeKeyAndOrderFront:"), (nint)0);
        Platform.RequestApplicationActivation();
        return default;
    }
    protected override bool SystemTitleBar => ConfirmedState != WindowState.FullScreen;
    protected override bool HasSurfaceEvents => _statePending;

    protected override void DeliverSurfaceEvents()
    {
        if (!_statePending) { return; }
        _statePending = false;
        ApplyState();
    }

    protected override WindowState ConfirmedState => Boolean(NativeWindow, Selector("isMiniaturized")) != 0 ? WindowState.Minimized
        : ((nuint)Get(NativeWindow, Selector("styleMask")) & _fullScreen) != 0 ? WindowState.FullScreen
        : Boolean(NativeWindow, Selector("isZoomed")) != 0 ? WindowState.Maximized : WindowState.Normal;

    protected override SizeF SuggestedBounds
    {
        get
        {
            var screen = Get(NativeWindow, Selector("screen"));
            if (screen == 0) { screen = Get(Class("NSScreen"), Selector("mainScreen")); }
            if (screen == 0) { return SizeF.Empty; }
            var visible = Rect(screen, Selector("visibleFrame"));
            var content = Rect(NativeWindow, Selector("contentRectForFrameRect:"), visible);
            return new((float)content.Size.Width, (float)content.Size.Height);
        }
    }

    internal static Result<IPlatformWindow, PlatformException> Create(
        MacPlatform platform, WindowOptions options, ISurfaceEvents events)
    {
        if (options.Owner is not null and not MacWindow)
        {
            return new(new PlatformException("The owner is not an AppKit window."));
        }

        using var scope = new MacAutoreleasePool();
        var captionMinimum = options.HostCaption ? options.NativeCaptionMinimumSize : SizeF.Empty;
        var requested = new MacRect(0, 0, Math.Max(options.Size.Width, Math.Max(captionMinimum.Width, 1)),
            Math.Max(options.Size.Height, Math.Max(captionMinimum.Height, 1)));
        nuint style = _titledClosableMiniaturizable | (options.Resizable ? _resizable : 0);
        if (options.HostCaption) { style |= _fullSizeContentView; }
        var created = MacSurfaceNative.Create(requested, style, hostsBackdrop: true);
        if (!created.IsSuccess) { return new(created.Error); }
        var native = created.Value;
        var window = new MacWindow(platform, events, native.Window, native.View, native.Layer, native.ColorSpace,
            options.HostCaption, captionMinimum)
        {
            _trackDesktopPlacement = options.TrackDesktopPlacement,
            CycleGroup = options.Owner is null ? options.MacWindowCycleGroup : null,
        };
        bool transferred = false;
        try
        {
            window.SetTitle(options.Title);
            if (options.HostCaption) { window.ConfigureHostedCaption(); }
            window.SetSizeLimits(options.MinimumSize, options.MaximumSize);
            window.InitializeBackdrop(options.Backdrop);
            if (options.Owner is MacWindow owner)
            {
                Send(owner.NativeWindow, Selector("addChildWindow:ordered:"), native.Window, (nint)1);
            }
            else { window.ApplyStartupPlacement(options.StartupPlacement); }
            platform.Register(window);
            transferred = true;
            return new(window);
        }
        finally
        {
            if (!transferred) { window.Dispose(); }
        }
    }

    public void Show()
    {
        ConfirmVisibility(true);
        Send(NativeWindow, Selector("makeKeyAndOrderFront:"), (nint)0);
        ApplyState();
        Platform.WindowCycleChanged(this);
    }

    public void Hide()
    {
        _statePending = false;
        ConfirmVisibility(false);
        Send(NativeWindow, Selector("orderOut:"), (nint)0);
        Platform.WindowCycleChanged(this);
    }

    public void SetTitle(string title)
    {
        using var text = new MacString(title);
        Send(NativeWindow, Selector("setTitle:"), text.Handle);
    }

    public void SetSizeLimits(in SizeF minimum, in SizeF maximum)
    {
        float minimumWidth = Math.Max(minimum.Width, captionMinimum.Width);
        float minimumHeight = Math.Max(minimum.Height, captionMinimum.Height);
        double width = maximum.Width > 0 ? Math.Max(minimumWidth, maximum.Width) : double.MaxValue;
        double height = maximum.Height > 0 ? Math.Max(minimumHeight, maximum.Height) : double.MaxValue;
        Send(NativeWindow, Selector("setContentMinSize:"), new MacSize(minimumWidth, minimumHeight));
        Send(NativeWindow, Selector("setContentMaxSize:"), new MacSize(width, height));
    }

    public void RequestSize(in SizeF size)
    {
        if (ConfirmedState == WindowState.Normal)
        {
            var requested = new MacSize(Math.Max(size.Width, Math.Max(captionMinimum.Width, 1)),
                Math.Max(size.Height, Math.Max(captionMinimum.Height, 1)));
            Send(NativeWindow, Selector("setContentSize:"), requested);
        }
    }

    public void RequestState(WindowState state)
    {
        _requested = state;
        if (IsShown) { ApplyState(); }
    }

    internal void FinishFullScreenTransition()
    {
        if (_fullScreenTransition is null) { return; }
        _fullScreenTransition = null;
        _statePending = IsShown;
    }

    internal void CancelFullScreenTransition()
    {
        var refused = _fullScreenTransition;
        _fullScreenTransition = null;
        if (refused is not null) { _statePending = refused != _requested && IsShown; }
    }

    private void ApplyState()
    {
        WindowState current = ConfirmedState;
        if (_fullScreenTransition is not null || current == _requested) { return; }
        if (current == WindowState.Minimized)
        {
            Send(NativeWindow, Selector("deminiaturize:"), (nint)0);
            current = ConfirmedState;
        }
        if (current == WindowState.FullScreen || _requested == WindowState.FullScreen)
        {
            _fullScreenTransition = _requested;
            Send(NativeWindow, Selector("toggleFullScreen:"), (nint)0);
        }
        else if (_requested == WindowState.Minimized)
        {
            Send(NativeWindow, Selector("miniaturize:"), (nint)0);
        }
        else if ((current == WindowState.Maximized) != (_requested == WindowState.Maximized))
        {
            Send(NativeWindow, Selector("zoom:"), (nint)0);
        }
    }

    public Result<PlatformException> PlaceBeside(IPlatformWindow reference, PlacementSide side, float gap)
    {
        if (reference is not MacWindow other || !IsShown || !other.IsShown || ConfirmedState != WindowState.Normal)
        {
            return new(new PlatformException("AppKit cannot place these windows in their current showings."));
        }

        var bounds = Rect(NativeWindow, Selector("frame"));
        var anchor = Rect(other.NativeWindow, Selector("frame"));
        double x = side switch
        {
            PlacementSide.Left => anchor.Origin.X - bounds.Size.Width - gap,
            PlacementSide.Right => anchor.Origin.X + anchor.Size.Width + gap,
            _ => anchor.Origin.X,
        };
        double top = anchor.Origin.Y + anchor.Size.Height;
        double y = side switch
        {
            PlacementSide.Above => top + gap,
            PlacementSide.Below => anchor.Origin.Y - bounds.Size.Height - gap,
            _ => top - bounds.Size.Height,
        };
        Send(NativeWindow, Selector("setFrameOrigin:"), new MacPoint(x, y));
        return default;
    }

    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveMove(InputOrigin origin) =>
        new(new PlatformException("AppKit supplies its own window move gesture."));

    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveResize(Edges edges, InputOrigin origin) =>
        new(new PlatformException("AppKit supplies its own window resize gesture."));

    public void SetModalBlocked(bool blocked)
    {
        IsModalBlocked = blocked;
        if (blocked) { ReleaseInput(); }
        Platform.RefreshAccessibility(this);
        Platform.WindowCycleChanged(this);
    }

    internal bool ActivateForCycle()
    {
        if (!CanCycle) { return false; }
        Send(NativeWindow, Selector("makeMainWindow"));
        Send(NativeWindow, Selector("makeKeyAndOrderFront:"), (nint)0);
        return true;
    }

    public void SetModal(bool modal)
    {
        if (modal || !IsShown || !Platform.IsActiveShowing(this) ||
            Platform.Find(Get(NativeWindow, Selector("parentWindow"))) is not MacWindow { CanAcceptKeyHandoff: true } owner)
        {
            return;
        }

        // The dialog is still key here. Give the owner key status before retiring the child.
        Send(owner.NativeWindow, Selector("makeKeyWindow"));
    }
}
