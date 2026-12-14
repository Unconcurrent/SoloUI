namespace SoloUI.Platform.Wayland;

// Native resources shared by windows of one connection. Optional managers may
// be absent or deliberately disabled by the client's fallback exercise options.
internal readonly record struct WaylandWindowGlobals(
    WaylandConnection Connection,
    WaylandProxy Compositor,
    WaylandProxy SharedMemory,
    WaylandProxy Shell,
    WaylandProxy? Decoration,
    WaylandProxy? Viewporter,
    WaylandProxy? FractionalScale,
    IReadOnlyDictionary<nint, int> OutputScales,
    WaylandProxy? Dialogs = null,
    WaylandWindowIcons? Icons = null,
    WaylandProxy? SessionManager = null);
