using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

// Linux x64 and Arm64 both use a signed 64-bit off_t. These imports are kept
// separate from XKB so the shared-memory presentation backend can reuse them.
internal static partial class LinuxMemoryMapNative
{
    [LibraryImport("libc", EntryPoint = "lseek", SetLastError = true)]
    internal static partial long Seek(int descriptor, long offset, int origin);

    [LibraryImport("libc", EntryPoint = "mmap", SetLastError = true)]
    internal static partial nint Map(nint address, nuint length, int protection, int flags, int descriptor, long offset);

    [LibraryImport("libc", EntryPoint = "munmap", SetLastError = true)]
    internal static partial int Unmap(nint address, nuint length);
}
