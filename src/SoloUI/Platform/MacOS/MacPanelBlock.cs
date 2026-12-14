using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static unsafe partial class MacPanelBlock
{
    private const string _system = "/usr/lib/libSystem.B.dylib";
    private static readonly nint _blockClass = LoadBlockClass();
    private static readonly Descriptor* _descriptor = CreateDescriptor();

    internal static bool IsAvailable => _blockClass != 0;

    internal static void Begin(MacPanelRequest request)
    {
        using var pool = new MacAutoreleasePool();
        GCHandle state = GCHandle.Alloc(request);
        var block = new Literal
        {
            Class = _blockClass,
            Flags = 1 << 25,
            Invoke = &Invoke,
            Descriptor = _descriptor,
            State = GCHandle.ToIntPtr(state),
        };
        try
        {
            // AppKit's escaping sheet API copies the block before this arm returns.
            Send(request.NativePanel, Selector("beginSheetModalForWindow:completionHandler:"), request.Owner.NativeWindow, (nint)(&block));
        }
        finally
        {
            request.ReleaseBlock(block.State);
        }
    }

    [UnmanagedCallersOnly]
    private static void Invoke(Literal* block, nint response)
    {
        if (GCHandle.FromIntPtr(block->State).Target is MacPanelRequest request) { request.Receive(response); }
    }

    [UnmanagedCallersOnly]
    private static void Copy(Literal* destination, Literal* source)
    {
        if (GCHandle.FromIntPtr(source->State).Target is MacPanelRequest request) { request.RetainBlock(); }
    }

    [UnmanagedCallersOnly]
    private static void Release(Literal* block)
    {
        if (GCHandle.FromIntPtr(block->State).Target is MacPanelRequest request) { request.ReleaseBlock(block->State); }
    }

    private static nint LoadBlockClass() =>
        NativeLibrary.TryLoad(_system, out nint module) && NativeLibrary.TryGetExport(module, "_NSConcreteStackBlock", out nint type)
            ? type : 0;

    private static Descriptor* CreateDescriptor()
    {
        var descriptor = (Descriptor*)NativeMemory.AllocZeroed((nuint)sizeof(Descriptor));
        descriptor->Size = (nuint)sizeof(Literal);
        descriptor->Copy = &Copy;
        descriptor->Release = &Release;
        return descriptor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Literal
    {
        public nint Class;
        public int Flags;
        public int Reserved;
        public delegate* unmanaged<Literal*, nint, void> Invoke;
        public Descriptor* Descriptor;
        public nint State;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Descriptor
    {
        public nuint Reserved;
        public nuint Size;
        public delegate* unmanaged<Literal*, Literal*, void> Copy;
        public delegate* unmanaged<Literal*, void> Release;
    }
}