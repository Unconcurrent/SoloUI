using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static unsafe partial class MacAccessibilityNative
{
    private static readonly Dictionary<nint, MacAccessibleNode> _nodes = [];
    private static readonly Dictionary<nint, string> _names = [];
    internal static nint ElementClass { get; private set; }

    internal static void Add(MacAccessibleNode node) => _nodes.Add(node.Handle, node);
    internal static void Remove(MacAccessibleNode node) => _nodes.Remove(node.Handle);

    internal static bool Install(nint view)
    {
        if (ElementClass == 0)
        {
            nint type = AllocateClass(Class("NSAccessibilityElement"), "SoloUIAccessibilityElement", 0);
            if (type == 0) { return false; }
            if (!InstallElement(type)) { DisposeClass(type); return false; }
            RegisterClass(type);
            ElementClass = type;
        }
        return InstallNavigation(view);
    }

    private static bool InstallElement(nint type)
    {
        string boolean = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? "c" : "B";
        foreach (string name in new[] { "accessibilityRole", "accessibilityRoleDescription", "accessibilitySubrole",
            "accessibilityLabel", "accessibilityTitle",
            "accessibilityValue", "accessibilityMinValue", "accessibilityMaxValue", "accessibilityParent", "accessibilityWindow",
            "accessibilityTopLevelUIElement", "accessibilityIdentifier", "accessibilitySelectedChildren", "accessibilityRows",
            "accessibilitySelectedRows", "accessibilityCustomActions" })
        { if (!Add(type, name, (nint)(delegate* unmanaged<nint, nint, nint>)&Property, "@@:")) { return false; } }
        foreach (string name in new[] { "isAccessibilityElement", "isAccessibilityEnabled", "isAccessibilityFocused",
            "isAccessibilitySelected", "isAccessibilityExpanded", "isAccessibilityProtectedContent", "accessibilityNotifiesWhenDestroyed" })
        { if (!Add(type, name, (nint)(delegate* unmanaged<nint, nint, byte>)&BooleanProperty, boolean + "@:")) { return false; } }
        foreach (string name in new[] { "accessibilityPerformPress", "accessibilityPerformPick", "accessibilityPerformShowMenu",
            "accessibilityPerformCancel", "accessibilityPerformIncrement", "accessibilityPerformDecrement",
            "soloUIReveal", "soloUIAddSelection", "soloUIRemoveSelection" })
        { if (!Add(type, name, (nint)(delegate* unmanaged<nint, nint, byte>)&Perform, boolean + "@:")) { return false; } }
        foreach (string name in new[] { "setAccessibilityFocused:", "setAccessibilitySelected:", "setAccessibilityExpanded:" })
        { if (!Add(type, name, (nint)(delegate* unmanaged<nint, nint, byte, void>)&SetBoolean, "v@:" + boolean)) { return false; } }
        nint frame = RuntimeInformation.ProcessArchitecture == Architecture.X64
            ? (nint)(delegate* unmanaged<MacRect*, nint, nint, void>)&FrameIntel
            : (nint)(delegate* unmanaged<nint, nint, MacRect>)&FrameArm;
        return Add(type, "accessibilityActionNames", (nint)(delegate* unmanaged<nint, nint, nint>)&Property, "@@:")
            && Add(type, "accessibilityFrame", frame, "{CGRect={CGPoint=dd}{CGSize=dd}}@:")
            && Add(type, "accessibilityIndex", (nint)(delegate* unmanaged<nint, nint, nint>)&RecordIndex, "q@:")
            && Add(type, "setAccessibilityValue:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&SetValue, "v@:@")
            && Add(type, "setAccessibilitySelectedChildren:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&SetSelection, "v@:@")
            && Add(type, "setAccessibilitySelectedRows:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&SetSelection, "v@:@")
            && Add(type, "isAccessibilitySelectorAllowed:", (nint)(delegate* unmanaged<nint, nint, nint, byte>)&Allowed, boolean + "@::")
            && InstallRelationships(type, boolean) && InstallText(type) && InstallNavigation(type);
    }

    private static bool InstallNavigation(nint type) =>
        Add(type, "accessibilityChildren", (nint)(delegate* unmanaged<nint, nint, nint>)&Property, "@@:")
        && Add(type, "accessibilityFocusedUIElement", (nint)(delegate* unmanaged<nint, nint, nint>)&Focused, "@@:")
        && Add(type, "accessibilityHitTest:", (nint)(delegate* unmanaged<nint, nint, MacPoint, nint>)&Hit, "@@:{CGPoint=dd}")
        && Add(type, "accessibilityArrayAttributeCount:", (nint)(delegate* unmanaged<nint, nint, nint, nuint>)&ArrayCount, "Q@:@")
        && Add(type, "accessibilityArrayAttributeValues:index:maxCount:",
            (nint)(delegate* unmanaged<nint, nint, nint, nuint, nuint, nint>)&ArrayValues, "@@:@QQ")
        && Add(type, "accessibilityIndexOfChild:", (nint)(delegate* unmanaged<nint, nint, nint, nuint>)&IndexOf, "Q@:@");

    private static bool Add(nint type, string name, nint callback, string encoding)
    {
        nint selector = Selector(name);
        _names[selector] = name;
        return AddMethod(type, selector, callback, encoding) != 0;
    }

    private static TResult Query<TState, TResult>(nint self, TState state,
        Func<MacAccessibleNode, TState, TResult> callback, TResult refused)
    {
        if (IsMainThread() == 0 || MacPlatform.Current is not { } platform) { return refused; }
        _nodes.TryGetValue(self, out var node);
        nint window = node?.Server.Surface.NativeWindow ??
            (Boolean(self, Selector("isKindOfClass:"), Class("NSView")) != 0 ? Get(self, Selector("window")) : 0);
        return platform.DispatchSurfaceCallback(window, (self, node, state, callback, refused), static (surface, call) =>
        {
            var server = call.self == surface.View ? surface.Accessibility : null;
            var target = call.node ?? (server is null ? null : server.Node(server.Host.Root.Root));
            if (target is null) { return call.refused; }
            try
            {
                if (target.IsRetired)
                { return target.TryDescribe(out _) ? call.callback(target, call.state) : call.refused; }
                var expected = MacAccessibleNode.RelationshipRevision(target.Control);
                var selection = target.Control as IControlRecordSelection;
                var before = selection?.Revision;
                if (!target.TryDescribe(out _) || before != selection?.Revision ||
                    expected != MacAccessibleNode.RelationshipRevision(target.Control))
                { return call.refused; }
                return call.callback(target, call.state);
            }
            catch (ObjectDisposedException) { return call.refused; }
            catch (KeyNotFoundException) { return call.refused; }
            catch (NotSupportedException) { return call.refused; }
            catch (ArgumentException) { return call.refused; }
            catch (FormatException) { return call.refused; }
            catch (OverflowException) { return call.refused; }
        }, refused);
    }

    [UnmanagedCallersOnly]
    private static nint Focused(nint self, nint command) => Query(self, 0,
        static (node, _) => node.IsRetired ? 0 : node.Server.Focused(), (nint)0);

    [UnmanagedCallersOnly]
    private static nint Hit(nint self, nint command, MacPoint point) => Query(self, point,
        static (node, position) => node.IsRetired ? 0 : node.Server.Hit(position), (nint)0);

    [UnmanagedCallersOnly]
    private static nint RecordIndex(nint self, nint command) =>
        Query(self, 0, static (node, _) => (nint)node.Position, (nint)(-1));

    [UnmanagedCallersOnly]
    private static MacRect FrameArm(nint self, nint command) => Query(self, 0, static (node, _) => node.Frame(node.Describe()), default);

    [UnmanagedCallersOnly]
    private static void FrameIntel(MacRect* frame, nint self, nint command) =>
        *frame = Query(self, 0, static (node, _) => node.Frame(node.Describe()), default);

    [LibraryImport("/System/Library/Frameworks/AppKit.framework/AppKit", EntryPoint = "NSAccessibilityPostNotification")]
    private static partial void PostNotification(nint element, nint notification);

    internal static void Notify(nint element, string name)
    {
        using var notification = new MacString(name);
        PostNotification(element, notification.Handle);
        TraceNotification(element, name);
    }

    [System.Diagnostics.Conditional("DEBUG")]
    private static void TraceNotification(nint element, string name)
    {
        _nodes.TryGetValue(element, out var node);
        System.Diagnostics.Trace.WriteLine($"AX post object={element} identity={node?.Identifier} notification={name}");
    }
}
