using System.Runtime.InteropServices;
using SoloUI.Text;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static unsafe partial class MacAccessibilityNative
{
    private static readonly string[] _roles = ["AXUnknown", "AXGroup", "AXStaticText", "AXImage", "AXButton", "AXCheckBox",
        "AXRadioButton", "AXTextField", "AXComboBox", "AXList", "AXTable", "AXOutline", "AXRow", "AXRow", "AXCell", "AXRow",
        "AXSlider", "AXIncrementor", "AXProgressIndicator", "AXScrollBar", "AXTabGroup", "AXRadioButton", "AXMenu", "AXMenuItem",
        "AXGroup", "AXGroup", "AXToolbar", "AXGroup", "AXSplitter", "AXTextArea", "AXLink", "AXHelpTag", "AXGroup"];

    [UnmanagedCallersOnly]
    private static nint Property(nint self, nint command) => Query(self, (self, command), static (node, call) =>
    {
        if (_names[call.command] is "accessibilitySelectedChildren" or "accessibilitySelectedRows") { return Selected(node); }
        var description = node.Describe();
        string role = node.IsColumn ? "AXColumn" : _roles[(int)description.Role];
        return _names[call.command] switch
        {
            "accessibilityRole" => Text(role),
            "accessibilityRoleDescription" => RoleDescription(Text(role), 0),
            "accessibilitySubrole" => description.State.HasFlag(ControlDescriptionState.Password) ? Text("AXSecureTextField") : 0,
            "accessibilityLabel" or "accessibilityTitle" => Text(description.Name),
            "accessibilityIdentifier" => Text(node.Identifier),
            "accessibilityValue" => Value(description),
            "accessibilityMinValue" => description.Range is { } minimum ? NumberObject(minimum.Minimum) : 0,
            "accessibilityMaxValue" => description.Range is { } maximum ? NumberObject(maximum.Maximum) : 0,
            "accessibilityParent" => node.Parent(),
            "accessibilityWindow" or "accessibilityTopLevelUIElement" => node.Server.Surface.NativeWindow,
            "accessibilityChildren" => call.self == node.Server.Surface.View ? ViewChildren(node) : Children(node, 0, nuint.MaxValue),
            "accessibilityRows" => Children(node, 0, nuint.MaxValue, "AXRows"),
            "accessibilityColumns" => Children(node, 0, nuint.MaxValue, "AXColumns"),
            "accessibilityDisclosedRows" => Children(node, 0, nuint.MaxValue, "AXDisclosedRows"),
            "accessibilityDisclosedByRow" => node.Disclosure?.Parent is { } key ? node.Server.Node(node.Control, key).Handle : 0,
            "accessibilityCustomActions" => CustomActions(node, description),
            "accessibilityActionNames" => ActionNames(node, description),
            _ => 0,
        };
    }, (nint)0);

    private static nint Value(ControlDescription description)
    {
        if (description.State.HasFlag(ControlDescriptionState.Password)) { return 0; }
        if (description.Range is { } range) { return NumberObject(range.Value); }
        if (description.Role is ControlRole.CheckBox or ControlRole.RadioButton or ControlRole.Tab)
        {
            return NumberObject(description.State.HasFlag(ControlDescriptionState.Mixed) ? 2
                : (description.State & (ControlDescriptionState.Checked | ControlDescriptionState.Selected)) != 0 ? 1 : 0);
        }
        return DescriptionText.ValueOf(description) is { } value ? Text(value) : 0;
    }

    [UnmanagedCallersOnly]
    private static byte BooleanProperty(nint self, nint command)
    {
        if (_names[command] == "accessibilityNotifiesWhenDestroyed") { return 1; }
        return Query(self, command, static (node, selector) =>
        {
            var description = node.Describe();
            return (_names[selector] switch
            {
                "isAccessibilityElement" => description.Role != ControlRole.Decorative &&
                    description.State.HasFlag(ControlDescriptionState.Visible),
                "isAccessibilityEnabled" => node.Enabled(description),
                "isAccessibilityFocused" => description.State.HasFlag(ControlDescriptionState.Focused),
                "isAccessibilitySelected" => description.State.HasFlag(ControlDescriptionState.Selected),
                "isAccessibilityDisclosed" => node.Disclosure?.Expanded == true,
                "isAccessibilityExpanded" => description.State.HasFlag(ControlDescriptionState.Expanded),
                "isAccessibilityProtectedContent" => description.State.HasFlag(ControlDescriptionState.Password),
                _ => false,
            }) ? (byte)1 : (byte)0;
        }, (byte)0);
    }

    internal static nint Text(string value)
    {
        using var text = new MacString(value);
        return Get(Get(text.Handle, Selector("retain")), Selector("autorelease"));
    }

    private static nint NumberObject(double value) => Get(Class("NSNumber"), Selector("numberWithDouble:"), value);

    private static nint ViewChildren(MacAccessibleNode root)
    {
        var parent = new MacSuper(root.Server.Surface.View, Class("NSView"));
        nint inherited = GetSuper(ref parent, Selector("accessibilityChildren"));
        nint array = Get(Class("NSMutableArray"), Selector("array"));
        Send(array, Selector("addObject:"), root.Handle);
        if (inherited != 0) { Send(array, Selector("addObjectsFromArray:"), inherited); }
        return array;
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSendSuper")]
    private static partial nint GetSuper(ref MacSuper parent, nint selector);

    [LibraryImport("/System/Library/Frameworks/AppKit.framework/AppKit", EntryPoint = "NSAccessibilityRoleDescription")]
    private static partial nint RoleDescription(nint role, nint subrole);
}
