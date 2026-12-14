using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace SoloUI.Platform.Linux;

// The only cross-thread operation is Wake. SafeHandle pins the descriptor for
// the write so disposal cannot close and reuse it underneath another thread.
[SupportedOSPlatform("linux")]
internal sealed unsafe class LinuxWake : IDisposable
{
    private const int _nonBlocking = 0x800;
    private const int _closeOnExec = 0x80000;
    private const int _interrupted = 4;
    private const int _wouldBlock = 11;
    private readonly SafeFileHandle _handle;
    private int _writeError;

    private LinuxWake(SafeFileHandle handle) => _handle = handle;

    internal int Descriptor
    {
        get
        {
            ObjectDisposedException.ThrowIf(_handle.IsClosed, this);
            return (int)_handle.DangerousGetHandle();
        }
    }

    internal int Error => Volatile.Read(ref _writeError);

    internal static Result<LinuxWake, Exception> Create()
    {
        int descriptor = LinuxPollNative.CreateEvent(0, _nonBlocking | _closeOnExec);
        if (descriptor < 0)
        {
            return new(new Win32Exception(Marshal.GetLastPInvokeError()));
        }

        SafeFileHandle? handle = null;
        bool transferred = false;
        try
        {
            handle = new SafeFileHandle(descriptor, ownsHandle: true);
            var wake = new LinuxWake(handle);
            transferred = true;
            return new(wake);
        }
        finally
        {
            if (!transferred)
            {
                if (handle is null)
                {
                    // On Linux close releases the descriptor even when interrupted;
                    // retrying could close an unrelated descriptor reused meanwhile.
                    _ = LinuxPollNative.Close(descriptor);
                }
                else
                {
                    handle.Dispose();
                }
            }
        }
    }

    internal void Wake()
    {
        bool retained = false;
        try
        {
            _handle.DangerousAddRef(ref retained);
            ulong value = 1;
            int descriptor = (int)_handle.DangerousGetHandle();
            while (LinuxPollNative.Write(descriptor, &value, sizeof(ulong)) < 0)
            {
                int error = Marshal.GetLastPInvokeError();
                if (error == _interrupted)
                {
                    continue;
                }

                // A full counter already guarantees a poll wake.
                if (error != _wouldBlock)
                {
                    Interlocked.CompareExchange(ref _writeError, error, 0);
                }

                return;
            }
        }
        catch (ObjectDisposedException)
        {
            // A late dispatcher post racing shutdown has nothing left to wake.
        }
        finally
        {
            if (retained)
            {
                _handle.DangerousRelease();
            }
        }
    }

    // UI-thread-only: called when poll reports the eventfd readable. One read
    // drains the combined counter; later concurrent posts keep the FD readable.
    internal Result<Exception> Drain()
    {
        ulong value = 0;
        int descriptor = Descriptor;
        while (LinuxPollNative.Read(descriptor, &value, sizeof(ulong)) < 0)
        {
            int error = Marshal.GetLastPInvokeError();
            if (error == _interrupted)
            {
                continue;
            }

            return error == _wouldBlock ? default : new(new Win32Exception(error));
        }

        return default;
    }

    public void Dispose() => _handle.Dispose();
}
