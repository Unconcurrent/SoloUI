using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsMediaSession
{
    private static readonly Guid _unknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid _agile = new("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90");
    private static readonly Guid _buttonHandler = new("0557E996-7B23-5BAE-AA81-EA0D671143A4");
    private static readonly Guid _seekHandler = new("44E34F15-BDC0-50A7-ACE4-39E91FB753F1");
    private static readonly nint _eventVtable = CreateEventVtable();

    private static nint MakeHandler(WindowsMediaSession session, bool seek)
    {
        var handler = (EventHandler*)NativeMemory.AllocZeroed((nuint)sizeof(EventHandler));
        handler->Vtable = _eventVtable;
        handler->State = GCHandle.ToIntPtr(GCHandle.Alloc(session));
        handler->References = 1;
        handler->Seek = seek;
        return (nint)handler;
    }

    private static nint CreateEventVtable()
    {
        var table = (nint*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(WindowsMediaSession), 4 * IntPtr.Size);
        table[0] = (nint)(delegate* unmanaged[Stdcall]<EventHandler*, Guid*, nint*, int>)&QueryHandler;
        table[1] = (nint)(delegate* unmanaged[Stdcall]<EventHandler*, uint>)&AddHandler;
        table[2] = (nint)(delegate* unmanaged[Stdcall]<EventHandler*, uint>)&ReleaseHandler;
        table[3] = (nint)(delegate* unmanaged[Stdcall]<EventHandler*, nint, nint, int>)&InvokeHandler;
        return (nint)table;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryHandler(EventHandler* self, Guid* requested, nint* result)
    {
        if (result is null) { return unchecked((int)0x80004003); }
        *result = 0;
        if (requested is null || *requested != _unknown && *requested != _agile &&
            *requested != (self->Seek ? _seekHandler : _buttonHandler))
        {
            return unchecked((int)0x80004002);
        }
        *result = (nint)self;
        Interlocked.Increment(ref self->References);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddHandler(EventHandler* self) => (uint)Interlocked.Increment(ref self->References);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ReleaseHandler(EventHandler* self)
    {
        int references = Interlocked.Decrement(ref self->References);
        if (references == 0)
        {
            GCHandle.FromIntPtr(self->State).Free();
            NativeMemory.Free(self);
        }
        return (uint)references;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int InvokeHandler(EventHandler* self, nint sender, nint args)
    {
        if (GCHandle.FromIntPtr(self->State).Target is WindowsMediaSession media) { media.Deliver(args, self->Seek); }
        return 0;
    }

    private struct EventHandler
    {
        internal nint Vtable;
        internal nint State;
        internal int References;
        internal bool Seek;
    }
}
