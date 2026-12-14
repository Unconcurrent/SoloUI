using System.Drawing;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.X11;

internal sealed unsafe partial class X11Window
{
    internal override void NativeEvent(byte kind, nint nativeEvent)
    {
        byte* data = (byte*)nativeEvent;
        switch (kind)
        {
            case 12:
                Exposed();
                break;
            case 17:
                _resources.Destroyed = true;
                Mapped = false;
                Platform.ReportFailure(new PlatformException("The native X11 window was destroyed externally."));
                break;
            case 18:
                Mapped = false;
                _onAllDesktops = null;
                QueueState();
                break;
            case 19:
                Mapped = _shown;
                if (_shown)
                {
                    ApplyStartupPosition();
                    Exposed();
                    if (_stateRequested)
                    {
                        SendStateRequest();
                    }

                    if (_modal)
                    {
                        SetModal(true);
                    }

                    RefreshCaptionState(readActions: true);
                    QueueState();
                }

                break;
            case 21 when _preferClientDecorations: // ReparentNotify can change the managed frame.
                QueueState();
                break;
            case 22:
                var pixels = new Size(*(ushort*)(data + 20), *(ushort*)(data + 22));
                if (pixels.Width > 0 && pixels.Height > 0)
                {
                    ConfigureGeometry(pixels);
                }

                break;
            case 28 when *(uint*)(data + 8) == Atoms["_NET_WM_STATE"] || *(uint*)(data + 8) == Atoms["WM_STATE"]:
                QueueState();
                break;
            case 28 when *(uint*)(data + 8) == Atoms["_NET_WM_DESKTOP"]:
                RefreshCaptionState(readActions: false);
                break;
            case 28 when *(uint*)(data + 8) == Atoms["_NET_WM_ALLOWED_ACTIONS"]:
                RefreshCaptionState(readActions: true);
                break;
            case 28 when _preferClientDecorations && *(uint*)(data + 8) == Atoms["_NET_FRAME_EXTENTS"]:
                QueueState();
                break;
            case 33 when data[1] == 32 && *(uint*)(data + 8) == Atoms["WM_PROTOCOLS"]:
                uint operation = *(uint*)(data + 12);
                if (operation == Atoms["WM_DELETE_WINDOW"])
                {
                    Events.CloseRequested();
                }
                else if (operation == Atoms["WM_TAKE_FOCUS"] && _shown)
                {
                    _ = XcbWindowNative.Focus(Connection.Handle, 1, Window, *(uint*)(data + 16));
                }

                break;
        }
    }

    internal bool PumpState()
    {
        if (_stateReply.Sequence == 0
            || XcbExtensions.PollReply(Connection.Handle, _stateReply.Sequence, out nint reply, out nint error) == 0)
        {
            return false;
        }

        _stateReply = default;
        try
        {
            if (error != 0 || reply == 0)
            {
                Platform.ReportFailure(error != 0 ? X11Connection.ProtocolFailure(error)
                    : new PlatformException("The X11 state request lost its connection."));
                return true;
            }

            if (((uint*)reply)[3] != 0)
            {
                Platform.ReportFailure(new PlatformException("The X11 window-state property exceeds its native extent."));
                return true;
            }

            bool hidden = false;
            bool fullscreen = false;
            bool horizontal = false;
            bool vertical = false;
            if (((uint*)reply)[2] == 4 && ((byte*)reply)[1] == 32)
            {
                var values = new ReadOnlySpan<uint>((void*)XcbWindowNative.PropertyValue(reply),
                    XcbWindowNative.PropertyLength(reply) / sizeof(uint));
                hidden = values.Contains(Atoms["_NET_WM_STATE_HIDDEN"]);
                fullscreen = values.Contains(Atoms["_NET_WM_STATE_FULLSCREEN"]);
                horizontal = values.Contains(Atoms["_NET_WM_STATE_MAXIMIZED_HORZ"]);
                vertical = values.Contains(Atoms["_NET_WM_STATE_MAXIMIZED_VERT"]);
            }

            uint legacyState = ReadLegacyWindowState();
            hidden |= legacyState == 3; // ICCCM IconicState

            var state = hidden ? WindowState.Minimized : fullscreen ? WindowState.FullScreen
                : horizontal && vertical ? WindowState.Maximized : WindowState.Normal;
            if (_preferClientDecorations && state is WindowState.Normal or WindowState.Maximized)
            {
                _confirmedUndecorated = ReadUndecoratedFrame(legacyState);
            }
            Configure(Configuration with
            {
                State = state,
                SystemTitleBar = HasSystemTitleBar(state),
            });
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
            if (_stateAgain && !IsDisposed)
            {
                _stateAgain = false;
                QueueState();
            }
        }

        return true;
    }

