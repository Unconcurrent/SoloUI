using System.Runtime.InteropServices;

namespace SoloUI.Platform.Wayland;

[StructLayout(LayoutKind.Explicit)]
internal struct WaylandArgument
{
    [FieldOffset(0)]
    internal int Signed;

    [FieldOffset(0)]
    internal uint Unsigned;

    [FieldOffset(0)]
    internal nint Pointer;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WaylandInterface
{
    internal byte* Name;
    internal int Version;
    internal int MethodCount;
    internal WaylandMessage* Methods;
    internal int EventCount;
    internal WaylandMessage* Events;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WaylandMessage
{
    internal byte* Name;
    internal byte* Signature;
    internal WaylandInterface** Types;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WaylandArray
{
    internal nuint Size;
    internal nuint Allocated;
    internal void* Data;
}
