using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

// WebView2 owns an IStream reference until its last network read. No UI dispatch from Read.
internal static unsafe partial class WebResourceStream
{
    private const int _unsupported = unchecked((int)0x80030001);
    private static readonly nint _methods = Methods();

    private struct Instance
    {
        internal nint Methods;
        internal nint State;
        internal nint Marshaler;
        internal int References;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateFreeThreadedMarshaler(nint outer, out nint marshaler);

    internal static nint Create(WebResourceResponse response)
    {
        var instance = (Instance*)NativeMemory.AllocZeroed((nuint)sizeof(Instance));
        instance->Methods = _methods;
        instance->References = 1;
        instance->State = GCHandle.ToIntPtr(GCHandle.Alloc(response));
        int result = CoCreateFreeThreadedMarshaler((nint)instance, out instance->Marshaler);
        if (result < 0)
        {
            WindowsCom.Release((nint)instance);
            throw WindowsCom.Error("Create resource marshaler", result);
        }
        return (nint)instance;
    }

    private static nint Methods()
    {
        var slots = (nint*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(WebResourceStream), 14 * sizeof(nint));
        slots[0] = (nint)(delegate* unmanaged[Stdcall]<Instance*, Guid*, nint*, int>)&Query;
        slots[1] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint>)&AddRef;
        slots[2] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint>)&Release;
        slots[3] = (nint)(delegate* unmanaged[Stdcall]<Instance*, byte*, uint, uint*, int>)&Read;
        slots[4] = (nint)(delegate* unmanaged[Stdcall]<Instance*, byte*, uint, uint*, int>)&Write;
        slots[5] = (nint)(delegate* unmanaged[Stdcall]<Instance*, long, int, long*, int>)&Seek;
        slots[6] = (nint)(delegate* unmanaged[Stdcall]<Instance*, long, int>)&SetSize;
        slots[7] = (nint)(delegate* unmanaged[Stdcall]<Instance*, nint, long, nint, nint, int>)&CopyTo;
        slots[8] = (nint)(delegate* unmanaged[Stdcall]<Instance*, int, int>)&Commit;
        slots[9] = (nint)(delegate* unmanaged[Stdcall]<Instance*, int>)&Revert;
        slots[10] = slots[11] = (nint)(delegate* unmanaged[Stdcall]<Instance*, long, long, int, int>)&Region;
        slots[12] = (nint)(delegate* unmanaged[Stdcall]<Instance*, byte*, int, int>)&Stat;
        slots[13] = (nint)(delegate* unmanaged[Stdcall]<Instance*, nint*, int>)&Clone;
        return (nint)slots;
    }

    private static WebResourceResponse Response(Instance* self) =>
        GCHandle.FromIntPtr(self->State).Target as WebResourceResponse ?? throw new ObjectDisposedException(nameof(WebResourceStream));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Query(Instance* self, Guid* iid, nint* target)
    {
        *target = 0;
        if (*iid == new Guid("00000003-0000-0000-c000-000000000046") && self->Marshaler != 0)
        {
            return WindowsCom.Query(self->Marshaler, *iid, out *target);
        }
        if (*iid != new Guid("00000000-0000-0000-c000-000000000046") &&
            *iid != new Guid("0c733a30-2a1c-11ce-ade5-00aa0044773d") &&
            *iid != new Guid("0000000c-0000-0000-c000-000000000046") &&
            *iid != new Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90")) { return unchecked((int)0x80004002); }
        Interlocked.Increment(ref self->References);
        *target = (nint)self;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(Instance* self) => (uint)Interlocked.Increment(ref self->References);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(Instance* self)
    {
        int count = Interlocked.Decrement(ref self->References);
        if (count == 0)
        {
            var handle = GCHandle.FromIntPtr(self->State);
            try { Response(self).Dispose(); }
            catch (Exception error) when (error is not OutOfMemoryException) { /* COM boundary. */ }
            handle.Free();
            WindowsCom.Release(self->Marshaler);
            NativeMemory.Free(self);
        }
        return (uint)count;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Read(Instance* self, byte* destination, uint size, uint* actual)
    {
        uint copied = 0;
        if (actual != null) { *actual = 0; }
        if (size == 0) { return 0; }
        try
        {
            var response = Response(self);
            while (copied < size)
            {
                int length = (int)Math.Min(size - copied, 65536);
                int n = response.Read(new Span<byte>(destination + copied, length));
                if (n == 0) { break; }
                copied += (uint)n;
            }
            if (actual != null) { *actual = copied; }
            return copied == size ? 0 : 1;
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return unchecked((int)0x8003001e); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Seek(Instance* self, long offset, int origin, long* next)
    {
        try
        {
            long position = Response(self).Seek(offset, origin);
            if (next != null) { *next = position; }
            return 0;
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return _unsupported; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Stat(Instance* self, byte* info, int flags)
    {
        if (Response(self).Length is not long length) { return _unsupported; }
        new Span<byte>(info, sizeof(nint) == 8 ? 80 : 72).Clear();
        *(int*)(info + sizeof(nint)) = 2;
        *(long*)(info + (sizeof(nint) == 8 ? 16 : 8)) = length;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Write(Instance* self, byte* data, uint size, uint* actual) => _unsupported;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SetSize(Instance* self, long size) => _unsupported;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CopyTo(Instance* self, nint target, long size, nint read, nint written) => _unsupported;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Commit(Instance* self, int flags) => 0;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Revert(Instance* self) => _unsupported;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Region(Instance* self, long offset, long length, int type) => _unsupported;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Clone(Instance* self, nint* result) => _unsupported;
}
