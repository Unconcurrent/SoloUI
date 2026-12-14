using System.Runtime.InteropServices;

namespace SoloUI.Platform.MacOS;

internal static unsafe partial class MacRunLoop
{
    internal const string Library = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private static readonly nint _module = NativeLibrary.TryLoad(Library, out nint module) ? module : 0;

    internal static nint DefaultMode => ReadMode("kCFRunLoopDefaultMode");
    internal static nint CommonModes => ReadMode("kCFRunLoopCommonModes");

    private static nint ReadMode(string name) =>
        _module != 0 && NativeLibrary.TryGetExport(_module, name, out nint address) ? *(nint*)address : 0;

    [LibraryImport(Library, EntryPoint = "CFRunLoopGetMain")]
    internal static partial nint Main();

    [LibraryImport(Library, EntryPoint = "CFRunLoopWakeUp")]
    internal static partial void Wake(nint loop);
}
