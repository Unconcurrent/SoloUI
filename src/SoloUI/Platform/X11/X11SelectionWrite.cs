using System.Runtime.Versioning;

namespace SoloUI.Platform.X11;

// A retained immutable payload survives clipboard ownership changes. The peer
// deletes each property to request the next bounded INCR chunk.
[SupportedOSPlatform("linux")]
internal sealed unsafe class X11SelectionWrite : IDisposable
{
    private readonly X11Connection _connection;
    private readonly byte[] _bytes;
    private readonly uint _type;
    private readonly int _chunkLength;
    private int _offset;
    private bool _disposed;

    internal X11SelectionWrite(X11Connection connection, uint requestor, uint property, uint type,
        byte[] bytes, int chunkLength, long deadline)
    {
        _connection = connection;
        Requestor = requestor;
        Property = property;
        _type = type;
        _bytes = bytes;
        _chunkLength = chunkLength;
        Deadline = deadline;
    }

    internal uint Requestor { get; }

    internal uint Property { get; }

    internal long Deadline { get; }

    internal bool Finished { get; private set; }

    internal bool NativeEvent(nint nativeEvent)
    {
        if (Finished)
        {
            return false;
        }

        byte* data = (byte*)nativeEvent;
        if ((data[0] & 0x7f) == 17 && *(uint*)(data + 8) == Requestor)
        {
            Finished = true;
            return true;
        }

        if ((data[0] & 0x7f) != 28 || *(uint*)(data + 4) != Requestor
            || *(uint*)(data + 8) != Property || data[16] != 1)
        {
            return false;
        }

        int count = Math.Min(_chunkLength, _bytes.Length - _offset);
        XcbCookie written;
        fixed (byte* pointer = _bytes)
        {
            written = XcbSelectionNative.SetProperty(_connection.Handle, 0, Requestor, Property,
                _type, 8, (uint)count, pointer + _offset);
        }

        var sent = _connection.Check(written);
        _offset += count;
        // Zero length is the terminator, including an empty payload. A vanished
        // requestor is a local transfer ending, never loss of our display.
        Finished = !sent.IsSuccess || count == 0;
        return true;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            Finished = true;
        }
    }
}
