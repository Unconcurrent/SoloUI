using System.Drawing;

namespace SoloUI.Platform.X11;

internal sealed unsafe partial class X11Window
{
    private bool ActualFrameMatchesClient()
    {
        uint root = Connection.Screen.Root;
        uint current = Window;
        Size client = default;
        // A WM may place the client inside an inner wrapper as well as an outer frame.
        for (int depth = 0; depth < 8; depth++)
        {
            uint parent = ReadFrameParent(current, root);
            if (parent == 0 || !TryReadFrameGeometry(current, root, out var offset, out var size))
            {
                return false;
            }
            if (depth == 0) { client = size; }
            if (size != client) { return false; }
            if (parent == root) { return true; }
            if (offset != Point.Empty) { return false; }
            current = parent;
        }
        return false;
    }

    private uint ReadFrameParent(uint window, uint root)
    {
        var connection = Connection.Handle;
        var cookie = XcbWindowNative.QueryTree(connection, window);
        nint reply = XcbWindowNative.QueryTreeReply(connection, cookie, out nint error);
        try
        {
            return error == 0 && reply != 0 && ((uint*)reply)[2] == root ? ((uint*)reply)[3] : 0;
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    private bool TryReadFrameGeometry(uint window, uint root, out Point offset, out Size size)
    {
        offset = default;
        size = default;
        var connection = Connection.Handle;
        var cookie = XcbWindowNative.GetGeometry(connection, window);
        nint reply = XcbWindowNative.GetGeometryReply(connection, cookie, out nint error);
        try
        {
            if (error != 0 || reply == 0 || ((uint*)reply)[2] != root || ((ushort*)reply)[10] != 0)
            {
                return false;
            }
            offset = new(((short*)reply)[6], ((short*)reply)[7]);
            size = new(((ushort*)reply)[8], ((ushort*)reply)[9]);
            return !size.IsEmpty;
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }
}
