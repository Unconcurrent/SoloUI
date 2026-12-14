using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class WindowsTaskbar
{
    private static readonly Guid _storeInterface = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static readonly Guid _appProperties = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    internal static void SetIdentity(nint window, WindowLaunchIdentity identity)
    {
        if (SHGetPropertyStoreForWindow(window, in _storeInterface, out var store) < 0) { return; }
        try
        {
            // Set the launch metadata first so the taskbar never observes the ID without its target.
            if (!Set(store, 2, $"\"{identity.Launcher}\"") ||
                !Set(store, 3, $"{identity.Launcher},0") ||
                !Set(store, 4, $"@{identity.Launcher},-{identity.NameResource}") ||
                !Set(store, 5, identity.AppId))
            {
                return;
            }

            _ = ((delegate* unmanaged[Stdcall]<nint, int>)WindowsCom.Method(store, 7))(store);
        }
        finally { WindowsCom.Release(store); }
    }

    private static bool Set(nint store, uint id, string text)
    {
        PropertyKey key = new() { Format = _appProperties, Id = id };
        fixed (char* value = text)
        {
            // IPropertyStore copies the string while SetValue is executing.
            PropertyValue property = new() { Type = 31, String = value }; // VT_LPWSTR
            return ((delegate* unmanaged[Stdcall]<nint, PropertyKey*, PropertyValue*, int>)WindowsCom.Method(store, 6))
                (store, &key, &property) >= 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        internal Guid Format;
        internal uint Id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropertyValue
    {
        [FieldOffset(0)] internal ushort Type;
        [FieldOffset(8)] internal char* String;
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHGetPropertyStoreForWindow(nint window, in Guid iid, out nint propertyStore);
}
