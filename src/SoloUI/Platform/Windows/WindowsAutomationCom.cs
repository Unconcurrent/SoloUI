using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class WindowsAutomationCom
{
    internal const int Simple = 0, Fragment = 1, Root = 2, Invoke = 3, Value = 4, Toggle = 5;
    internal const int Selection = 6, SelectionItem = 7, Virtual = 8, Container = 9, Range = 10, Expand = 11;
    private const int _interfaceCount = 12;
    internal const int Unavailable = unchecked((int)0x80040201), Unsupported = unchecked((int)0x80040204);
    internal const int InvalidArgument = unchecked((int)0x80070057), NoInterface = unchecked((int)0x80004002);
    internal const int Refused = unchecked((int)0x80040200);
    private static readonly Guid _unknown = new("00000000-0000-0000-c000-000000000046");
    private static readonly Interface[] _interfaces = CreateInterfaces();

    [StructLayout(LayoutKind.Sequential)]
    internal struct Header
    {
        internal int References;
        internal nint Managed;
    }

    private readonly record struct Interface(Guid Id, nint Table);
    internal static nint Entry(Header* header, int kind) => (nint)(header + 1) + (kind * 2 * sizeof(nint));
    internal static Header* Owner(nint self) => (Header*)((nint*)self)[1];
    internal static WindowsAccessibleNode Node(nint self) => GCHandle.FromIntPtr(Owner(self)->Managed).Target as WindowsAccessibleNode
        ?? throw new InvalidOperationException("The native provider has retired.");

    internal static Header* Create(WindowsAccessibleNode node)
    {
        var header = (Header*)NativeMemory.AllocZeroed((nuint)(sizeof(Header) + (_interfaceCount * 2 * sizeof(nint))));
        GCHandle handle = default;
        bool created = false;
        try { handle = GCHandle.Alloc(node); created = true; }
        finally { if (!created) { NativeMemory.Free(header); } }
        header->References = 1;
        header->Managed = GCHandle.ToIntPtr(handle);
        for (int i = 0; i < _interfaceCount; i++)
        {
            var entry = (nint*)Entry(header, i);
            entry[0] = _interfaces[i].Table;
            entry[1] = (nint)header;
        }
        return header;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Query(nint self, Guid* iid, nint* result)
    {
        if (result == null || iid == null) { return InvalidArgument; }
        *result = 0;
        var owner = Owner(self);
        for (int i = 0; i < _interfaceCount; i++)
        {
            if (*iid != _interfaces[i].Id && !(i == Simple && *iid == _unknown)) { continue; }
            if (i == Root && !Node(self).IsRoot) { return NoInterface; }
            *result = Entry(owner, i);
            Retain(*result);
            return 0;
        }
        return NoInterface;
    }

    internal static void Retain(nint self)
    {
        var node = Node(self);
        lock (node.Server.Gate) { Owner(self)->References++; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddReference(nint self)
    {
        var node = Node(self);
        lock (node.Server.Gate) { return (uint)++Owner(self)->References; }
    }

    internal static uint Drop(nint self)
    {
        var node = Node(self);
        var owner = Owner(self);
        lock (node.Server.Gate)
        {
            if (--owner->References != 0) { return (uint)owner->References; }
            node.NativeReleased();
        }
        GCHandle.FromIntPtr(owner->Managed).Free();
        NativeMemory.Free(owner);
        node.Server.Release(node);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ReleaseReference(nint self) => Drop(self);

    internal static int Read<T>(nint self, Func<WindowsAccessibleNode, T> read, out T value, bool identity = false) where T : struct
    {
        var node = Node(self);
        T snapshot = default;
        int result = unchecked((int)0x80004005);
        node.Server.Host.Application.Boundary.Run(new PostedWork(() =>
        {
            try
            {
                node.Server.Host.Application.ThrowIfNotOwningThread();
                snapshot = identity ? read(node) : node.Server.Read(() => read(node));
                result = 0;
            }
            catch (NotSupportedException) { result = Unsupported; }
            catch (ObjectDisposedException) { result = Unavailable; }
            catch (OperationCanceledException) { result = Unavailable; }
            catch (KeyNotFoundException) { result = Unavailable; }
            catch (ArgumentException) { result = InvalidArgument; }
            catch (FormatException) { result = InvalidArgument; }
            catch (OverflowException) { result = InvalidArgument; }
            catch (UnauthorizedAccessException error) { result = error.HResult; }
            catch (COMException error) { result = error.HResult; }
        }));
        value = snapshot;
        return result;
    }

    private static nint Table(params ReadOnlySpan<nint> methods)
    {
        var table = (nint*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(WindowsAutomationCom), (methods.Length + 3) * sizeof(nint));
        table[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&Query;
        table[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&AddReference;
        table[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&ReleaseReference;
        methods.CopyTo(new Span<nint>(table + 3, methods.Length));
        return (nint)table;
    }

}

internal sealed unsafe partial class WindowsAccessibleNode
{
    private WindowsAutomationCom.Header* _native;

    internal nint Export(int kind = WindowsAutomationCom.Simple, bool identity = false)
    {
        lock (Server.Gate)
        {
            if (_native != null)
            {
                nint entry = WindowsAutomationCom.Entry(_native, kind);
                WindowsAutomationCom.Retain(entry);
                return entry;
            }
            if (!identity || !Server.Retired && !Control.IsDisposingOrDisposed) { RememberDescription(Describe()); }
            Server.Retain(this);
            bool created = false;
            try
            {
                _native = WindowsAutomationCom.Create(this);
                created = true;
                return WindowsAutomationCom.Entry(_native, kind);
            }
            finally { if (!created) { Server.Release(this); } }
        }
    }

    internal void NativeReleased() => _native = null;

    internal bool HasNativeReference
    {
        get { lock (Server.Gate) { return _native != null; } }
    }

    internal nint ExistingReference()
    {
        lock (Server.Gate)
        {
            if (_native == null) { return 0; }
            nint result = WindowsAutomationCom.Entry(_native, WindowsAutomationCom.Simple);
            WindowsAutomationCom.Retain(result);
            return result;
        }
    }
}
