using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Variant = System.Runtime.InteropServices.Marshalling.ComVariant;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class WindowsAutomationCom
{
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetSelection(nint self, nint* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node =>
        {
            var records = node.Describe().Records ?? throw new NotSupportedException("The control has no indexed records.");
            long[] keys = new long[records.SelectedCount];
            int count = records.ReadSelectedKeys(keys);
            nint array = SafeArrayCreateVector(13, 0, (uint)count); // VT_UNKNOWN; the array owns each exported reference.
            if (array == 0) { Marshal.ThrowExceptionForHR(unchecked((int)0x8007000e)); }
            try
            {
                Marshal.ThrowExceptionForHR(SafeArrayAccessData(array, out nint data));
                try
                {
                    var entries = new Span<nint>((void*)data, count);
                    for (int i = 0; i < count; i++) { entries[i] = node.Server.Node(node.Control, keys[i]).Export(); }
                }
                finally { _ = SafeArrayUnaccessData(array); }
                return array;
            }
            catch { _ = SafeArrayDestroy(array); throw; }
        }, out *value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FindItem(nint self, nint startAfter, int property, Variant value, nint* found)
    {
        if (found == null) { return InvalidArgument; }
        *found = 0;
        if (property is not (0 or 30011)) { return Unsupported; }
        return Read(self, node =>
        {
            var records = node.Describe().Records ?? throw new NotSupportedException("The control has no indexed records.");
            int after = startAfter == 0 ? -1 : records.IndexOfKey(StartKey(node, startAfter));
            ObjectDisposedException.ThrowIf(startAfter != 0 && after < 0, node);
            int index;
            if (property == 0) { index = after + 1; }
            else
            {
                if (value.VarType != VarEnum.VT_BSTR || !long.TryParse(value.As<string>(), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out long key)) { return 0; }
                index = records.IndexOfKey(key);
                if (index <= after) { return 0; }
            }
            return index >= 0 && index < records.Count ? node.Server.Node(node.Control, records.GetKey(index)).Export() : 0;
        }, out *found);
    }

    private static long StartKey(WindowsAccessibleNode node, nint start)
    {
        Marshal.ThrowExceptionForHR(WindowsCom.Query(start, _interfaces[Fragment].Id, out nint fragment));
        nint array = 0;
        try
        {
            var read = (delegate* unmanaged[Stdcall]<nint, nint*, int>)WindowsCom.Method(fragment, 4);
            Marshal.ThrowExceptionForHR(read(fragment, &array));
            if (array == 0 || SafeArrayGetDim(array) != 1) { throw new ArgumentException("The start element is not a record."); }
            Marshal.ThrowExceptionForHR(SafeArrayGetVartype(array, out ushort type));
            if (type != 3) { throw new ArgumentException("The start element has an invalid runtime identifier."); }
            Marshal.ThrowExceptionForHR(SafeArrayGetLBound(array, 1, out int lower));
            Marshal.ThrowExceptionForHR(SafeArrayGetUBound(array, 1, out int upper));
            if (lower != 0 || upper != 7) { throw new ArgumentException("The start element belongs to another provider."); }
            Marshal.ThrowExceptionForHR(SafeArrayAccessData(array, out nint data));
            try
            {
                var ids = new ReadOnlySpan<int>((void*)data, 8);
                var identity = node.Identity;
                var records = node.Describe().Records;
                if (ids[0] != 3 || ids[1] != node.Id || ids[2] != identity.Attachment || ids[5] != 1 || records is null ||
                    ids[3] != node.Server.SourceId(records.SourceIdentity) || ids[4] != records.Version)
                { throw new ArgumentException("The start element belongs to another container or source."); }
                return (long)(uint)ids[6] | ((long)ids[7] << 32);
            }
            finally { _ = SafeArrayUnaccessData(array); }
        }
        finally
        {
            if (array != 0) { _ = SafeArrayDestroy(array); }
            WindowsCom.Release(fragment);
        }
    }

    [LibraryImport("oleaut32.dll")]
    private static partial uint SafeArrayGetDim(nint array);
    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayGetVartype(nint array, out ushort type);
    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayGetLBound(nint array, uint dimension, out int bound);
    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayGetUBound(nint array, uint dimension, out int bound);
}
