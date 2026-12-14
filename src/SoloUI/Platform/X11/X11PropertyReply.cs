using System.Runtime.Versioning;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11PropertyReply : IDisposable
{
    private nint _reply;

    private X11PropertyReply(nint reply) => _reply = reply;

    internal uint Type => ((uint*)Handle)[2];

    internal byte Format => *(byte*)(Handle + 1);

    internal ReadOnlySpan<byte> Bytes => new((void*)XcbWindowNative.PropertyValue(Handle), XcbWindowNative.PropertyLength(Handle));

    private nint Handle => _reply != 0 ? _reply : throw new ObjectDisposedException(nameof(X11PropertyReply));

    internal static Result<X11PropertyReply, PlatformException> Read(X11Connection connection,
        uint window, uint property, uint type, uint maximumBytes = 65536)
    {
        nint reply = XcbWindowNative.PropertyReply(connection.Handle,
            XcbWindowNative.GetProperty(connection.Handle, 0, window, property, type, 0, maximumBytes / 4), out nint error);
        bool transferred = false;
        try
        {
            if (error != 0)
            {
                return new(X11Connection.ProtocolFailure(error));
            }

            if (reply == 0)
            {
                return new(new PlatformException("The X11 property request lost its connection."));
            }

            if (((uint*)reply)[3] != 0)
            {
                return new(new PlatformException("The X11 property exceeds the requested extent."));
            }

            var value = new X11PropertyReply(reply);
            transferred = true;
            return new(value);
        }
        finally
        {
            XcbNative.Free(error);
            if (!transferred)
            {
                XcbNative.Free(reply);
            }
        }
    }

    public void Dispose()
    {
        if (_reply != 0)
        {
            XcbNative.Free(_reply);
            _reply = 0;
        }
    }
}
