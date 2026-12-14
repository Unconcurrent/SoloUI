using System.Runtime.Versioning;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed class X11Atoms
{
    private readonly Dictionary<string, uint> _atoms = new(StringComparer.Ordinal);

    internal uint this[string name] => _atoms[name];

    internal static Result<X11Atoms, PlatformException> Create(X11Connection connection)
    {
        var atoms = new X11Atoms();
        foreach (string name in new[]
        {
            "UTF8_STRING", "WM_PROTOCOLS", "WM_DELETE_WINDOW", "WM_TAKE_FOCUS", "WM_STATE", "WM_CHANGE_STATE",
            "WM_NORMAL_HINTS", "WM_SIZE_HINTS", "WM_HINTS", "WM_TRANSIENT_FOR", "WM_CLIENT_MACHINE", "WM_CLASS",
            "_NET_WM_NAME", "_NET_WM_ICON", "_NET_WM_PID", "_NET_WM_STATE", "_NET_WM_STATE_MODAL", "_NET_WM_STATE_HIDDEN",
            "_NET_WM_STATE_MAXIMIZED_VERT", "_NET_WM_STATE_MAXIMIZED_HORZ", "_NET_WM_STATE_FULLSCREEN",
            "_NET_ACTIVE_WINDOW", "_NET_WM_MOVERESIZE", "_NET_MOVERESIZE_WINDOW", "_GTK_SHOW_WINDOW_MENU",
            "_NET_SUPPORTED", "_NET_SUPPORTING_WM_CHECK", "_NET_FRAME_EXTENTS", X11Backdrop.BlurAtom,
            "_NET_WM_WINDOW_TYPE", "_NET_WM_WINDOW_TYPE_NORMAL", "_NET_WM_WINDOW_TYPE_POPUP_MENU",
            "_NET_WM_WINDOW_TYPE_TOOLTIP", "_MOTIF_WM_HINTS", "_NET_WORKAREA", "_NET_CURRENT_DESKTOP",
            "_NET_WM_DESKTOP", "_NET_NUMBER_OF_DESKTOPS", "_NET_WM_ALLOWED_ACTIONS", "_NET_WM_ACTION_CHANGE_DESKTOP",
            "_NET_WM_ACTION_MOVE", "_NET_WM_ACTION_RESIZE", "_NET_WM_ACTION_MINIMIZE",
            "_NET_WM_ACTION_MAXIMIZE_HORZ", "_NET_WM_ACTION_MAXIMIZE_VERT",
            "RESOURCE_MANAGER", "MOUSE", "TOUCHPAD", "CLIPBOARD", "TARGETS", "TIMESTAMP", "INCR", "MULTIPLE", "ATOM_PAIR",
            "PRIMARY", "TEXT", "COMPOUND_TEXT", "text/html", "image/png", "image/jpeg", "image/gif",
            "text/plain;charset=utf-8", "text/plain", "text/uri-list", "_SOLOUI_SELECTION",
            "XdndAware", "XdndProxy", "XdndEnter", "XdndPosition", "XdndStatus", "XdndLeave", "XdndDrop", "XdndFinished",
            "XdndSelection", "XdndTypeList", "XdndActionList", "XdndActionCopy", "XdndActionMove", "XdndActionLink",
        })
        {
            var atom = connection.Atom(name);
            if (!atom.IsSuccess)
            {
                return new(atom.Error);
            }

            atoms._atoms.Add(name, atom.Value);
        }

        return new(atoms);
    }
}
