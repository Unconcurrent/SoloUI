using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static unsafe partial class MacAccessibilityNative
{
    private static readonly (string Native, string Selector)[] _actions =
    [
        ("AXPress", "accessibilityPerformPress"), ("AXPick", "accessibilityPerformPick"),
        ("AXShowMenu", "accessibilityPerformShowMenu"), ("AXCancel", "accessibilityPerformCancel"),
        ("AXIncrement", "accessibilityPerformIncrement"), ("AXDecrement", "accessibilityPerformDecrement"),
    ];

    private static nint ActionNames(MacAccessibleNode node, ControlDescription description)
    {
        nint array = Get(Class("NSMutableArray"), Selector("array"));
        foreach (var entry in _actions)
        {
            if (node.CanAct(Operation(entry.Selector, description), description))
            { Send(array, Selector("addObject:"), Text(entry.Native)); }
        }
        return array;
    }
}
