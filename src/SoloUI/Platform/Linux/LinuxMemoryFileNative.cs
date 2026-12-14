using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

internal static unsafe partial class LinuxMemoryFileNative
{
    [LibraryImport("libc", EntryPoint = "memfd_create", SetLastError = true)]
    internal static partial int Create(byte* name, uint flags);

    [LibraryImport("libc", EntryPoint = "ftruncate", SetLastError = true)]
    internal static partial int Resize(int descriptor, long length);
}
