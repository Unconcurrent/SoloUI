using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

internal static unsafe partial class WindowsCom
{
    internal const int Cancelled = unchecked((int)0x800704c7);
    internal static nint Method(nint instance, int slot) => (*(nint**)instance)[slot];

    internal static void AddReference(nint instance) =>
        _ = ((delegate* unmanaged[Stdcall]<nint, uint>)Method(instance, 1))(instance);

    internal static void Release(nint instance)
    {
        if (instance != 0)
        {
            _ = ((delegate* unmanaged[Stdcall]<nint, uint>)Method(instance, 2))(instance);
        }
    }

    internal static int Query(nint instance, Guid iid, out nint result)
    {
        nint value = 0;
        var hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Method(instance, 0))(instance, &iid, &value);
        result = value;
        return hr;
    }

    internal static Exception Error(string operation, int hr) => hr == Cancelled
        ? new OperationCanceledException("The Windows operation was cancelled.")
        : new PlatformException($"{operation} failed (HRESULT 0x{hr:X8}).");

    [LibraryImport("ole32.dll")]
    internal static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    [LibraryImport("ole32.dll")]
    internal static partial void CoTaskMemFree(nint memory);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHCreateItemFromParsingName(string path, nint context, in Guid iid, out nint item);
}
