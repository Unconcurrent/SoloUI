using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace SoloUI.Platform.Linux;

// A file-backed shared mapping. Keeping the descriptor until disposal keeps its
// ownership simple; the compositor receives its own descriptor through Wayland.
[SupportedOSPlatform("linux")]
internal sealed unsafe class LinuxSharedMemory : IDisposable
{
    private readonly SafeFileHandle _handle;
    private readonly nint _mapping;
    private bool _disposed;

    private LinuxSharedMemory(SafeFileHandle handle, nint mapping, int length)
    {
        _handle = handle;
        _mapping = mapping;
        Length = length;
    }

    internal int Length { get; }

    internal int Descriptor
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return (int)_handle.DangerousGetHandle();
        }
    }

    internal Span<byte> Pixels
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return new Span<byte>((void*)_mapping, Length);
        }
    }

    internal static Result<LinuxSharedMemory, PlatformException> Create(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        int descriptor;
        fixed (byte* name = "soloui-pixels\0"u8)
        {
            descriptor = LinuxMemoryFileNative.Create(name, 1);
        }

        if (descriptor < 0)
        {
            return new(new PlatformException("The system could not create a shared pixel file.",
                new Win32Exception(Marshal.GetLastPInvokeError())));
        }

        SafeFileHandle? handle = null;
        nint mapping = -1;
        bool transferred = false;
        try
        {
            handle = new SafeFileHandle(descriptor, ownsHandle: true);
            if (LinuxMemoryFileNative.Resize(descriptor, length) != 0)
            {
                return new(new PlatformException("The system could not size the shared pixel file.",
                    new Win32Exception(Marshal.GetLastPInvokeError())));
            }

            // PROT_READ | PROT_WRITE, MAP_SHARED. The renderer remains on the UI
            // thread; this mapping is only the native presentation destination.
            mapping = LinuxMemoryMapNative.Map(0, (nuint)length, 3, 1, descriptor, 0);
            if (mapping == -1)
            {
                return new(new PlatformException("The system could not map the shared pixel file.",
                    new Win32Exception(Marshal.GetLastPInvokeError())));
            }

            var memory = new LinuxSharedMemory(handle, mapping, length);
            transferred = true;
            return new(memory);
        }
        finally
        {
            if (!transferred)
            {
                if (mapping != -1)
                {
                    _ = LinuxMemoryMapNative.Unmap(mapping, (nuint)length);
                }

                if (handle is null)
                {
                    _ = LinuxPollNative.Close(descriptor);
                }
                else
                {
                    handle.Dispose();
                }
            }
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _ = LinuxMemoryMapNative.Unmap(_mapping, (nuint)Length);
            _handle.Dispose();
        }
    }
}
