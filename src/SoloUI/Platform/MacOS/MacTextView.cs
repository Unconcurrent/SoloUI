using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static unsafe class MacTextView
{
    internal static nint ViewClass { get; private set; }

    internal static bool EnsureRegistered()
    {
        if (ViewClass != 0) { return true; }
        nint type = AllocateClass(Class("NSView"), "SoloUIApplicationView", 0);
        if (type == 0) { return false; }
        nint protocol = Protocol("NSTextInputClient");
        if (protocol == 0 || AddProtocol(type, protocol) == 0 || !AddInputSelectors(type) || !MacDragCallbacks.Install(type)
            || !MacAccessibilityNative.Install(type))
        {
            DisposeClass(type);
            return false;
        }
        RegisterClass(type);
        ViewClass = type;
        return true;
    }

    private static bool AddInputSelectors(nint type)
    {
        bool intel = RuntimeInformation.ProcessArchitecture == Architecture.X64;
        string boolean = intel ? "c@:" : "B@:";
        nint firstRect = intel ? (nint)(delegate* unmanaged<MacRect*, nint, nint, MacRange, MacRange*, void>)&FirstRectIntel
            : (nint)(delegate* unmanaged<nint, nint, MacRange, MacRange*, MacRect>)&FirstRectArm;
        return Add(type, "acceptsFirstResponder", (nint)(delegate* unmanaged<nint, nint, byte>)&AcceptsFocus, boolean)
            && Add(type, "hasMarkedText", (nint)(delegate* unmanaged<nint, nint, byte>)&HasMarkedText, boolean)
            && Add(type, "markedRange", (nint)(delegate* unmanaged<nint, nint, MacRange>)&MarkedRange, "{_NSRange=QQ}@:")
            && Add(type, "selectedRange", (nint)(delegate* unmanaged<nint, nint, MacRange>)&SelectedRange, "{_NSRange=QQ}@:")
            && Add(type, "insertText:replacementRange:",
                (nint)(delegate* unmanaged<nint, nint, nint, MacRange, void>)&InsertText, "v@:@{_NSRange=QQ}")
            && Add(type, "setMarkedText:selectedRange:replacementRange:",
                (nint)(delegate* unmanaged<nint, nint, nint, MacRange, MacRange, void>)&Mark, "v@:@{_NSRange=QQ}{_NSRange=QQ}")
            && Add(type, "unmarkText", (nint)(delegate* unmanaged<nint, nint, void>)&Unmark, "v@:")
            && Add(type, "validAttributesForMarkedText", (nint)(delegate* unmanaged<nint, nint, nint>)&ValidAttributes, "@@:")
            && Add(type, "attributedSubstringForProposedRange:actualRange:",
                (nint)(delegate* unmanaged<nint, nint, MacRange, MacRange*, nint>)&Substring, "@@:{_NSRange=QQ}^{_NSRange=QQ}")
            && Add(type, "firstRectForCharacterRange:actualRange:", firstRect,
                "{CGRect={CGPoint=dd}{CGSize=dd}}@:{_NSRange=QQ}^{_NSRange=QQ}")
            && Add(type, "characterIndexForPoint:",
                (nint)(delegate* unmanaged<nint, nint, MacPoint, nuint>)&CharacterIndex, "Q@:{CGPoint=dd}")
            && Add(type, "doCommandBySelector:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&DoCommand, "v@::")
            && Add(type, "cursorUpdate:",
                (nint)(delegate* unmanaged<nint, nint, nint, void>)&CursorUpdate, "v@:@")
            && Add(type, "viewDidChangeEffectiveAppearance",
                (nint)(delegate* unmanaged<nint, nint, void>)&AppearanceChanged, "v@:");
    }

    private static bool Add(nint type, string selector, nint implementation, string encoding) =>
        AddMethod(type, Selector(selector), implementation, encoding) != 0;

    [UnmanagedCallersOnly]
    private static byte AcceptsFocus(nint self, nint command) => 1;

    [UnmanagedCallersOnly]
    private static byte HasMarkedText(nint self, nint command) =>
        Query(self, 0, static (client, _) => client.MarkedRange != MacTextInput.NotFound, false) ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly]
    private static MacRange MarkedRange(nint self, nint command) =>
        Query(self, 0, static (client, _) => client.MarkedRange, MacTextInput.NotFound);

    [UnmanagedCallersOnly]
    private static MacRange SelectedRange(nint self, nint command) =>
        Query(self, 0, static (client, _) => client.SelectedRange, MacTextInput.NotFound);

    [UnmanagedCallersOnly]
    private static void InsertText(nint self, nint command, nint text, MacRange replacement) =>
        Query(self, (text, replacement), static (client, state) =>
        {
            client.Insert(state.text, state.replacement);
            return false;
        }, false);

    [UnmanagedCallersOnly]
    private static void Mark(nint self, nint command, nint text, MacRange selection, MacRange replacement) =>
        Query(self, (text, selection, replacement), static (client, state) =>
        {
            client.Mark(state.text, state.selection, state.replacement);
            return false;
        }, false);

    [UnmanagedCallersOnly]
    private static void Unmark(nint self, nint command) => Query(self, 0, static (client, _) =>
    {
        client.Unmark();
        return false;
    }, false);

    [UnmanagedCallersOnly]
    private static nint ValidAttributes(nint self, nint command) => Get(Class("NSArray"), Selector("array"));

    [UnmanagedCallersOnly]
    private static nint Substring(nint self, nint command, MacRange range, MacRange* actual)
    {
        var result = Query(self, range, static (client, requested) =>
        {
            nint value = client.AttributedSubstring(requested, out var received);
            return (value, received);
        }, ((nint)0, MacTextInput.NotFound));
        if (actual != null) { *actual = result.Item2; }
        return result.Item1;
    }

    [UnmanagedCallersOnly]
    private static void FirstRectIntel(MacRect* result, nint self, nint command, MacRange range, MacRange* actual) =>
        *result = FirstRect(self, range, actual);

    [UnmanagedCallersOnly]
    private static MacRect FirstRectArm(nint self, nint command, MacRange range, MacRange* actual) => FirstRect(self, range, actual);

    private static MacRect FirstRect(nint self, MacRange range, MacRange* actual)
    {
        var result = Query(self, range, static (client, requested) => client.FirstRect(requested),
            (default(MacRect), MacTextInput.NotFound));
        if (actual != null) { *actual = result.Item2; }
        return result.Item1;
    }

    [UnmanagedCallersOnly]
    private static nuint CharacterIndex(nint self, nint command, MacPoint point) =>
        Query(self, point, static (client, position) => client.CharacterIndex(position), MacTextInput.NotFound.Location);

    [UnmanagedCallersOnly]
    private static void DoCommand(nint self, nint command, nint selector)
    {
        // The framework already received the actual key and resolves commands via its own routing.
    }

    [UnmanagedCallersOnly]
    private static void CursorUpdate(nint self, nint command, nint nativeEvent) =>
        MacPlatform.Current?.DispatchWindowCallback(Get(self, Selector("window")), static (_, surface) => surface.RefreshCursor());

    [UnmanagedCallersOnly]
    private static void AppearanceChanged(nint self, nint command)
    {
        var callee = new MacSuper(self, Class("NSView"));
        SendSuper(ref callee, command);
        MacPlatform.Current?.Wake();
    }

    private static TResult Query<TState, TResult>(nint view, TState state, Func<MacTextInput, TState, TResult> callback,
        TResult refused) =>
        MacPlatform.Current is { } platform
            ? platform.DispatchSurfaceCallback(Get(view, Selector("window")), (state, callback),
                static (surface, call) => call.callback(surface.TextInput, call.state), refused) : refused;
}
