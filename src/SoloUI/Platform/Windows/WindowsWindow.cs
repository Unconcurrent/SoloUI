using System.Drawing;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsWindow(
    WindowsPlatform platform, ISurfaceEvents events, WindowsWindow? owner, WindowOptions options)
    : WindowsSurface(platform, events, owner), IPlatformWindow
{
    private const uint _captionStyle = 0x00c00000;
    private const uint _overlapped = 0x00ca0000;
    private const uint _resizableStyle = 0x00050000;
    private SizeF _minimum = options.MinimumSize;
    private SizeF _maximum = options.MaximumSize;

    private bool _clientDecorations;

    internal uint Style
    {
        get
        {
            uint style = options.Resizable ? _overlapped | _resizableStyle : _overlapped;
            return _clientDecorations ? style & ~_captionStyle : style;
        }
    }

    public WindowCapabilities Capabilities => new(true, options.Resizable, true, true) { Activation = true };

    public ValueTask<Result<PlatformException>> RequestActivationAsync(IPlatformSurface? source, InputOrigin origin)
    {
        if (Handle == 0 || Win32.IsWindowVisible(Handle) == 0 || Win32.SetForegroundWindow(Handle) == 0)
        {
            return new(new Result<PlatformException>(new PlatformException("Windows refused the foreground request.")));
        }
        return default;
    }
    protected override bool SystemTitleBar => !_fullScreen && !_clientDecorations;

    internal void ConfigureDecorations()
    {
        if (!options.PreferClientDecorations)
        {
            _ = TryEnableCaption();
            return;
        }
        if (!ReadFrame(out var original)) { return; }

        // Create the hidden HWND as an ordinary overlapped window for its native placement, then remove its caption.
        var client = original with { Style = original.Style & ~_captionStyle };
        _clientDecorations = ApplyFrame(client, exactBounds: false);
        if (!_clientDecorations) { RollBack(original, wasFullScreen: false); }
    }

    protected override WindowState ConfirmedState => Win32.IsIconic(Handle) != 0 ? WindowState.Minimized
        : _fullScreen ? WindowState.FullScreen : Win32.IsZoomed(Handle) != 0 ? WindowState.Maximized : WindowState.Normal;

    protected override SizeF SuggestedBounds
    {
        get
        {
            var work = Win32.GetMonitor(Win32.MonitorFromWindow(Handle, 2)).Work;
            var border = OuterSize(SizeF.Empty, Dpi);
            return new(Math.Max(0, work.Width - border.Width) / Scale, Math.Max(0, work.Height - border.Height) / Scale);
        }
    }

    public void Show()
    {
        SetVisible(true, StartupShowCommand(_requested, options.ShowWithoutActivation));
        if (_requested == WindowState.FullScreen)
        {
            ApplyState(_requested);
        }
    }

    public void Hide() => SetVisible(false, 0);
    public void SetTitle(string title) => _ = Win32.SetWindowText(Handle, title);

    public void SetSizeLimits(in SizeF minimum, in SizeF maximum)
    {
        _minimum = minimum;
        _maximum = maximum;
        if (ConfirmedState == WindowState.Normal && Win32.GetClientRect(Handle, out var client) != 0)
        {
            RequestSize(new SizeF(client.Width / Scale, client.Height / Scale));
        }
    }

    public void RequestSize(in SizeF size)
    {
        if (ConfirmedState != WindowState.Normal)
        {
            return;
        }

        var client = ClampClientSize(size, Dpi);
        var outer = AddFrame(client, Dpi);
        _ = Win32.SetWindowPos(Handle, 0, 0, 0, outer.Width, outer.Height, Win32.SizeOnly);
        QueueConfiguration();
    }

    private Size ClampClientSize(SizeF size, uint dpi)
    {
        var scale = dpi / 96f;
        var caption = _hostCaption ? options.NativeCaptionMinimumSize : SizeF.Empty;
        var lowerX = Math.Max(1, (int)Math.Ceiling(Math.Max(_minimum.Width, caption.Width) * scale));
        var lowerY = Math.Max(1, (int)Math.Ceiling(Math.Max(_minimum.Height, caption.Height) * scale));
        var upperX = _maximum.Width <= 0 ? int.MaxValue : Math.Max(lowerX, (int)Math.Floor(_maximum.Width * scale));
        var upperY = _maximum.Height <= 0 ? int.MaxValue : Math.Max(lowerY, (int)Math.Floor(_maximum.Height * scale));
        return new(Math.Clamp(Pixel(size.Width, scale), lowerX, upperX), Math.Clamp(Pixel(size.Height, scale), lowerY, upperY));
    }

    internal Size OuterSize(SizeF size, uint dpi) => AddFrame(
        new Size(Pixel(size.Width, dpi / 96f), Pixel(size.Height, dpi / 96f)), dpi);

    private Size AddFrame(Size client, uint dpi)
    {
        if (_hostCaption)
        {
            return _styledCaption ? client : new Size(client.Width + HostedRightReservation(dpi), client.Height);
        }
        var rect = new Win32.Rect { Right = client.Width, Bottom = client.Height };
        WindowsDpi.AdjustFrame(ref rect, _fullScreen ? Win32.PopupStyle : Style, dpi);
        return new(rect.Width, rect.Height);
    }

    public Result<PlatformException> PlaceBeside(IPlatformWindow reference, PlacementSide side, float gap)
    {
        if (reference is not WindowsWindow other || ConfirmedState != WindowState.Normal ||
            Win32.GetWindowRect(other.Handle, out var anchor) == 0 || Win32.GetWindowRect(Handle, out var bounds) == 0)
        {
            return new(new PlatformException("The windows cannot be placed in their current state."));
        }

        var error = RelativePlacementError(anchor, bounds, side, Pixel(gap, other.Scale), out var placed);
        if (error != null) { return new(new PlatformException(error)); }
        return Win32.SetWindowPos(Handle, 0, placed.Left, placed.Top, 0, 0, Win32.PositionOnly) == 0
            ? new(WindowsPlatform.LastError("SetWindowPos")) : default;
    }

    public bool TryPlacePairBeside(IPlatformWindow first, IPlatformWindow second,
        ReadOnlySpan<WindowPairPlacement> placements, float gap)
    {
        if (first is not WindowsWindow { ConfirmedState: WindowState.Normal } a ||
            second is not WindowsWindow { ConfirmedState: WindowState.Normal } b ||
            Win32.GetWindowRect(Handle, out var owner) == 0 ||
            Win32.GetWindowRect(a.Handle, out var firstBounds) == 0 ||
            Win32.GetWindowRect(b.Handle, out var secondBounds) == 0)
        {
            return false;
        }

        int ownerGap = Pixel(gap, Scale);
        foreach (var placement in placements)
        {
            Win32.Rect firstFrame, secondFrame;
            if (placement.Anchor == WindowPairAnchor.Second)
            {
                if (RelativePlacementError(owner, secondBounds, placement.Second, ownerGap, out secondFrame) != null ||
                    RelativePlacementError(secondFrame, firstBounds, placement.First, Pixel(gap, b.Scale), out firstFrame) != null)
                {
                    continue;
                }
            }
            else
            {
                bool chain = placement.Anchor == WindowPairAnchor.First;
                if (RelativePlacementError(owner, firstBounds, placement.First, ownerGap, out firstFrame) != null ||
                    RelativePlacementError(chain ? firstFrame : owner, secondBounds, placement.Second,
                        chain ? Pixel(gap, a.Scale) : ownerGap, out secondFrame) != null)
                {
                    continue;
                }
            }

            if (Overlaps(firstFrame, secondFrame) || Overlaps(owner, firstFrame) || Overlaps(owner, secondFrame)) { continue; }
            var batch = Win32.BeginDeferWindowPos(2);
            if (batch == 0) { return false; }
            batch = Win32.DeferWindowPos(batch, a.Handle, 0, firstFrame.Left, firstFrame.Top, 0, 0, Win32.PositionOnly);
            if (batch == 0) { return false; }
            batch = Win32.DeferWindowPos(batch, b.Handle, 0, secondFrame.Left, secondFrame.Top, 0, 0, Win32.PositionOnly);
            return batch != 0 && Win32.EndDeferWindowPos(batch) != 0;
        }

        return false;
    }

    private static bool Overlaps(in Win32.Rect a, in Win32.Rect b) =>
        a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    private static string? RelativePlacementError(in Win32.Rect anchor, in Win32.Rect bounds, PlacementSide side,
        int distance, out Win32.Rect placed)
    {
        placed = default;
        bool horizontal = side is PlacementSide.Left or PlacementSide.Right;
        long x = side switch
        {
            PlacementSide.Left => (long)anchor.Left - bounds.Width - distance,
            PlacementSide.Right => (long)anchor.Right + distance,
            _ => anchor.Left,
        };
        long y = side switch
        {
            PlacementSide.Above => (long)anchor.Top - bounds.Height - distance,
            PlacementSide.Below => (long)anchor.Bottom + distance,
            _ => anchor.Top,
        };
        if (x < int.MinValue || y < int.MinValue || x + bounds.Width > int.MaxValue || y + bounds.Height > int.MaxValue)
        {
            return "The requested window placement is outside the supported desktop coordinates.";
        }

        var proposed = new Win32.Rect
        {
            Left = (int)x,
            Top = (int)y,
            Right = (int)(x + bounds.Width),
            Bottom = (int)(y + bounds.Height),
        };
        var work = Win32.GetMonitor(Win32.MonitorFromRect(in proposed, 2)).Work;
        long lastX = (long)work.Right - bounds.Width;
        long lastY = (long)work.Bottom - bounds.Height;
        if (lastX < work.Left || lastY < work.Top ||
            (horizontal ? x < work.Left || x > lastX : y < work.Top || y > lastY))
        {
            return "There is no room for the window on the requested side.";
        }

        // Keep the requested side and gap. Align the other axis within the monitor's work area.
        if (horizontal) { y = Math.Clamp(y, work.Top, lastY); }
        else { x = Math.Clamp(x, work.Left, lastX); }
        placed = new Win32.Rect
        {
            Left = (int)x,
            Top = (int)y,
            Right = (int)(x + bounds.Width),
            Bottom = (int)(y + bounds.Height),
        };
        return null;
    }

    public void SetModalBlocked(bool blocked)
    {
        if (blocked) { CancelStyledCaptionPress(); }
        _ = Win32.EnableWindow(Handle, blocked ? 0 : 1);
    }

    public void SetModal(bool modal)
    {
        if (!modal && Handle != 0 && Win32.GetForegroundWindow() == Handle
            && Owner is { Visible: true, Handle: not 0 } owner && Win32.IsWindowEnabled(owner.Handle) != 0)
        {
            _ = Win32.SetForegroundWindow(owner.Handle);
        }
    }
    internal override nint Dispatch(uint message, nuint wParam, nint lParam)
    {
        if (HandleStyledCaptionInput(message, wParam, lParam) || HandleCaptionIconInput(message, wParam, lParam)) { return 0; }
        if (_captionPointerMoving && message == 0x0020) // WM_SETCURSOR
        {
            ApplyNonClientCursor(Input.Cursor.Grabbing);
            return 1;
        }
        if (HostsCaption && !_styledCaption && Win32.DwmDefWindowProc(Handle, message, wParam, lParam, out var captionResult) != 0)
        {
            return captionResult;
        }

        if (message == 0x0083 && wParam != 0 && UsesFullClient) // WM_NCCALCSIZE
        {
            ArrangeHostedClient((Win32.Rect*)lParam);
            return 0;
        }
        if (HostsCaption && DispatchHostedCaption(message, wParam, lParam) is { } hostedResult) { return hostedResult; }

        if (message == 0x0024 && !_fullScreen && !_changingFrame) // WM_GETMINMAXINFO
        {
            var limits = (Win32.MinMaxInfo*)lParam;
            var minimum = ClampClientSize(_minimum, Dpi);
            var minFrame = AddFrame(minimum, Dpi);
            limits->MinTrack.X = Math.Max(limits->MinTrack.X, minFrame.Width);
            limits->MinTrack.Y = Math.Max(limits->MinTrack.Y, minFrame.Height);
            if (_maximum.Width > 0 || _maximum.Height > 0)
            {
                var maxFrame = AddFrame(ClampClientSize(_maximum, Dpi), Dpi);
                if (_maximum.Width > 0)
                {
                    limits->MaxTrack.X = Math.Max(limits->MinTrack.X, maxFrame.Width);
                }

                if (_maximum.Height > 0)
                {
                    limits->MaxTrack.Y = Math.Max(limits->MinTrack.Y, maxFrame.Height);
                }
            }

            return 0;
        }

        return base.Dispatch(message, wParam, lParam);
    }

    private nint? DispatchHostedCaption(uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case 0x0046 when _styledCaption && !_changingFrame && ConfirmedState == WindowState.Maximized: // WM_WINDOWPOSCHANGING
                return ConstrainStyledMaximize(lParam);
            case 0x0084: // WM_NCHITTEST
                return CaptionHitTest(lParam);
            case 0x0086 when _styledCaption && Visible && Win32.IsIconic(Handle) == 0: // WM_NCACTIVATE
                // Keep User32's activation handling while leaving the styled caption to the client painter.
                return Win32.DefWindowProc(Handle, message, wParam, -1);
            case 0x0020 when ((int)lParam & 0xffff) is 2 or 3 && Win32.GetCapture() == 0: // WM_SETCURSOR, HTCAPTION or HTSYSMENU
                ApplyNonClientCursor(Input.Cursor.Grab);
                return 1;
            case 0x00a5 when wParam is 2 or 3 && Win32.GetCapture() == 0: // WM_NCRBUTTONUP, HTCAPTION or HTSYSMENU
                Platform.Enqueue(new WindowMenu(this, UnpackPoint(lParam)));
                return 0;
            case 0x0216 when WindowsPlatform.IsButtonHeld(Input.PointerButton.Left): // WM_MOVING
                _captionPointerMoving = true;
                ApplyNonClientCursor(Input.Cursor.Grabbing);
                break;
            case 0x0232: // WM_EXITSIZEMOVE
                QueueConfiguration();
                if (_captionPointerMoving) { RestoreCaptionHoverCursor(); }
                break;
            case 0x0006: // WM_ACTIVATE
                _ = ExtendCaptionFrame(true);
                break;
        }
        return null;
    }
}
