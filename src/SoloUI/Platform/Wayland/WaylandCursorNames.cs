using SoloUI.Input;

namespace SoloUI.Platform.Wayland;

internal static class WaylandCursorNames
{
    internal static uint Shape(SystemCursor kind) => kind switch
    {
        SystemCursor.Arrow => 1,
        SystemCursor.IBeam => 9,
        SystemCursor.Hand => 4,
        SystemCursor.Progress => 5,
        SystemCursor.Wait => 6,
        SystemCursor.Crosshair => 8,
        SystemCursor.Move => 13,
        SystemCursor.NotAllowed => 15,
        SystemCursor.Grab => 16,
        SystemCursor.Grabbing => 17,
        SystemCursor.ResizeHorizontal => 26,
        SystemCursor.ResizeVertical => 27,
        SystemCursor.ResizeTopLeftBottomRight => 29,
        SystemCursor.ResizeTopRightBottomLeft => 28,
        SystemCursor.Alias => 11,
        SystemCursor.Cell => 7,
        SystemCursor.Copy => 12,
        SystemCursor.Help => 3,
        SystemCursor.NoDrop => 14,
        SystemCursor.VerticalText => 10,
        SystemCursor.ZoomIn => 33,
        SystemCursor.ZoomOut => 34,
        SystemCursor.ResizeEast => 18,
        SystemCursor.ResizeNorth => 19,
        SystemCursor.ResizeNorthEast => 20,
        SystemCursor.ResizeNorthWest => 21,
        SystemCursor.ResizeSouth => 22,
        SystemCursor.ResizeSouthEast => 23,
        SystemCursor.ResizeSouthWest => 24,
        SystemCursor.ResizeWest => 25,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
