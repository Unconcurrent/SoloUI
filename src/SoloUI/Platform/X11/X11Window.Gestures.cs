using System.Drawing;
using System.Globalization;

namespace SoloUI.Platform.X11;

internal sealed partial class X11Window
{
    public WindowCapabilities Capabilities
    {
        get
        {
            var manager = Platform.Desktop.WindowManager;
            bool moveResize = manager.Supports("_NET_WM_MOVERESIZE");
            return new(moveResize && _allowedActions.HasFlag(AllowedWindowActions.Move),
                moveResize && _resizable && _allowedActions.HasFlag(AllowedWindowActions.Resize),
                manager.Supports("_GTK_SHOW_WINDOW_MENU"), manager.Supports("_NET_MOVERESIZE_WINDOW"))
            {
                Activation = manager.Supports("_NET_ACTIVE_WINDOW"),
            };
        }
    }

    public ValueTask<Result<PlatformException>> RequestActivationAsync(IPlatformSurface? source, InputOrigin origin)
    {
        uint time = 0;
        if (source is not null)
        {
            if (!Platform.Origins.TryGet(source, origin, X11InputAuthority.Activation, out var native))
            {
                return new(new Result<PlatformException>(new PlatformException("X11 refused the originating input for activation.")));
            }
            time = native.Timestamp;
        }
        return new(SendActivation(time));
    }

    public Result<PlatformException> RequestDesktopActivation(string token)
    {
        const string marker = "_TIME";
        int index = token.LastIndexOf(marker, StringComparison.Ordinal);
        uint time = 0;
        if (index >= 0)
        {
            _ = uint.TryParse(token.AsSpan(index + marker.Length), NumberStyles.None, CultureInfo.InvariantCulture, out time);
        }
        return SendActivation(time);
    }

    private Result<PlatformException> SendActivation(uint time)
    {
        var manager = Platform.Desktop.WindowManager;
        if (IsDisposed || !_shown || !manager.Supports("_NET_ACTIVE_WINDOW"))
        {
            return new(new PlatformException("The X11 window manager has no activation support."));
        }
        return manager.SendRequest(Window, "_NET_ACTIVE_WINDOW", 1, time, Platform.ActiveWindowId);
    }

    public Result<PlatformException> PlaceBeside(IPlatformWindow reference, PlacementSide side, float gap)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        var manager = Platform.Desktop.WindowManager;
        if (!Capabilities.ProgrammaticPositioning || reference is not X11Window { Mapped: true, IsDisposed: false } beside ||
            !ReferenceEquals(Platform, beside.Platform) || ReferenceEquals(this, beside))
        {
            return new(new PlatformException("X11 cannot place this window beside the supplied showing."));
        }
        var root = X11Coordinates.Translate(Connection, beside.Window, Connection.Screen.Root, Point.Empty);
        if (!root.IsSuccess) { return new(root.Error); }

        int spacing = LayoutRounding.PhysicalEdge(gap, beside._scale);
        var position = side switch
        {
            PlacementSide.Left => new Point(root.Value.X - Configuration.PixelSize.Width - spacing, root.Value.Y),
            PlacementSide.Right => new Point(root.Value.X + beside.Configuration.PixelSize.Width + spacing, root.Value.Y),
            PlacementSide.Above => new Point(root.Value.X, root.Value.Y - Configuration.PixelSize.Height - spacing),
            PlacementSide.Below => new Point(root.Value.X, root.Value.Y + beside.Configuration.PixelSize.Height + spacing),
            _ => throw new ArgumentOutOfRangeException(nameof(side)),
        };
        const uint staticGravityWithPosition = 10 | (1 << 8) | (1 << 9) | (1 << 12);
        return manager.SendRequest(Window, "_NET_MOVERESIZE_WINDOW", staticGravityWithPosition,
            unchecked((uint)position.X), unchecked((uint)position.Y));
    }

    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveMove(InputOrigin origin) =>
        BeginResizeOrMove(8, origin);

    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveResize(Edges edges, InputOrigin origin)
    {
        uint direction = edges switch
        {
            Edges.Left | Edges.Top => 0,
            Edges.Top => 1,
            Edges.Right | Edges.Top => 2,
            Edges.Right => 3,
            Edges.Right | Edges.Bottom => 4,
            Edges.Bottom => 5,
            Edges.Left | Edges.Bottom => 6,
            Edges.Left => 7,
            _ => throw new ArgumentOutOfRangeException(nameof(edges)),
        };
        return BeginResizeOrMove(direction, origin);
    }

    public Result<PlatformException> ShowSystemMenu(PointF position, InputOrigin origin)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(position));
        }

        var manager = Platform.Desktop.WindowManager;
        if (!Mapped || !manager.Supports("_GTK_SHOW_WINDOW_MENU")
            || !Platform.Origins.TryGet(this, origin, X11InputAuthority.SystemMenu, out var native))
        {
            return new(new PlatformException("The native X11 window menu is unavailable or its input authority was refused."));
        }

        var translated = X11Coordinates.Translate(Connection, Window, Connection.Screen.Root,
            new(LayoutRounding.PhysicalEdge(position.X, _scale), LayoutRounding.PhysicalEdge(position.Y, _scale)));
        if (!translated.IsSuccess)
        {
            return new(translated.Error);
        }

        return manager.SendRequest(Window, "_GTK_SHOW_WINDOW_MENU", native.Device,
            unchecked((uint)translated.Value.X), unchecked((uint)translated.Value.Y));
    }

    private Result<ValueTask<Result<PlatformException>>, PlatformException> BeginResizeOrMove(uint direction, InputOrigin origin)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        var manager = Platform.Desktop.WindowManager;
        var caps = Capabilities;
        if (!Mapped || Platform.HasPopupGrab || !(direction == 8 ? caps.InteractiveMove : caps.InteractiveResize)
            || !Platform.Origins.TryGet(this, origin, X11InputAuthority.MoveResize, out var native))
        {
            return new(new PlatformException("X11 refused move or resize authority."));
        }

        var released = Platform.ReleaseNativePress(native);
        if (!released.IsSuccess) { return new(released.Error); }
        var issued = manager.SendRequest(Window, "_NET_WM_MOVERESIZE",
            unchecked((uint)LayoutRounding.RoundPhysical(native.RootPosition.X)),
            unchecked((uint)LayoutRounding.RoundPhysical(native.RootPosition.Y)), direction, native.Button, 1);
        return issued.IsSuccess ? new(default(ValueTask<Result<PlatformException>>)) : new(issued.Error);
    }
}
