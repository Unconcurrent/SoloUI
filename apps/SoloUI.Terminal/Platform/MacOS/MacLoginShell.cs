using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Terminal.Platform.MacOS;

[SupportedOSPlatform("macos")]
internal static partial class MacLoginShell
{
    private const string _system = "/usr/lib/libSystem.B.dylib";
    private const int _passwordBufferSize = 71;
    private const int _range = 34;

    internal static unsafe string? Read()
    {
        long recommendation = Sysconf(_passwordBufferSize);
        int size = recommendation is > 0 and <= int.MaxValue ? (int)recommendation : 4096;
        uint user = GetUid();
        while (true)
        {
            var storage = new byte[size];
            fixed (byte* buffer = storage)
            {
                int error = GetPasswordEntry(user, out var entry, buffer, (nuint)size, out var result);
                if (error == 0) { return result == 0 ? null : Marshal.PtrToStringUTF8(entry.Shell); }
                if (error != _range || size > Array.MaxLength / 2) { return null; }
            }
            size *= 2;
        }
    }

    [LibraryImport(_system, EntryPoint = "getuid")]
    private static partial uint GetUid();

    [LibraryImport(_system, EntryPoint = "sysconf")]
    private static partial long Sysconf(int name);

    [LibraryImport(_system, EntryPoint = "getpwuid_r")]
    private static unsafe partial int GetPasswordEntry(uint user, out PasswordEntry entry, byte* buffer,
        nuint size, out nint result);

    [StructLayout(LayoutKind.Sequential)]
    private struct PasswordEntry
    {
        internal nint Name;
        internal nint Password;
        internal uint UserId;
        internal uint GroupId;
        internal long PasswordChange;
        internal nint Class;
        internal nint GeCos;
        internal nint Directory;
        internal nint Shell;
        internal long Expiration;
    }
}
