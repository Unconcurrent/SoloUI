using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

internal static unsafe partial class LinuxFileOpenNative
{
    [LibraryImport("libc", EntryPoint = "open", SetLastError = true)]
    internal static partial int Open(byte* path, int flags);
}
