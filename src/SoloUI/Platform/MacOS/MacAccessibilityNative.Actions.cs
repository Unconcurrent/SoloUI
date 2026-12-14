using System.Globalization;
using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static unsafe partial class MacAccessibilityNative
{
    private static readonly (string Name, string Selector, ControlAction Action)[] _customActions =
    [
        ("Reveal", "soloUIReveal", ControlAction.ScrollIntoView),
        ("Add to selection", "soloUIAddSelection", ControlAction.AddSelection),
        ("Remove from selection", "soloUIRemoveSelection", ControlAction.RemoveSelection),
    ];

    private static ControlAction Operation(string name, ControlDescription description)
    {
        foreach (var entry in _customActions) { if (entry.Selector == name) { return entry.Action; } }
        return name switch
        {
            "accessibilityPerformPress" => (description.Actions & ControlAction.Invoke) != 0 ? ControlAction.Invoke
                : (description.Actions & ControlAction.Toggle) != 0 ? ControlAction.Toggle : ControlAction.Select,
            "accessibilityPerformPick" => ControlAction.Select,
            "accessibilityPerformShowMenu" or "setAccessibilityExpanded:" => ControlAction.Expand,
            "accessibilityPerformCancel" => ControlAction.Collapse,
            "accessibilityPerformIncrement" => ControlAction.Increment,
            "accessibilityPerformDecrement" => ControlAction.Decrement,
            "setAccessibilityValue:" => ControlAction.SetValue,
            "setAccessibilityFocused:" => ControlAction.Focus,
            "setAccessibilitySelected:" => ControlAction.Select,
            _ => ControlAction.None,
        };
    }

    private static nint CustomActions(MacAccessibleNode node, ControlDescription description)
    {
        nint array = Get(Class("NSMutableArray"), Selector("array"));
        foreach (var entry in _customActions)
        {
            if ((description.Actions & entry.Action) == 0) { continue; }
            using var name = new MacString(entry.Name);
            nint action = Get(Get(Class("NSAccessibilityCustomAction"), Selector("alloc")),
                Selector("initWithName:target:selector:"), name.Handle, node.Handle, Selector(entry.Selector));
            if (action == 0) { continue; }
            Send(array, Selector("addObject:"), action);
            Send(action, Selector("release"));
        }
        return array;
    }

    [UnmanagedCallersOnly]
    private static byte Allowed(nint self, nint command, nint selector) => Query(self, selector, static (node, name) =>
    {
        if (!_names.TryGetValue(name, out string? method)) { return (byte)0; }
        var description = node.Describe();
        if (!SupportsProperty(method, node, description)) { return (byte)0; }
        var action = Operation(method, description);
        // AppKit must dispatch supported Boolean action methods so their false result can report refusal. Suppressing
        // the selector can instead acknowledge an external request without invoking the action method at all.
        if (method.StartsWith("accessibilityPerform", StringComparison.Ordinal) ||
            method.StartsWith("soloUI", StringComparison.Ordinal))
        { return (description.Actions & action) != 0 ? (byte)1 : (byte)0; }
        bool allowed = action == ControlAction.None || node.CanAct(action, description);
        if (method == "setAccessibilityExpanded:")
        { allowed |= node.CanAct(ControlAction.Collapse, description); }
        if (method == "setAccessibilitySelected:")
        { allowed |= node.CanAct(ControlAction.AddSelection, description) || node.CanAct(ControlAction.RemoveSelection, description); }
        return allowed ? (byte)1 : (byte)0;
    }, (byte)0);

    private static bool SupportsProperty(string method, MacAccessibleNode node, ControlDescription description) => method switch
    {
        "accessibilityRows" or "accessibilitySelectedRows" => node.IsControl &&
            description.Role is ControlRole.Table or ControlRole.Tree,
        "setAccessibilitySelectedChildren:" or "setAccessibilitySelectedRows:" =>
            SelectionTarget(node, description, method) && node.Server.Surface.CanInvokeAccessibilityAction(node.Control),
        "accessibilityIndex" => node.IsRow || node.IsColumn,
        "accessibilityRowCount" => description.Records is IControlTable or IControlOutline,
        "accessibilityColumnCount" or "accessibilityColumns" or "accessibilityCellForColumn:row:" =>
            description.Records is IControlTable,
        "accessibilityRowIndexRange" or "accessibilityColumnIndexRange" => node.IsCell,
        "accessibilityDisclosureLevel" or "accessibilityDisclosedRows" or "accessibilityDisclosedByRow" or
        "isAccessibilityDisclosed" => node.Disclosure.HasValue,
        "setAccessibilityDisclosed:" => node.CanDisclose(description),
        "accessibilityMinValue" or "accessibilityMaxValue" => description.Range.HasValue,
        "setAccessibilitySelectedTextRange:" => node.TextSubject(description) is { } text && node.CanSelectText(text),
        "accessibilityNumberOfCharacters" or "accessibilitySelectedTextRange" or "accessibilitySelectedText" or
        "accessibilityInsertionPointLineNumber" or "accessibilityVisibleCharacterRange" or "accessibilityRangeForLine:" or
        "accessibilityStringForRange:" or "accessibilityRangeForPosition:" or "accessibilityRangeForIndex:" or
        "accessibilityFrameForRange:" or "accessibilityLineForIndex:" => node.TextSubject(description).HasValue,
        "isAccessibilityExpanded" => (description.Actions & (ControlAction.Expand | ControlAction.Collapse)) != 0,
        _ => true,
    };

    [UnmanagedCallersOnly]
    private static byte Perform(nint self, nint command) => Query(self, command, static (node, selector) =>
        node.Action(Operation(_names[selector], node.Describe())) ? (byte)1 : (byte)0, (byte)0);

    [UnmanagedCallersOnly]
    private static void SetBoolean(nint self, nint command, byte value) => Query(self, (command, value), static (node, call) =>
    {
        string method = _names[call.command];
        if (method == "setAccessibilityDisclosed:") { return node.SetDisclosed(call.value != 0); }
        var description = node.Describe();
        ControlAction action = Operation(method, description);
        if (call.value == 0)
        {
            action = method switch
            {
                "setAccessibilitySelected:" => ControlAction.RemoveSelection,
                "setAccessibilityExpanded:" => ControlAction.Collapse,
                _ => ControlAction.None,
            };
        }
        else if (method == "setAccessibilitySelected:" && (description.Actions & ControlAction.AddSelection) != 0)
        { action = ControlAction.AddSelection; }
        return node.Action(action);
    }, false);

    [UnmanagedCallersOnly]
    private static void SetValue(nint self, nint command, nint value) => Query(self, value, static (node, native) =>
    {
        if (native == 0) { return false; }
        if (Boolean(native, Selector("isKindOfClass:"), Class("NSString")) != 0)
        { return node.Action(ControlAction.SetValue, MacServices.ReadString(native)); }
        if (Boolean(native, Selector("isKindOfClass:"), Class("NSNumber")) == 0) { return false; }
        double number = Number(native, Selector("doubleValue"));
        var range = node.Describe().Range;
        return double.IsFinite(number) && range is { } limits && number >= limits.Minimum && number <= limits.Maximum &&
            node.Action(ControlAction.SetValue, number.ToString(CultureInfo.InvariantCulture));
    }, false);
}
