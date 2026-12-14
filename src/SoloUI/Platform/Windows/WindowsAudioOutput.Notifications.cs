using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SoloUI.Audio;

namespace SoloUI.Platform.Windows;

internal sealed unsafe partial class WindowsAudioOutput
{
    private const int _renderFlow = 0;
    private const int _multimediaRole = 1;
    private static readonly Guid _unknownEndpointInterface = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid _notificationInterface = new("7991EEC9-7E89-4D85-8390-6C703CEC60C0");
    private static readonly nint _notificationVtable = CreateNotificationVtable();

    private void RegisterNotifications()
    {
        var sink = (EndpointNotification*)NativeMemory.AllocZeroed((nuint)sizeof(EndpointNotification));
        sink->Vtable = _notificationVtable;
        sink->References = 1;
        sink->Event = CreateEvent(0, 0, 0, 0);
        if (sink->Event == 0)
        {
            NativeMemory.Free(sink);
            throw new AudioUnavailableException("Cannot create the WASAPI buffer event.");
        }

        int result = ((delegate* unmanaged[Stdcall]<nint, EndpointNotification*, int>)WindowsCom.Method(_enumerator, 6))
            (_enumerator, sink);
        if (result < 0)
        {
            WindowsCom.Release((nint)sink);
            Check(result, "Watch the default Windows audio endpoint");
        }
        _notification = (nint)sink;
    }

    private void CloseEndpointWatcher()
    {
        var sink = (EndpointNotification*)_notification;
        _notification = 0;
        if (sink is not null)
        {
            Interlocked.Exchange(ref sink->Retired, 1);
            _ = ((delegate* unmanaged[Stdcall]<nint, EndpointNotification*, int>)WindowsCom.Method(_enumerator, 7))
                (_enumerator, sink);
        }
        WindowsCom.Release(_enumerator);
        _enumerator = 0;
        WindowsCom.Release((nint)sink);
    }

    private static nint NotificationEvent(nint notification) =>
        notification == 0 ? 0 : ((EndpointNotification*)notification)->Event;

    private bool TakeEndpointChange() => _notification != 0 &&
        Interlocked.Exchange(ref ((EndpointNotification*)_notification)->Changed, 0) != 0;

    private static nint CreateNotificationVtable()
    {
        var table = (nint*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(WindowsAudioOutput), 8 * IntPtr.Size);
        table[0] = (nint)(delegate* unmanaged[Stdcall]<EndpointNotification*, Guid*, nint*, int>)&QueryNotification;
        table[1] = (nint)(delegate* unmanaged[Stdcall]<EndpointNotification*, uint>)&AddNotification;
        table[2] = (nint)(delegate* unmanaged[Stdcall]<EndpointNotification*, uint>)&ReleaseNotification;
        table[3] = (nint)(delegate* unmanaged[Stdcall]<EndpointNotification*, char*, uint, int>)&IgnoreState;
        table[4] = (nint)(delegate* unmanaged[Stdcall]<EndpointNotification*, char*, int>)&IgnoreDevice;
        table[5] = table[4];
        table[6] = (nint)(delegate* unmanaged[Stdcall]<EndpointNotification*, int, int, char*, int>)&DefaultChanged;
        table[7] = (nint)(delegate* unmanaged[Stdcall]<EndpointNotification*, char*, EndpointPropertyKey, int>)&IgnoreProperty;
        return (nint)table;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryNotification(EndpointNotification* self, Guid* requested, nint* result)
    {
        if (result is null) { return unchecked((int)0x80004003); }
        *result = 0;
        if (requested is null || *requested != _unknownEndpointInterface && *requested != _notificationInterface)
        {
            return unchecked((int)0x80004002);
        }
        *result = (nint)self;
        Interlocked.Increment(ref self->References);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddNotification(EndpointNotification* self) => (uint)Interlocked.Increment(ref self->References);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ReleaseNotification(EndpointNotification* self)
    {
        int references = Interlocked.Decrement(ref self->References);
        if (references == 0)
        {
            _ = CloseHandle(self->Event);
            NativeMemory.Free(self);
        }
        return (uint)references;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DefaultChanged(EndpointNotification* self, int flow, int role, char* id)
    {
        if (flow == _renderFlow && role == _multimediaRole && Volatile.Read(ref self->Retired) == 0)
        {
            Interlocked.Exchange(ref self->Changed, 1);
            _ = SetEvent(self->Event);
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int IgnoreState(EndpointNotification* self, char* id, uint state) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int IgnoreDevice(EndpointNotification* self, char* id) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int IgnoreProperty(EndpointNotification* self, char* id, EndpointPropertyKey key) => 0;

    [LibraryImport("kernel32.dll")]
    private static partial int SetEvent(nint handle);

    private struct EndpointNotification
    {
        internal nint Vtable;
        internal nint Event;
        internal int References;
        internal int Changed;
        internal int Retired;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EndpointPropertyKey
    {
        internal Guid Format;
        internal uint Id;
    }
}
