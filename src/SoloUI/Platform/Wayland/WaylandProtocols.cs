using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Wayland;

// Owns the metadata arena until every proxy using it has been destroyed. The
// generated half supplies protocol data, not a runtime XML parser or reflection.
[SupportedOSPlatform("linux")]
internal sealed unsafe partial class WaylandProtocols : IDisposable
{
    private readonly nint _library;
    private readonly nint _memory;
    private bool _disposed;

    private WaylandProtocols(nint library, nint memory)
    {
        _library = library;
        _memory = memory;
    }

    internal static Result<WaylandProtocols, Exception> Create()
    {
        if (IntPtr.Size != 8)
        {
            throw new PlatformNotSupportedException("SoloUI supports Linux on x64 and Arm64.");
        }

        nint library = 0;
        void* memory = null;
        bool transferred = false;
        try
        {
            if (!NativeLibrary.TryLoad("libwayland-client.so.0", out library))
            {
                return new(new DllNotFoundException("The Wayland client library is unavailable."));
            }

            memory = NativeMemory.AllocZeroed(_generatedBytes);
            var protocols = new WaylandProtocols(library, (nint)memory);
            protocols.InitializeGenerated((byte*)memory);
            transferred = true;
            return new(protocols);
        }
        catch (EntryPointNotFoundException error)
        {
            return new(error);
        }
        finally
        {
            if (!transferred)
            {
                NativeMemory.Free(memory);
                if (library != 0)
                {
                    NativeLibrary.Free(library);
                }
            }
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            NativeMemory.Free((void*)_memory);
            NativeLibrary.Free(_library);
        }
    }
}
