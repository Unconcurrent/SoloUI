using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

// The statx layout is a fixed Linux UAPI on both supported architectures. It avoids the libc fstat ABI differences.
[SupportedOSPlatform("linux")]
internal readonly record struct LinuxPipeIdentity(ulong Inode, uint DeviceMajor, uint DeviceMinor)
{
    private const int _atEmptyPath = 0x1000;
    private const uint _typeAndInode = 0x101;

    internal static unsafe bool TryRead(int descriptor, out LinuxPipeIdentity identity)
    {
        Statx status = default;
        byte empty = 0;
        identity = default;
        if (StatxNative.Read(descriptor, &empty, _atEmptyPath, _typeAndInode, &status) != 0 ||
            (status.Mask & _typeAndInode) != _typeAndInode || (status.Mode & 0xf000) != 0x1000)
        {
            return false;
        }
        identity = new(status.Inode, status.DeviceMajor, status.DeviceMinor);
        return true;
    }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    internal struct Statx
    {
        [FieldOffset(0)] internal uint Mask;
        [FieldOffset(28)] internal ushort Mode;
        [FieldOffset(32)] internal ulong Inode;
        [FieldOffset(136)] internal uint DeviceMajor;
        [FieldOffset(140)] internal uint DeviceMinor;
    }
}

internal static unsafe partial class StatxNative
{
    [LibraryImport("libc", EntryPoint = "statx")]
    internal static partial int Read(int descriptor, byte* path, int flags, uint mask, LinuxPipeIdentity.Statx* status);
}
