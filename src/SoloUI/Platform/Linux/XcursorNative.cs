using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XcursorImage
{
    internal uint Version;
    internal uint Size;
    internal uint Width;
    internal uint Height;
    internal uint HotSpotX;
    internal uint HotSpotY;
    internal uint Delay;
    internal uint* Pixels;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XcursorImages
{
    internal int Count;
    internal XcursorImage** Images;
    internal nint Name;
}

internal static unsafe partial class XcursorNative
{
    // These are the file/image APIs: no X11 Display or connection is created.
    [LibraryImport("libXcursor.so.1", EntryPoint = "XcursorLibraryLoadImages")]
    internal static partial nint LoadImages(byte* name, byte* theme, int size);

    [LibraryImport("libXcursor.so.1", EntryPoint = "XcursorImagesDestroy")]
    internal static partial void DestroyImages(nint images);
}
