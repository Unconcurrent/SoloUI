using System.Drawing;

namespace SoloUI.Platform.Windows;

internal abstract unsafe partial class WindowsSurface(
    WindowsPlatform platform, ISurfaceEvents events, WindowsSurface? owner) : IPlatformSurface
{
    private readonly WindowsPresentation _presentation = new();
    private bool _configure;
    private bool _frameReady;
    private bool _nativeKeyboardActive;
    private bool _descendantHasKeyboard;
    private bool _closeRequested;

    internal WindowsSurface? Owner { get; } = owner;
    protected WindowsPlatform Platform { get; } = platform;
    protected ISurfaceEvents Events { get; } = events;
    internal nint Handle { get; set; }

    public ValueTask<Result<IWebViewSession, WebViewException>> OpenWebViewAsync(
        IWebViewSite site, WebViewOptions options, CancellationToken cancellationToken) =>
        WindowsWebView.OpenAsync(this, site, options, cancellationToken);
    internal uint Dpi { get; private set; } = 96;
    internal float Scale => Dpi / 96f;
    internal bool Visible { get; private set; }
    public int BufferCount => 1;

    protected virtual WindowState ConfirmedState => WindowState.Normal;
    protected virtual bool SystemTitleBar => false;
    protected virtual NativeCaptionLayout ReadNativeCaption(in Win32.Rect client) => default;
    protected virtual Rectangle TransparentCaption => Rectangle.Empty;
    protected virtual bool PresentsWithComposition => false;
    protected virtual void ValidateComposition() { }
    protected virtual SizeF SuggestedBounds => SizeF.Empty;
    protected virtual bool TracksDesktopPlacement => false;
    protected virtual DesktopWindowPosition? DesktopPosition => null;

    internal void Created()
    {
        Dpi = WindowsDpi.WindowDpi(Handle);
    }

    protected void SetVisible(bool visible, int command)
    {
        if (visible && !Visible && Win32.GetClientRect(Handle, out var client) != 0)
        {
            _lastConfiguration = Configuration(client);
        }

        Visible = visible;
        _ = Win32.ShowWindow(Handle, command);
        if (visible)
        {
            QueueConfiguration();
        }
        else
        {
            ReleaseNativePointerCapture();
            Platform.CancelOperations(this);
        }
    }

    protected void QueueConfiguration()
    {
        _configure = true;
        Platform.Wake();
    }

    internal virtual void PublishChanges()
    {
        if (_configure)
        {
            _configure = false;
            if (Visible && ConfirmedState != WindowState.Minimized && Win32.GetClientRect(Handle, out var client) != 0)
            {
                var current = Configuration(client);
                _lastConfiguration = current;
                Events.Configured(current);
            }
            else if (Visible && _lastConfiguration is { } previous)
            {
                Events.Configured(previous with { State = ConfirmedState });
            }
        }

        if (_frameReady)
        {
            _frameReady = false;
            Events.FrameReady();
        }

        if (_closeRequested)
        {
            _closeRequested = false;
            Events.CloseRequested();
        }
    }

    private SurfaceConfiguration? _lastConfiguration;

    private SurfaceConfiguration Configuration(Win32.Rect client)
    {
        var pixels = new Size(client.Width, client.Height);
        return new(new SizeF(pixels.Width / Scale, pixels.Height / Scale), pixels, Scale,
            ConfirmedState, SystemTitleBar, SuggestedBounds)
        {
            NativeCaption = ReadNativeCaption(client),
            DesktopPosition = DesktopPosition,
        };
    }

    public virtual bool TryPresent(PresentationTracker presentation, ReadOnlySpan<byte> pixels)
    {
        if (_presentation.Present(Handle, presentation, pixels, TransparentCaption))
        {
            if (_presentation.CompletedSubmissionPaint) { NoteCyclesNative(presentation, route: 1); }
            return true;
        }

        Platform.ReportDisplayFailure(new PlatformException("Windows could not allocate the surface presentation bitmap."));
        return false;
    }

    protected void NoteCyclesNative(PresentationTracker presentation, int route)
    {
        if (Events is WindowHost host && TerminalCyclesTrace.Log.IsEnabled())
            host.Frame.NoteCyclesSubmission(Handle, presentation.PixelSize, route);
    }

    public void RequestFrame()
    {
        _frameReady = true;
        Platform.Wake();
    }

    private void PresentPaint()
    {
        if (PresentsWithComposition || Events is WindowHost { Graphics: not null })
        {
            if (Win32.BeginPaint(Handle, out var paint) != 0) { _ = Win32.EndPaint(Handle, in paint); }
            if (PresentsWithComposition) { ValidateComposition(); }
        }
        else { _presentation.Paint(Handle); }
    }

    internal virtual nint Dispatch(uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case 0x003d when IsAccessibilityObject(lParam): // WM_GETOBJECT, UiaRootObjectId
                return AccessibilityObject(wParam, lParam);
            case 0x0003 when TracksDesktopPlacement: // WM_MOVE
            case 0x0005: // WM_SIZE
                QueueConfiguration();
                break;
            case 0x0007: // WM_SETFOCUS
            case 0x0008: // WM_KILLFOCUS
                ChangeNativeKeyboardFocus(message == 7, (nint)wParam);
                break;
            case 0x0006 when _descendantHasKeyboard && (wParam & 0xffff) == 0: // WM_ACTIVATE, WA_INACTIVE
                _descendantHasKeyboard = false;
                ReportActivation(false, lParam);
                Platform.Wake();
                break;
            case 0x000f: // WM_PAINT
                PresentPaint();
                return 0;
            case 0x0318: // WM_PRINTCLIENT
                var image = PresentsWithComposition && Events is WindowHost host ? host.Frame.Image : null;
                _presentation.PrintClient(Handle, (nint)wParam, image, TransparentCaption);
                return 0;
            case 0x0010: // WM_CLOSE
                _closeRequested = true;
                Platform.Wake();
                return 0;
            case 0x0014: // WM_ERASEBKGND
                return 1;
            case 0x001a when this is WindowsWindow: // WM_SETTINGCHANGE
            case 0x031a when this is WindowsWindow: // WM_THEMECHANGED
            case 0x031e: // WM_DWMCOMPOSITIONCHANGED
                Events.BackdropChanged();
                Platform.Wake();
                break;
            case 0x001f: // WM_CANCELMODE
                CancelNativePointerCapture();
                _ = Platform.CancelTouchDrag();
                break;
            case 0x001c when wParam == 0: // WM_ACTIVATEAPP
                Platform.RetireThreadPointerCapture();
                _ = Platform.CancelTouchDrag();
                break;
            case 0x0215: // WM_CAPTURECHANGED
                NativePointerCaptureChanged();
                break;
            case 0x02e0: // WM_DPICHANGED
                Dpi = (uint)(wParam & 0xffff);
                _cursor.Rescale(Scale);
                DpiChanged(*(Win32.Rect*)lParam);
                QueueConfiguration();
                return 0;
            default:
                if (HandleInput(message, wParam, lParam, out var result))
                {
                    return result;
                }

                break;
        }

        return Win32.DefWindowProc(Handle, message, wParam, lParam);
    }

    private void ReportActivation(bool active, nint target)
    {
        if (!active && Platform.ActivationRecipient(target) is { } recipient) { Events.ActivationTransferred(recipient); }
        else { Events.ActivationChanged(active); }
    }

    private void ChangeNativeKeyboardFocus(bool focused, nint target)
    {
        _nativeKeyboardActive = focused;
        // A browser child can own keyboard messages while the containing showing remains the active window.
        _descendantHasKeyboard = !focused && Win32.IsChildWindow(Handle, target) != 0;
        if (!_descendantHasKeyboard) { ReportActivation(focused, target); }
        if (!focused)
        {
            _highSurrogate = default;
            Platform.RetireThreadPointerCapture();
            RetireNativeComposition();
        }
        Platform.Wake();
    }

    protected virtual void DpiChanged(Win32.Rect suggested) =>
        _ = Win32.SetWindowPos(Handle, 0, suggested.Left, suggested.Top, suggested.Width, suggested.Height, Win32.NoActivateOrOrder);

    internal static int Pixel(float logical, float scale) =>
        (int)Math.Clamp(Math.Floor((double)logical * scale + 0.5), int.MinValue, int.MaxValue);

    internal PointF LogicalPoint(Win32.Point point) => new(point.X / Scale, point.Y / Scale);

    internal Win32.Point ScreenPoint(PointF logical)
    {
        var physical = new Win32.Point { X = Pixel(logical.X, Scale), Y = Pixel(logical.Y, Scale) };
        _ = Win32.ClientToScreen(Handle, ref physical);
        return physical;
    }

    public void Dispose()
    {
        if (Handle == 0)
        {
            return;
        }

        ReleaseNativePointerCapture();
        DisposeTextInput();
        Platform.CancelOperations(this);
        DisposeDragTarget();
        DisposeInput();
        _accessibility?.Dispose();
        Platform.Destroy(this);
        _presentation.Dispose();
    }
}
