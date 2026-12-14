using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsWindow
{
    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveMove(InputOrigin origin) =>
        QueueSystemCommand(0xf012, origin);

    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveResize(Edges edges, InputOrigin origin)
    {
        var direction = edges switch
        {
            Edges.Left => 1u,
            Edges.Right => 2u,
            Edges.Top => 3u,
            Edges.Top | Edges.Left => 4u,
            Edges.Top | Edges.Right => 5u,
            Edges.Bottom => 6u,
            Edges.Bottom | Edges.Left => 7u,
            Edges.Bottom | Edges.Right => 8u,
            _ => 0u,
        };
        return direction == 0 || !Capabilities.InteractiveResize
            ? new(new PlatformException("Windows cannot resize the requested edges."))
            : QueueSystemCommand(0xf000u + direction, origin);
    }

    private Result<ValueTask<Result<PlatformException>>, PlatformException> QueueSystemCommand(uint command, InputOrigin origin)
    {
        if (ConfirmedState != WindowState.Normal || ClaimPointerHandoff(origin) == PointerButton.None)
        {
            return new(new PlatformException("Windows cannot start the operation from this input."));
        }

        var operation = new WindowGesture(this, command, origin);
        Platform.Enqueue(operation);
        return new(operation.Completion);
    }

    public Result<PlatformException> ShowSystemMenu(PointF position, InputOrigin origin)
    {
        if (!Platform.HasOrigin(this, origin) || _fullScreen)
        {
            return new(new PlatformException("The Windows system menu is unavailable for this input."));
        }

        Platform.Enqueue(new WindowMenu(this, ScreenPoint(position)));
        return default;
    }

    private CaptionIconPress? _captionIconPress;

    private bool HandleCaptionIconInput(uint message, nuint hit, nint coordinates)
    {
        if (HostsCaption && hit == 3 && message is 0x00a1 or 0x00a3) // WM_NCLBUTTONDOWN or WM_NCLBUTTONDBLCLK
        {
            if (Win32.GetCapture() == 0 && WindowsPlatform.IsButtonHeld(PointerButton.Left))
            {
                _ = Win32.SetCapture(Handle);
                if (Win32.GetCapture() == Handle) { _captionIconPress = new(this, coordinates); }
            }

            return true;
        }

        if (_captionIconPress is not { } press) { return false; }
        switch (message)
        {
            case 0x0200: // WM_MOUSEMOVE during capture
                Win32.Point point = UnpackPoint(coordinates);
                if (!press.MoveQueued && Win32.ClientToScreen(Handle, ref point) != 0 && press.PastDragThreshold(point))
                {
                    press.MoveQueued = true;
                    Platform.Enqueue(press);
                }
                return true;
            case 0x0202: // WM_LBUTTONUP during capture
                var released = UnpackPoint(coordinates);
                bool click = !press.MoveQueued && _captionSystemIcon.Contains(released.X, released.Y);
                EndCaptionIconPress(press);
                if (click)
                {
                    Platform.Enqueue(new WindowMenu(this,
                        ScreenPoint(new PointF(_captionSystemIcon.Left / Scale, _captionSystemIcon.Bottom / Scale))));
                }
                return true;
            case 0x0100 when hit == 0x1b: // Escape cancels before a native move starts.
                EndCaptionIconPress(press);
                return true;
            case 0x001f: // WM_CANCELMODE
                EndCaptionIconPress(press);
                break;
            case 0x0215 when coordinates != Handle: // WM_CAPTURECHANGED
                _captionIconPress = null;
                break;
        }

        return false;
    }

    private static Win32.Point UnpackPoint(nint packed) =>
        new() { X = (short)packed, Y = (short)(packed >> 16) };

    private void EndCaptionIconPress(CaptionIconPress press)
    {
        if (!ReferenceEquals(_captionIconPress, press)) { return; }
        _captionIconPress = null;
        if (Win32.GetCapture() == Handle) { _ = Win32.ReleaseCapture(); }
    }

    private sealed class CaptionIconPress(WindowsWindow window, nint start) : WindowsPlatform.NativeOperation
    {
        internal bool MoveQueued { get; set; }
        internal override WindowsSurface Owner => window;
        internal override bool RequiresLivePress => true;

        internal bool PastDragThreshold(Win32.Point point)
        {
            var origin = UnpackPoint(start);
            return Math.Abs(point.X - origin.X) >= Win32.GetSystemMetricsForDpi(68, window.Dpi) || // SM_CXDRAG
                Math.Abs(point.Y - origin.Y) >= Win32.GetSystemMetricsForDpi(69, window.Dpi); // SM_CYDRAG
        }

        internal override void Run()
        {
            if (!ReferenceEquals(window._captionIconPress, this)) { return; }
            var handle = window.Handle;
            if (window.HasNativeGestureCapture && window.Platform.ReleaseGestureCapture(() => window.EndCaptionIconPress(this)) &&
                window.Handle == handle && window.HostsCaption && Win32.IsWindowEnabled(handle) != 0 &&
                Win32.GetCapture() == 0 && Win32.GetForegroundWindow() == handle &&
                !WindowsPlatform.HasQueuedButtonTransitions && WindowsPlatform.IsButtonHeld(PointerButton.Left))
            {
                // User32 owns the move loop, including snapping and dragging a maximized window back to normal.
                _ = Win32.DefWindowProc(handle, 0x00a1, 2, start);
            }
            else { CancelPending(); }
        }

        internal override void CancelPending() => window.EndCaptionIconPress(this);
        internal override void CancelActive() => CancelNativeWindowCommand(window);
    }

    private sealed class WindowMenu(WindowsWindow window, Win32.Point point) : WindowsPlatform.NativeOperation
    {
        internal override WindowsSurface Owner => window;

        internal override void Run()
        {
            var menu = Win32.GetSystemMenu(window.Handle, 0);
            var selected = Win32.TrackPopupMenuEx(menu, 0x0182, point.X, point.Y, window.Handle, 0);
            if (selected != 0 && window.Handle != 0)
            {
                _ = Win32.PostMessage(window.Handle, 0x0112, selected, 0);
            }
        }

        internal override void CancelPending()
        {
        }

        internal override void CancelActive() => CancelNativeWindowCommand(window);
    }

    private sealed class WindowGesture(WindowsWindow window, uint command, InputOrigin press) : WindowsPlatform.NativeOperation
    {
        private readonly TaskCompletionSource<Result<PlatformException>> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal override WindowsSurface Owner => window;
        internal override bool RequiresLivePress => true;
        internal ValueTask<Result<PlatformException>> Completion => new(_completion.Task);

        internal override void Run()
        {
            if (window.ConfirmedState != WindowState.Normal || !window.IssuePointerHandoff(press) ||
                window.ConfirmedState != WindowState.Normal)
            {
                CancelPending();
                return;
            }

            _ = Win32.SendMessage(window.Handle, 0x0112, command, 0);
            _completion.TrySetResult(default);
        }

        internal override void CancelPending()
        {
            window.CancelPointerHandoff(press);
            _completion.TrySetResult(new(new PlatformException("The pointer gesture ended before Windows started the window operation.")));
        }

        internal override void CancelActive() => CancelNativeWindowCommand(window);
    }

    private static void CancelNativeWindowCommand(WindowsWindow window) => _ = Win32.PostMessage(window.Handle, 0x001f, 0, 0);
}
