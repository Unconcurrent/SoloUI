using System.Runtime.InteropServices;
using static SoloUI.Platform.MacOS.MacObjectiveC;

namespace SoloUI.Platform.MacOS;

internal static unsafe class MacNotificationBlocks
{
    private static readonly nint _blockClass = LoadBlockClass();
    private static readonly Descriptor* _descriptor = CreateDescriptor();
    internal static bool IsAvailable => _blockClass != 0;

    internal static ValueTask<bool> ReadPermission(nint center)
    {
        var state = new Completion();
        var block = MakeBlock(state, (nint)(delegate* unmanaged<Literal*, nint, void>)&Settings);
        try
        {
            Send(center, Selector("getNotificationSettingsWithCompletionHandler:"), (nint)(&block));
            return new(state.Task.Task);
        }
        finally { state.Release(block.State); }
    }

    internal static ValueTask<bool> Authorize(nint center)
    {
        var state = new Completion();
        var block = MakeBlock(state, (nint)(delegate* unmanaged<Literal*, byte, nint, void>)&Authorized);
        try
        {
            Send(center, Selector("requestAuthorizationWithOptions:completionHandler:"), (nint)6, (nint)(&block));
            return new(state.Task.Task);
        }
        finally { state.Release(block.State); }
    }

    internal static ValueTask<bool> Submit(nint center, nint notice)
    {
        var state = new Completion();
        var block = MakeBlock(state, (nint)(delegate* unmanaged<Literal*, nint, void>)&Submitted);
        try
        {
            Send(center, Selector("addNotificationRequest:withCompletionHandler:"), notice, (nint)(&block));
            return new(state.Task.Task);
        }
        finally { state.Release(block.State); }
    }

    private static Literal MakeBlock(Completion state, nint invoke) => new()
    {
        Class = _blockClass,
        Flags = 1 << 25,
        Invoke = invoke,
        Descriptor = _descriptor,
        State = GCHandle.ToIntPtr(GCHandle.Alloc(state)),
    };

    [UnmanagedCallersOnly]
    private static void Settings(Literal* block, nint settings) =>
        State(block)?.Task.TrySetResult(settings != 0 && Get(settings, Selector("authorizationStatus")) != 1);

    [UnmanagedCallersOnly]
    private static void Authorized(Literal* block, byte allowed, nint error) =>
        State(block)?.Task.TrySetResult(allowed != 0 && error == 0);

    [UnmanagedCallersOnly]
    private static void Submitted(Literal* block, nint error) => State(block)?.Task.TrySetResult(error == 0);

    [UnmanagedCallersOnly]
    private static void Copy(Literal* destination, Literal* source) => State(source)?.Retain();

    [UnmanagedCallersOnly]
    private static void Release(Literal* block) => State(block)?.Release(block->State);

    private static Completion? State(Literal* block) => GCHandle.FromIntPtr(block->State).Target as Completion;

    private static nint LoadBlockClass() =>
        NativeLibrary.TryLoad("/usr/lib/libSystem.B.dylib", out nint module)
        && NativeLibrary.TryGetExport(module, "_NSConcreteStackBlock", out nint type) ? type : 0;

    private static Descriptor* CreateDescriptor()
    {
        var descriptor = (Descriptor*)NativeMemory.AllocZeroed((nuint)sizeof(Descriptor));
        descriptor->Size = (nuint)sizeof(Literal);
        descriptor->Copy = &Copy;
        descriptor->Release = &Release;
        return descriptor;
    }

    private sealed class Completion
    {
        private int _references = 1;
        internal TaskCompletionSource<bool> Task { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal void Retain() => Interlocked.Increment(ref _references);
        internal void Release(nint handle)
        {
            if (Interlocked.Decrement(ref _references) != 0) { return; }
            Task.TrySetResult(false);
            GCHandle.FromIntPtr(handle).Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Literal
    {
        internal nint Class;
        internal int Flags, Reserved;
        internal nint Invoke;
        internal Descriptor* Descriptor;
        internal nint State;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Descriptor
    {
        internal nuint Reserved, Size;
        internal delegate* unmanaged<Literal*, Literal*, void> Copy;
        internal delegate* unmanaged<Literal*, void> Release;
    }
}
