using System.Runtime.InteropServices;

namespace SoloUI.Platform.MacOS;

internal static unsafe partial class MacGraphics
{
    private const string _graphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string _foundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    // 32-bit little-endian, premultiplied alpha first in the native component order.
    internal const uint PremultipliedBgra = 0x2002;

    [LibraryImport(_foundation, EntryPoint = "CFRelease")]
    internal static partial void Release(nint value);

    [LibraryImport(_foundation, EntryPoint = "CFRetain")]
    internal static partial nint Retain(nint value);

    [LibraryImport(_graphics, EntryPoint = "CGColorSpaceCreateDeviceRGB")]
    internal static partial nint CreateDeviceRGB();

    [LibraryImport(_graphics, EntryPoint = "CGDataProviderCreateWithCFData")]
    internal static partial nint CreateDataProvider(nint data);

    [LibraryImport(_graphics, EntryPoint = "CGColorSpaceCopyName")]
    internal static partial nint CopyColorSpaceName(nint colorSpace);
    [LibraryImport(_graphics, EntryPoint = "CGColorSpaceCopyICCData")]
    internal static partial nint CopyColorSpaceProfile(nint colorSpace);

    [LibraryImport(_graphics, EntryPoint = "CGImageCreate")]
    internal static partial nint CreateImage(nuint width, nuint height, nuint bitsPerComponent,
        nuint bitsPerPixel, nuint bytesPerRow, nint colorSpace, uint bitmapInfo, nint provider,
        double* decode, byte interpolate, int intent);
}