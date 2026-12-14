using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class WindowsAutomationCom
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct AutomationRect(double Left, double Top, double Width, double Height);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Navigate(nint self, int direction, nint* value)
    {
        if (value == null || direction is < 0 or > 4) { return InvalidArgument; }
        return Read(self, node => node.Navigate(direction)?.Export(Fragment) ?? 0, out *value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RuntimeId(nint self, nint* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node =>
        {
            // Runtime identity belongs to the COM provider lifetime, including UiaDisconnectProvider cleanup.
            if (node.IsRoot) { return 0; }
            var identity = node.Identity;
            long key = node.Key ?? 0;
            int[] ids = [3, node.Id, identity.Attachment, identity.Source, identity.Version, node.Key.HasValue ? 1 : 0,
                unchecked((int)key), unchecked((int)(key >> 32))];
            return IntegerArray(ids);
        }, out *value, identity: true);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Bounds(nint self, AutomationRect* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node =>
        {
            var bounds = node.ScreenBounds();
            return new AutomationRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }, out *value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EmbeddedRoots(nint self, nint* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node => { _ = node.Describe(); return (nint)0; }, out *value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FragmentRoot(nint self, nint* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node => node.Server.Node(node.Server.Host.Root.Root).Export(Root, identity: true),
            out *value, identity: true);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FromPoint(nint self, double x, double y, nint* value)
    {
        if (value == null || !double.IsFinite(x) || !double.IsFinite(y)) { return InvalidArgument; }
        return Read(self, node =>
        {
            _ = node.Describe();
            if (!node.IsRoot) { return (nint)0; }
            var origin = node.Server.Surface.ScreenPoint(PointF.Empty);
            float scale = node.Server.Surface.Scale;
            var point = new PointF((float)((x - origin.X) / scale), (float)((y - origin.Y) / scale));
            var hit = node.Control.Surface?.Router.HitTestWithin(node.Control, point);
            if (hit is null) { return 0; }
            long? key = hit.Describe().Records?.HitTest(point);
            return node.Server.Node(hit, key).Export(Fragment);
        }, out *value);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetFocus(nint self, nint* value)
    {
        if (value == null) { return InvalidArgument; }
        return Read(self, node =>
        {
            _ = node.Describe();
            if (!node.IsRoot || node.Control.Surface?.FocusedControl is not { HasKeyboardFocus: true } focused) { return (nint)0; }
            return node.Server.Node(focused, focused.Describe().Records?.FocusedKey).Export(Fragment);
        }, out *value);
    }

    private static nint IntegerArray(ReadOnlySpan<int> values) => NativeArray(3, values);

    private static nint NativeArray<T>(ushort type, ReadOnlySpan<T> values) where T : unmanaged
    {
        nint array = SafeArrayCreateVector(type, 0, (uint)values.Length);
        if (array == 0) { Marshal.ThrowExceptionForHR(unchecked((int)0x8007000e)); }
        int result = SafeArrayAccessData(array, out nint data);
        if (result < 0) { _ = SafeArrayDestroy(array); Marshal.ThrowExceptionForHR(result); }
        values.CopyTo(new Span<T>((void*)data, values.Length));
        _ = SafeArrayUnaccessData(array);
        return array;
    }

    [LibraryImport("oleaut32.dll")]
    private static partial nint SafeArrayCreateVector(ushort type, int lowerBound, uint count);
    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayAccessData(nint array, out nint data);
    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayUnaccessData(nint array);
    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayDestroy(nint array);
}
