using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using SoloUI.Platform.Linux;

namespace SoloUI.Platform.Wayland;

[SupportedOSPlatform("linux")]
internal static unsafe class WaylandKeymap
{
    // Takes ownership of the wl_keyboard.keymap FD on every path, including
    // unsupported formats. A completed XKB owner retains no mapping or FD.
    internal static Result<XkbKeyboard, Exception> Compile(uint format, int descriptor, uint length, string locale)
    {
        using var ownedDescriptor = new SafeFileHandle(descriptor, ownsHandle: true);
        if (format != 1)
        {
            return new(new NotSupportedException("The compositor keyboard map is not in XKB text-v1 format."));
        }

        if (descriptor < 0 || length < 2 || length > int.MaxValue)
        {
            return new(new InvalidDataException("The compositor keyboard map has an invalid descriptor or length."));
        }

        long fileLength = LinuxMemoryMapNative.Seek(descriptor, 0, 2);
        if (fileLength < 0)
        {
            return new(new Win32Exception(Marshal.GetLastPInvokeError()));
        }

        if (fileLength < length)
        {
            return new(new InvalidDataException("The compositor keyboard map is shorter than its advertised length."));
        }

        // wl_keyboard v7+ requires MAP_PRIVATE (2); use PROT_READ (1) only.
        nint mapping = LinuxMemoryMapNative.Map(0, length, 1, 2, descriptor, 0);
        if (mapping == -1)
        {
            return new(new Win32Exception(Marshal.GetLastPInvokeError()));
        }

        try
        {
            var bytes = new ReadOnlySpan<byte>((void*)mapping, (int)length);
            if (bytes[^1] != 0)
            {
                return new(new InvalidDataException("The compositor XKB map has no terminating NUL byte."));
            }

            return XkbKeyboard.Create(bytes, locale);
        }
        finally
        {
            LinuxMemoryMapNative.Unmap(mapping, length);
        }
    }
}
