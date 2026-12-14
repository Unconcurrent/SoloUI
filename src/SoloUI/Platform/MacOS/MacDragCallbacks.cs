using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static unsafe class MacDragCallbacks
{
    internal static bool Install(nint type)
    {
        nint source = Protocol("NSDraggingSource");
        nint target = Protocol("NSDraggingDestination");
        string boolean = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? "c@:@" : "B@:@";
        return source != 0 && target != 0 && AddProtocol(type, source) != 0 && AddProtocol(type, target) != 0
            && Add(type, "draggingEntered:", (nint)(delegate* unmanaged<nint, nint, nint, nuint>)&Enter, "Q@:@")
            && Add(type, "draggingUpdated:", (nint)(delegate* unmanaged<nint, nint, nint, nuint>)&Update, "Q@:@")
            && Add(type, "draggingExited:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&Exit, "v@:@")
            && Add(type, "prepareForDragOperation:", (nint)(delegate* unmanaged<nint, nint, nint, byte>)&Prepare, boolean)
            && Add(type, "performDragOperation:", (nint)(delegate* unmanaged<nint, nint, nint, byte>)&Drop, boolean)
            && Add(type, "draggingSession:sourceOperationMaskForDraggingContext:",
                (nint)(delegate* unmanaged<nint, nint, nint, nint, nuint>)&Operations, "Q@:@q")
            && Add(type, "draggingSession:endedAtPoint:operation:",
                (nint)(delegate* unmanaged<nint, nint, nint, MacPoint, nuint, void>)&Finish, "v@:@{CGPoint=dd}Q");
    }

    private static bool Add(nint type, string selector, nint implementation, string encoding) =>
        AddMethod(type, Selector(selector), implementation, encoding) != 0;

    [UnmanagedCallersOnly]
    private static nuint Enter(nint self, nint command, nint info) =>
        Dispatch(self, info, static (surface, sender) => surface.DragTarget.Enter(sender), (nuint)0);

    [UnmanagedCallersOnly]
    private static nuint Update(nint self, nint command, nint info) =>
        Dispatch(self, info, static (surface, sender) => surface.DragTarget.Update(sender), (nuint)0);

    [UnmanagedCallersOnly]
    private static void Exit(nint self, nint command, nint info) => Dispatch(self, info, static (surface, sender) =>
    {
        surface.DragTarget.Exit(sender);
        return false;
    }, false);

    [UnmanagedCallersOnly]
    private static byte Prepare(nint self, nint command, nint info) =>
        Dispatch(self, 0, static (surface, _) => surface.DragTarget.CanPerform, false) ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly]
    private static byte Drop(nint self, nint command, nint info)
    {
        var platform = MacPlatform.Current;
        nint window = Get(self, Selector("window"));
        if (platform?.Find(window) is not { } surface) { return 0; }
        int disposition = platform.DispatchSurfaceCallback(window, info,
            static (target, sender) => target.DragTarget.Drop(sender) ? 1 : 0, -1);
        return disposition > 0 || (disposition < 0 && surface.DragTarget.AcknowledgedDrop) ? (byte)1 : (byte)0;
    }

    [UnmanagedCallersOnly]
    private static nuint Operations(nint self, nint command, nint session, nint context) =>
        Dispatch(self, context, static (surface, type) => surface.DragSource?.Operations(type) ?? 0, (nuint)0);

    [UnmanagedCallersOnly]
    private static void Finish(nint self, nint command, nint session, MacPoint point, nuint operation) =>
        Dispatch(self, (session, operation), static (surface, result) =>
        {
            surface.DragSource?.Finish(result.session, result.operation);
            return false;
        }, false);

    private static TResult Dispatch<T, TResult>(nint self, T value, Func<MacSurface, T, TResult> callback, TResult refused) =>
        MacPlatform.Current is { } platform
            ? platform.DispatchSurfaceCallback(Get(self, Selector("window")), value, callback, refused) : refused;
}