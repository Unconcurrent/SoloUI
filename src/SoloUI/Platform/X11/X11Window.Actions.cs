using System.Runtime.InteropServices;

namespace SoloUI.Platform.X11;

internal sealed partial class X11Window
{
    [Flags]
    private enum AllowedWindowActions
    {
        None = 0,
        Move = 1,
        Resize = 2,
        Minimize = 4,
        Maximize = 8,
        ChangeDesktop = 16,
        All = Move | Resize | Minimize | Maximize | ChangeDesktop,
    }

    private AllowedWindowActions _allowedActions;

    private AllowedWindowActions ReadAllowedWindowActions()
    {
        if (!Platform.Desktop.WindowManager.Supports("_NET_WM_ALLOWED_ACTIONS")) { return AllowedWindowActions.All; }
        const uint atom = 4;
        var read = X11PropertyReply.Read(Connection, Window, Atoms["_NET_WM_ALLOWED_ACTIONS"], atom);
        if (!read.IsSuccess) { return AllowedWindowActions.None; }
        using var reply = read.Value;
        if (reply.Type == 0) { return AllowedWindowActions.All; }
        if (reply.Type != atom || reply.Format != 32) { return AllowedWindowActions.None; }

        var native = MemoryMarshal.Cast<byte, uint>(reply.Bytes);
        var actions = AllowedWindowActions.None;
        if (native.Contains(Atoms["_NET_WM_ACTION_MOVE"])) { actions |= AllowedWindowActions.Move; }
        if (native.Contains(Atoms["_NET_WM_ACTION_RESIZE"])) { actions |= AllowedWindowActions.Resize; }
        if (native.Contains(Atoms["_NET_WM_ACTION_MINIMIZE"])) { actions |= AllowedWindowActions.Minimize; }
        if (native.Contains(Atoms["_NET_WM_ACTION_CHANGE_DESKTOP"])) { actions |= AllowedWindowActions.ChangeDesktop; }
        if (native.Contains(Atoms["_NET_WM_ACTION_MAXIMIZE_HORZ"]) && native.Contains(Atoms["_NET_WM_ACTION_MAXIMIZE_VERT"]))
        {
            actions |= AllowedWindowActions.Maximize;
        }
        return actions;
    }
}
