using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

// WebView2 uses the same two-argument COM handler shape for status completions and notification callbacks.
internal sealed unsafe class WebViewComHandler : IDisposable
{
    private static readonly Guid _unknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly nint _vtable = CreateVtable();
    internal nint Address { get; private set; }

    internal WebViewComHandler(Guid iid, Func<nint, nint, int> callback, Action<Exception> onError)
    {
        var instance = (Instance*)NativeMemory.Alloc((nuint)sizeof(Instance));
        instance->Vtable = _vtable;
        instance->References = 1;
        instance->Iid = iid;
        instance->State = GCHandle.ToIntPtr(GCHandle.Alloc(new State(callback, onError)));
        Address = (nint)instance;
    }

    public void Dispose()
    {
        var address = Address;
        Address = 0;
        WindowsCom.Release(address);
    }

    private static nint CreateVtable()
    {
        var table = (nint*)NativeMemory.Alloc(4, (nuint)sizeof(nint));
        table[0] = (nint)(delegate* unmanaged[Stdcall]<Instance*, Guid*, nint*, int>)&Query;
        table[1] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint>)&AddRef;
        table[2] = (nint)(delegate* unmanaged[Stdcall]<Instance*, uint>)&Release;
        table[3] = (nint)(delegate* unmanaged[Stdcall]<Instance*, nint, nint, int>)&Invoke;
        return (nint)table;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Query(Instance* self, Guid* requested, nint* output)
    {
        *output = 0;
        if (requested == null || (*requested != _unknown && *requested != self->Iid)) { return unchecked((int)0x80004002); }
        Interlocked.Increment(ref self->References);
        *output = (nint)self;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(Instance* self) => (uint)Interlocked.Increment(ref self->References);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(Instance* self)
    {
        int remaining = Interlocked.Decrement(ref self->References);
        if (remaining == 0)
        {
            GCHandle.FromIntPtr(self->State).Free();
            NativeMemory.Free(self);
        }
        return (uint)remaining;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Invoke(Instance* self, nint first, nint second)
    {
        if (GCHandle.FromIntPtr(self->State).Target is not State state) { return unchecked((int)0x80004005); }
        try { return state.Callback(first, second); }
        catch (Exception error)
        {
            state.OnError(error);
            return unchecked((int)0x80004005);
        }
    }

    private struct Instance
    {
        internal nint Vtable;
        internal nint State;
        internal Guid Iid;
        internal int References;
    }

    private sealed record State(Func<nint, nint, int> Callback, Action<Exception> OnError);
}
