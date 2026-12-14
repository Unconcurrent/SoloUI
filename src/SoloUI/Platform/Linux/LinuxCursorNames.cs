using SoloUI.Input;

namespace SoloUI.Platform.Linux;

internal static class LinuxCursorNames
{
    internal static ReadOnlySpan<byte> Name(SystemCursor kind) => kind switch
    {
        SystemCursor.Arrow => "default\0"u8,
        SystemCursor.IBeam => "text\0"u8,
        SystemCursor.Hand => "pointer\0"u8,
        SystemCursor.Progress => "progress\0"u8,
        SystemCursor.Wait => "wait\0"u8,
        SystemCursor.Crosshair => "crosshair\0"u8,
        SystemCursor.Move => "move\0"u8,
        SystemCursor.NotAllowed => "not-allowed\0"u8,
        SystemCursor.Grab => "grab\0"u8,
        SystemCursor.Grabbing => "grabbing\0"u8,
        SystemCursor.ResizeHorizontal => "ew-resize\0"u8,
        SystemCursor.ResizeVertical => "ns-resize\0"u8,
        SystemCursor.ResizeTopLeftBottomRight => "nwse-resize\0"u8,
        SystemCursor.ResizeTopRightBottomLeft => "nesw-resize\0"u8,
        SystemCursor.Alias => "alias\0"u8,
        SystemCursor.Cell => "cell\0"u8,
        SystemCursor.Copy => "copy\0"u8,
        SystemCursor.Help => "help\0"u8,
        SystemCursor.NoDrop => "no-drop\0"u8,
        SystemCursor.VerticalText => "vertical-text\0"u8,
        SystemCursor.ZoomIn => "zoom-in\0"u8,
        SystemCursor.ZoomOut => "zoom-out\0"u8,
        SystemCursor.ResizeEast => "e-resize\0"u8,
        SystemCursor.ResizeNorth => "n-resize\0"u8,
        SystemCursor.ResizeNorthEast => "ne-resize\0"u8,
        SystemCursor.ResizeNorthWest => "nw-resize\0"u8,
        SystemCursor.ResizeSouth => "s-resize\0"u8,
        SystemCursor.ResizeSouthEast => "se-resize\0"u8,
        SystemCursor.ResizeSouthWest => "sw-resize\0"u8,
        SystemCursor.ResizeWest => "w-resize\0"u8,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    internal static ReadOnlySpan<byte> LegacyName(SystemCursor kind) => kind switch
    {
        SystemCursor.Arrow => "left_ptr\0"u8,
        SystemCursor.IBeam => "xterm\0"u8,
        SystemCursor.Hand => "hand2\0"u8,
        SystemCursor.Progress => "left_ptr_watch\0"u8,
        SystemCursor.Wait => "watch\0"u8,
        SystemCursor.Crosshair => "cross\0"u8,
        SystemCursor.Move => "fleur\0"u8,
        SystemCursor.NotAllowed => "crossed_circle\0"u8,
        SystemCursor.Grab => "openhand\0"u8,
        SystemCursor.Grabbing => "closedhand\0"u8,
        SystemCursor.ResizeHorizontal => "sb_h_double_arrow\0"u8,
        SystemCursor.ResizeVertical => "sb_v_double_arrow\0"u8,
        SystemCursor.ResizeTopLeftBottomRight => "bd_double_arrow\0"u8,
        SystemCursor.ResizeTopRightBottomLeft => "fd_double_arrow\0"u8,
        SystemCursor.Help => "question_arrow\0"u8,
        SystemCursor.ResizeEast => "right_side\0"u8,
        SystemCursor.ResizeNorth => "top_side\0"u8,
        SystemCursor.ResizeNorthEast => "top_right_corner\0"u8,
        SystemCursor.ResizeNorthWest => "top_left_corner\0"u8,
        SystemCursor.ResizeSouth => "bottom_side\0"u8,
        SystemCursor.ResizeSouthEast => "bottom_right_corner\0"u8,
        SystemCursor.ResizeSouthWest => "bottom_left_corner\0"u8,
        SystemCursor.ResizeWest => "left_side\0"u8,
        SystemCursor.Alias or SystemCursor.Cell or SystemCursor.Copy or SystemCursor.NoDrop or SystemCursor.VerticalText
            or SystemCursor.ZoomIn or SystemCursor.ZoomOut => [],
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
