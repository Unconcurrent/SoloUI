using System.Runtime.InteropServices;

namespace SoloUI.Platform.Windows;

// The Windows 10 Acrylic accent is optional and resolved only on the Windows 10 builds that provide it.
internal static unsafe class WindowsAcrylic
{
    private static readonly delegate* unmanaged[Stdcall]<nint, Attribute*, int> _set = Resolve();

    internal static bool IsAvailable => _set != null;

    internal static bool Apply(nint window, bool enabled)
    {
        if (_set == null) { return false; }
        var policy = new AccentPolicy
        {
            State = enabled ? 4 : 0, // ACCENT_ENABLE_ACRYLICBLURBEHIND or ACCENT_DISABLED.
            Color = enabled ? 0x01000000u : 0, // A nonzero tint alpha allows acrylic. The client supplies its own tint.
        };
        var attribute = new Attribute { Name = 19, Value = &policy, Size = (nuint)sizeof(AccentPolicy) };
        return _set(window, &attribute) != 0;
    }

    private static delegate* unmanaged[Stdcall]<nint, Attribute*, int> Resolve()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134) || OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return null;
        }
        fixed (char* name = "user32.dll")
        {
            nint module = Win32.GetModuleHandle(name);
            return module != 0 && NativeLibrary.TryGetExport(module, "SetWindowCompositionAttribute", out nint address)
                ? (delegate* unmanaged[Stdcall]<nint, Attribute*, int>)address : null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        internal int State, Flags;
        internal uint Color;
        internal int Animation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Attribute
    {
        internal int Name;
        internal void* Value;
        internal nuint Size;
    }
}
