using System.Runtime.InteropServices;

namespace SoloUI.Platform.Linux;

internal static unsafe partial class LinuxPipeNative
{
    [LibraryImport("libc", EntryPoint = "pipe2", SetLastError = true)]
    internal static partial int Create(int* descriptors, int flags);

    [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    internal static partial int Control(int descriptor, int command, int argument);
}
