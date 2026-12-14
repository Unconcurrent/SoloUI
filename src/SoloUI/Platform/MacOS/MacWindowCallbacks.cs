using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static unsafe class MacWindowCallbacks
{
    internal static nint WindowClass { get; private set; }

    internal static bool EnsureRegistered()
    {
        if (WindowClass != 0) { return true; }
        nint type = AllocateClass(Class("NSWindow"), "SoloUIApplicationWindow", 0);
        if (type == 0) { return false; }
        string boolean = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? "c" : "B";
        if (AddMethod(type, Selector("windowShouldClose:"),
                (nint)(delegate* unmanaged<nint, nint, nint, byte>)&ShouldClose, boolean + "@:@") == 0
            || AddMethod(type, Selector("windowDidResize:"),
                (nint)(delegate* unmanaged<nint, nint, nint, void>)&DidResize, "v@:@") == 0
            || AddMethod(type, Selector("canBecomeKeyWindow"),
                (nint)(delegate* unmanaged<nint, nint, byte>)&CanBecomeKey, boolean + "@:") == 0
            || AddMethod(type, Selector("makeFirstResponder:"),
                (nint)(delegate* unmanaged<nint, nint, nint, byte>)&MakeFirstResponder, boolean + "@:@") == 0
            || !AddFullScreenMethods(type) || !AddConfigurationSelectors(type))
        {
            DisposeClass(type);
            return false;
        }
        RegisterClass(type);
        WindowClass = type;
        return true;
    }

    // Every first-responder change passes here. It is only recorded; the dispatcher reconciles focus later.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Native callback exception boundary.")]
    [UnmanagedCallersOnly]
    private static byte MakeFirstResponder(nint self, nint command, nint responder)
    {
        var callee = new MacSuper(self, Class("NSWindow"));
        byte accepted = SendSuperBoolean(ref callee, command, responder);
        try { MacPlatform.Current?.ResponderChanged(self, Get(self, Selector("keyViewSelectionDirection"))); }
        catch (Exception failure) { MacPlatform.Current?.RecordCallbackFailure(failure); }
        return accepted;
    }

    [UnmanagedCallersOnly]
    private static byte CanBecomeKey(nint self, nint command) =>
        MacPlatform.Current?.Find(self) is { CanBecomeKey: true } ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly]
    private static byte ShouldClose(nint self, nint command, nint sender)
    {
        MacPlatform.Current?.Find(self)?.RequestClose();
        return 0;
    }

    [UnmanagedCallersOnly]
    private static void DidResize(nint self, nint command, nint notification) =>
        MacPlatform.Current?.DispatchWindowCallback(self, static (platform, surface) =>
        {
            surface.ResizeCallback(platform);
            platform.Wake();
        });

    private static bool AddConfigurationSelectors(nint type)
    {
        nint callback = (nint)(delegate* unmanaged<nint, nint, nint, void>)&DidResize;
        nint activation = (nint)(delegate* unmanaged<nint, nint, nint, void>)&KeyWindowChanged;
        nint miniaturized = (nint)(delegate* unmanaged<nint, nint, nint, void>)&MiniaturizationChanged;
        return AddMethod(type, Selector("windowDidMove:"), callback, "v@:@") != 0
            && AddMethod(type, Selector("windowDidChangeBackingProperties:"), callback, "v@:@") != 0
            && AddMethod(type, Selector("windowDidChangeScreen:"), callback, "v@:@") != 0
            && AddMethod(type, Selector("windowDidBecomeKey:"), activation, "v@:@") != 0
            && AddMethod(type, Selector("windowDidResignKey:"), activation, "v@:@") != 0
            && AddMethod(type, Selector("windowDidMiniaturize:"), miniaturized, "v@:@") != 0
            && AddMethod(type, Selector("windowDidDeminiaturize:"), miniaturized, "v@:@") != 0;
    }

    [UnmanagedCallersOnly]
    private static void MiniaturizationChanged(nint self, nint command, nint notification) =>
        MacPlatform.Current?.DispatchWindowCallback(self, static (platform, surface) =>
        {
            surface.ResizeCallback(platform);
            if (surface is MacWindow window) { platform.WindowCycleChanged(window); }
            platform.Wake();
        });

    [UnmanagedCallersOnly]
    private static void KeyWindowChanged(nint self, nint command, nint notification) =>
        MacPlatform.Current?.DispatchWindowCallback(self, static (platform, _) => platform.Wake());

    private static bool AddFullScreenMethods(nint type)
    {
        nint callback = (nint)(delegate* unmanaged<nint, nint, nint, void>)&DidToggleFullScreen;
        nint failed = (nint)(delegate* unmanaged<nint, nint, nint, void>)&FullScreenRefused;
        return AddMethod(type, Selector("windowDidEnterFullScreen:"), callback, "v@:@") != 0
            && AddMethod(type, Selector("windowDidExitFullScreen:"), callback, "v@:@") != 0
            && AddMethod(type, Selector("windowDidFailToEnterFullScreen:"), failed, "v@:@") != 0
            && AddMethod(type, Selector("windowDidFailToExitFullScreen:"), failed, "v@:@") != 0;
    }

    [UnmanagedCallersOnly]
    private static void DidToggleFullScreen(nint self, nint command, nint notification) =>
        MacPlatform.Current?.DispatchWindowCallback(self, static (platform, surface) =>
        {
            if (surface is MacWindow window) { window.FinishFullScreenTransition(); }
            platform.Wake();
        });

    [UnmanagedCallersOnly]
    private static void FullScreenRefused(nint self, nint command, nint window) =>
        MacPlatform.Current?.DispatchWindowCallback(self, static (platform, surface) =>
        {
            if (surface is MacWindow topLevel) { topLevel.CancelFullScreenTransition(); }
            platform.Wake();
        });
}
