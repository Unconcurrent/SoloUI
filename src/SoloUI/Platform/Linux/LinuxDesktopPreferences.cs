namespace SoloUI.Platform.Linux;

// Native settings arrive through the existing portal subscription. Missing or
// malformed values retain the portable defaults without loading a toolkit or
// duplicating the desktop's configuration-file merge rules.
internal readonly record struct LinuxDesktopPreferences(int DoubleClickMilliseconds, int DragDistance, int WheelLines)
{
    internal static LinuxDesktopPreferences Default => new(400, 4, 3);

    internal static int KeyMask(string key) => key switch
    {
        "DoubleClickInterval" => 1,
        "StartDragDist" => 2,
        "WheelScrollLines" => 4,
        _ => 0,
    };

    internal LinuxDesktopPreferences Apply(string key, int value) => value < 0 ? this : key switch
    {
        "DoubleClickInterval" => this with { DoubleClickMilliseconds = value },
        "StartDragDist" => this with { DragDistance = value },
        "WheelScrollLines" => this with { WheelLines = value },
        _ => this,
    };
}
