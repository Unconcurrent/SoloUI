using System.Globalization;
using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.X11;

// XCB reports a broken connection to managed code instead of invoking Xlib's
// process-terminating I/O handler. Native event pointers are borrowed by Dispatch.
[SupportedOSPlatform("linux")]
internal sealed unsafe class X11Connection : IDisposable
{
    private readonly nint _connection;
    private bool _disposed;

    private X11Connection(nint connection, nint screen, int screenNumber)
    {
        _connection = connection;
        ScreenData = screen;
        ScreenNumber = screenNumber;
        Screen = *(XcbScreen*)screen;
    }

    internal XcbScreen Screen { get; }

    internal int ScreenNumber { get; }
    internal bool DirectTouchAvailable { get; set; }

    internal nint ScreenData { get; }

    internal nint Handle
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _connection;
        }
    }

    internal int Descriptor => XcbNative.Descriptor(Handle);

    internal int Error => XcbNative.ConnectionError(Handle);

    internal static Result<X11Connection, PlatformException> Create()
    {
        nint connection = 0;
        bool transferred = false;
        try
        {
            connection = XcbNative.Connect(null, out int screenNumber);
            int error = connection == 0 ? 1 : XcbNative.ConnectionError(connection);
            if (error != 0)
            {
                return new(ConnectionFailure(error));
            }

            var roots = XcbNative.Roots(XcbNative.Setup(connection));
            for (int index = 0; index < screenNumber && roots.Remaining > 0; index++)
            {
                XcbNative.NextScreen(ref roots);
            }

            if (roots.Remaining <= 0 || roots.Data == 0)
            {
                return new(new PlatformException("The X11 display has no requested screen."));
            }

            var result = new X11Connection(connection, roots.Data, screenNumber);
            transferred = true;
            return new(result);
        }
        catch (DllNotFoundException error)
        {
            return new(new PlatformException("The X11 client library is unavailable.", error));
        }
        catch (EntryPointNotFoundException error)
        {
            return new(new PlatformException("The X11 client library is incompatible.", error));
        }
        finally
        {
            if (!transferred && connection != 0)
            {
                XcbNative.Disconnect(connection);
            }
        }
    }

    internal uint NewId() => XcbNative.GenerateId(Handle);

    internal Result<PlatformException> Flush() => XcbNative.Flush(Handle) > 0
        ? default : new(ConnectionFailure(Error));

    internal Result<PlatformException> Status()
    {
        int error = Error;
        return error == 0 ? default : new(ConnectionFailure(error));
    }

    internal Result<uint, PlatformException> ReadMaximumRequestLength()
    {
        uint length = XcbNative.MaximumRequestLength(Handle);
        if (length != 0) { return new(length); }

        return new(Status().Error ?? new PlatformException("The X11 server returned no request length."));
    }

    internal Result<PlatformException> Check(XcbCookie cookie)
    {
        nint error = XcbNative.Check(Handle, cookie);
        if (error == 0)
        {
            return Error == 0 ? default : new(ConnectionFailure(Error));
        }

        try
        {
            return new(ProtocolFailure(error));
        }
        finally
        {
            XcbNative.Free(error);
        }
    }

    internal Result<uint, PlatformException> Atom(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        int length = Encoding.UTF8.GetByteCount(name);
        if (length > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(name));
        }

        Span<byte> bytes = length <= 256 ? stackalloc byte[length] : new byte[length];
        Encoding.UTF8.GetBytes(name, bytes);
        XcbCookie cookie;
        fixed (byte* pointer = bytes)
        {
            cookie = XcbNative.InternAtom(Handle, 0, (ushort)length, pointer);
        }

        nint reply = XcbNative.AtomReply(Handle, cookie, out nint error);
        try
        {
            if (error != 0)
            {
                return new(ProtocolFailure(error));
            }

            return reply != 0 ? new(((uint*)reply)[2]) : new(ConnectionFailure(Error));
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    internal Result<PlatformException> Dispatch(Action<nint> dispatch, out bool delivered)
    {
        delivered = false;
        nint nativeEvent;
        while ((nativeEvent = XcbNative.PollEvent(Handle)) != 0)
        {
            try
            {
                if ((*(byte*)nativeEvent & 0x7f) == 0)
                {
                    return new(ProtocolFailure(nativeEvent));
                }

                delivered = true;
                dispatch(nativeEvent);
            }
            finally
            {
                XcbNative.Free(nativeEvent);
            }
        }

        return Status();
    }

    internal static PlatformException ProtocolFailure(nint error)
    {
        byte* bytes = (byte*)error;
        return new PlatformException(string.Create(CultureInfo.InvariantCulture,
            $"X11 protocol error {bytes[1]} for request {bytes[10]}:{*(ushort*)(bytes + 8)}, resource {*(uint*)(bytes + 4)}."));
    }

    private static PlatformException ConnectionFailure(int code) =>
        new(string.Create(CultureInfo.InvariantCulture, $"The X11 connection failed (code {code})."));

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            XcbNative.Disconnect(_connection);
        }
    }
}
