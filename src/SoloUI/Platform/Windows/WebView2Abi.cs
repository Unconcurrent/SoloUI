using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

// Slots and IDs are from Microsoft's pinned WebView2 Win32 SDK ABI.
internal static unsafe partial class WebView2Abi
{
    internal static readonly Guid EnvironmentCompleted = new("4e8a3389-c9d8-4bd2-b6b5-124fee6cc14d");
    internal static readonly Guid ControllerCompleted = new("6c4819f3-c9b7-4260-8127-c9f5bde7f68c");
    internal static readonly Guid Environment10 = new("ee0eb9df-6f12-46ce-b53f-3f47b9c928e0");
    internal static readonly Guid Controller4 = new("97d418d5-a426-4e49-a151-e1a10f327d9e");
    internal static readonly Guid FocusChanged = new("05ea24bd-6452-4926-9014-4b82b498135d");
    internal static readonly Guid MoveFocusRequested = new("69035451-6dc7-4cb8-9bce-b2bd70ad289f");
    internal static readonly Guid AcceleratorKeyPressed = new("b29c7e28-fa79-41a8-8e44-65811c76dcb2");
    internal static readonly Guid NavigationStarting = new("9adbe429-f36d-432b-9ddc-f8881fbd76e3");
    internal static readonly Guid NavigationCompleted = new("d33a35bf-1c49-4f98-93ab-006e0533fe1c");
    internal static readonly Guid SourceChanged = new("3c067f9f-5388-4772-8b48-79f7ef1ab37c");
    internal static readonly Guid HistoryChanged = new("c79a420c-efd9-4058-9295-3e8b4bcab645");
    internal static readonly Guid TitleChanged = new("f5f2b923-953e-4042-9f95-f3a118e1afd4");
    internal static readonly Guid DialogOpening = new("ef381bf9-afa8-4e37-91c4-8ac48524bdfb");
    internal static readonly Guid NewWindowRequested = new("d4c185fe-c81c-4989-97af-2d3fa7ab5651");
    internal static readonly Guid ScriptCompleted = new("49511172-cc67-4bca-9923-137112f4c4cc");
    internal static readonly Guid ProcessFailed = new("79e0aea4-990b-42be-9990-7b56900fa9c7");

    [LibraryImport("WebView2Loader.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int CreateCoreWebView2EnvironmentWithOptions(
        string? browserExecutableFolder, string userDataFolder, nint options, nint handler);

    internal static void AddRef(nint instance) =>
        _ = ((delegate* unmanaged[Stdcall]<nint, uint>)WindowsCom.Method(instance, 1))(instance);

    internal static int Call(nint instance, int slot) =>
        ((delegate* unmanaged[Stdcall]<nint, int>)WindowsCom.Method(instance, slot))(instance);

    internal static int Call(nint instance, int slot, nint argument) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, int>)WindowsCom.Method(instance, slot))(instance, argument);

    internal static int Call(nint instance, int slot, nint first, nint second) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)WindowsCom.Method(instance, slot))(instance, first, second);

    internal static int Call(nint instance, int slot, nint first, nint second, nint third) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, int>)WindowsCom.Method(instance, slot))(
            instance, first, second, third);

    internal static int ReadPointer(nint instance, int slot, out nint result)
    {
        nint native = 0;
        int status = Call(instance, slot, (nint)(&native));
        result = native;
        return status;
    }

    internal static int ReadInt(nint instance, int slot)
    {
        _ = ReadInt(instance, slot, out int result);
        return result;
    }

    internal static int ReadInt(nint instance, int slot, out int result)
    {
        int value = 0;
        int status = Call(instance, slot, (nint)(&value));
        result = value;
        return status;
    }

    internal static ulong ReadId(nint instance, int slot)
    {
        ulong result = 0;
        _ = Call(instance, slot, (nint)(&result));
        return result;
    }

    internal static string? ReadString(nint instance, int slot)
    {
        _ = ReadPointer(instance, slot, out nint native);
        try { return Marshal.PtrToStringUni(native); }
        finally { WindowsCom.CoTaskMemFree(native); }
    }

    internal static int CallText(nint instance, int slot, string value)
    {
        fixed (char* text = value) { return Call(instance, slot, (nint)text); }
    }

    internal static int AddHandler(nint instance, int slot, nint handler, out long token)
    {
        long value = 0;
        int status = Call(instance, slot, handler, (nint)(&value));
        token = value;
        return status;
    }

    internal static int RemoveHandler(nint instance, int slot, long token) =>
        ((delegate* unmanaged[Stdcall]<nint, long, int>)WindowsCom.Method(instance, slot))(instance, token);
}
