using System.Drawing;
using System.Runtime.Versioning;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal static unsafe class X11Coordinates
{
    internal static Result<Point, PlatformException> Translate(X11Connection connection, uint source, uint destination, Point position)
    {
        var translated = TranslateWithChild(connection, source, destination, position);
        return translated.IsSuccess ? new(translated.Value.Position) : new(translated.Error);
    }

    internal static Result<(Point Position, uint Child), PlatformException> TranslateWithChild(
        X11Connection connection, uint source, uint destination, Point position)
    {
        if (position.X is < short.MinValue or > short.MaxValue || position.Y is < short.MinValue or > short.MaxValue)
        {
            return new(new PlatformException("The X11 point is outside native coordinate limits."));
        }

        nint reply = XcbWindowNative.TranslateReply(connection.Handle,
            XcbWindowNative.Translate(connection.Handle, source, destination, (short)position.X, (short)position.Y), out nint error);
        try
        {
            if (error != 0)
            {
                return new(X11Connection.ProtocolFailure(error));
            }

            if (reply == 0 || ((byte*)reply)[1] == 0)
            {
                return new(new PlatformException("The X11 surfaces do not share a live screen."));
            }

            return new((new Point(((short*)reply)[6], ((short*)reply)[7]), ((uint*)reply)[2]));
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }
}
