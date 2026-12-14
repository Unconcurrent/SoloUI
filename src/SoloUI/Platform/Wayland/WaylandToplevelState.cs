namespace SoloUI.Platform.Wayland;

internal static class WaylandToplevelState
{
    internal static WindowState Confirmed(ReadOnlySpan<uint> states)
    {
        // Fullscreen may coexist with a retained maximized state. It takes
        // precedence until the compositor actually confirms leaving fullscreen.
        if (states.Contains(2u))
        {
            return WindowState.FullScreen;
        }

        return states.Contains(1u) ? WindowState.Maximized : WindowState.Normal;
    }
}