    internal void UpdateMonitorGeometry()
    {
        ReadCaptionState(readActions: true);
        ConfigureGeometry(Configuration.PixelSize, desktopChanged: true);
    }

    private void ConfigureGeometry(Size pixels, bool desktopChanged = false)
    {
        var origin = X11Coordinates.Translate(Connection, Window, Connection.Screen.Root, Point.Empty);
        Point position = origin.IsSuccess ? origin.Value : Point.Empty;
        float next = Platform.Desktop.ScaleAt(position);
        if (_scale != next)
        {
            SizeF logical = Configuration.Size;
            _scale = next;
            WriteSizeLimits();
            RequestSize(logical);
        }
        Configure(Configuration with
        {
            PixelSize = pixels,
            Size = new(pixels.Width / _scale, pixels.Height / _scale),
            Scale = _scale,
            SuggestedBounds = Platform.Desktop.SuggestedBounds(position, _scale).Size,
            SystemTitleBar = HasSystemTitleBar(Configuration.State),
            DesktopPosition = _trackDesktopPlacement && Mapped && origin.IsSuccess
                ? new(DesktopCoordinates.X11, position) : null,
        }, force: desktopChanged);
        Platform.OwnerMoved(this);
    }

    private bool HasSystemTitleBar(WindowState state) =>
        state != WindowState.FullScreen && Platform.Desktop.WindowManager.HasSystemChrome && !_confirmedUndecorated;

    private uint ReadLegacyWindowState()
    {
        uint property = Atoms["WM_STATE"];
        var legacy = X11PropertyReply.Read(Connection, Window, property, property);
        if (!legacy.IsSuccess) { return 0; }
        using var value = legacy.Value;
        return value.Type == property && value.Format == 32 && value.Bytes.Length >= 4
            ? MemoryMarshal.Read<uint>(value.Bytes) : 0;
    }

    private bool ReadUndecoratedFrame(uint legacyState)
    {
        var result = X11PropertyReply.Read(Connection, Window, Atoms["_NET_FRAME_EXTENTS"], 6, 16);
        if (!result.IsSuccess) { return false; }
        using var reply = result.Value;
        if (reply.Type == 0)
        {
            // KWin omits zero extents on some managed XWayland windows. An extent-aware WM announces its
            // retained frame separately even when that frame is outside the X11 hierarchy.
            return Mapped && legacyState == 1 && Platform.Desktop.WindowManager.Supports("_NET_FRAME_EXTENTS") &&
                ActualFrameMatchesClient();
        }
        return reply.Type == 6 && reply.Format == 32 && reply.Bytes.Length == 16 &&
            !reply.Bytes.ContainsAnyExcept((byte)0);
    }

    private void QueueState()
    {
        if (_stateReply.Sequence != 0)
        {
            _stateAgain = true;
        }
        else
        {
            _stateReply = XcbWindowNative.GetProperty(Connection.Handle, 0, Window, Atoms["_NET_WM_STATE"], 4, 0, 1024);
        }
    }

    private void SendStateRequest()
    {
        _stateRequested = false;
        var manager = Platform.Desktop.WindowManager;
        if (_requestedState == WindowState.Minimized)
        {
            manager.Send(Window, "WM_CHANGE_STATE", 3);
            return;
        }

        if (!Mapped)
        {
            _ = XcbWindowNative.Map(Connection.Handle, Window);
        }

        manager.Send(Window, "_NET_WM_STATE", _requestedState == WindowState.FullScreen ? 1u : 0,
            Atoms["_NET_WM_STATE_FULLSCREEN"], 0, 1);
        manager.Send(Window, "_NET_WM_STATE", _requestedState == WindowState.Maximized ? 1u : 0,
            Atoms["_NET_WM_STATE_MAXIMIZED_HORZ"], Atoms["_NET_WM_STATE_MAXIMIZED_VERT"], 1);
    }
}
