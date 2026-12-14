using System.Runtime.InteropServices;

namespace SoloUI.Platform.MacOS;

internal static unsafe class MacWindowServerBlur
{
    private const string _coreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private static readonly nint _module = NativeLibrary.TryLoad(_coreGraphics, out nint module) ? module : 0;
    private static readonly delegate* unmanaged[Cdecl]<nint> _connection =
        (delegate* unmanaged[Cdecl]<nint>)Find("CGSDefaultConnectionForThread");
    private static readonly delegate* unmanaged[Cdecl]<nint, nuint, int, int> _setRadius =
        (delegate* unmanaged[Cdecl]<nint, nuint, int, int>)Find("CGSSetWindowBackgroundBlurRadius");

    // Resolve the private WindowServer entry points at run time so AppKit can supply a fallback.
    private static nint Find(string name) =>
        _module != 0 && NativeLibrary.TryGetExport(_module, name, out nint address) ? address : 0;

    internal static bool TrySetRadius(nint windowNumber, int radius)
    {
        if (_connection == null || _setRadius == null || windowNumber <= 0) { return false; }
        nint connection = _connection();
        return connection != 0 && _setRadius(connection, (nuint)windowNumber, radius) == 0;
    }
}
