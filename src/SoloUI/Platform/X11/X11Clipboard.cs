using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.X11;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class X11Clipboard : IDisposable, IMimeClipboard
{
    private readonly X11Connection _connection;
    private readonly X11Atoms _atoms;
    private readonly TimeProvider _time;
    private readonly List<X11SelectionRead> _reads = [];
    private readonly List<X11SelectionWrite> _writes = [];
    private readonly Dictionary<uint, uint> _watched = [];
    private readonly Dictionary<uint, X11SelectionPayload> _sources = [];
    private bool _disposed;

    private X11Clipboard(X11Connection connection, X11Atoms atoms, TimeProvider time, uint window)
    {
        _connection = connection;
        _atoms = atoms;
        _time = time;
        Window = window;
    }

    internal uint Window { get; }

    internal long Deadline
    {
        get
        {
            long deadline = long.MaxValue;
            foreach (var reader in _reads)
            {
                deadline = Math.Min(deadline, reader.Deadline);
            }

            foreach (var writer in _writes)
            {
                deadline = Math.Min(deadline, writer.Deadline);
            }

            return deadline;
        }
    }

    internal static Result<X11Clipboard, PlatformException> Create(X11Connection connection, X11Atoms atoms, TimeProvider time)
    {
        uint window = connection.NewId();
        uint mask = 4194304;
        var created = connection.Check(XcbWindowNative.Create(connection.Handle, 0, window, connection.Screen.Root,
            0, 0, 1, 1, 0, 2, 0, 1 << 11, &mask));
        if (!created.IsSuccess)
        {
            return new(created.Error);
        }

        bool transferred = false;
        try
        {
            var clipboard = new X11Clipboard(connection, atoms, time, window);
            transferred = true;
            return new(clipboard);
        }
        finally
        {
            if (!transferred)
            {
                _ = XcbWindowNative.Destroy(connection.Handle, window);
            }
        }
    }

    internal Result<ClipboardUnavailableException> SetText(string text, uint timestamp)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(text);
        return Own(_atoms["CLIPBOARD"], Window, TextFormats(text), timestamp);
    }

    private Dictionary<uint, byte[]> TextFormats(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return new Dictionary<uint, byte[]>
        {
            [_atoms["UTF8_STRING"]] = bytes,
            [_atoms["text/plain;charset=utf-8"]] = bytes,
            [_atoms["text/plain"]] = bytes,
            [31] = Encoding.Latin1.GetBytes(text),
        };
    }

    internal Result<ClipboardUnavailableException> Own(uint selection, uint owner,
        IReadOnlyDictionary<uint, byte[]> formats, uint timestamp, Action<X11TextPublication>? publishedText = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var set = XcbSelectionNative.SetOwner(_connection.Handle, owner, selection, timestamp);
        if (!VerifyOwner(selection, owner))
        {
            return new(new ClipboardUnavailableException("The X11 server refused selection ownership."));
        }

        _sources[selection] = new(owner, timestamp, set.Sequence, formats, publishedText);
        return default;
    }

    internal bool VerifyOwner(uint selection, uint owner)
    {
        nint reply = XcbSelectionNative.OwnerReply(_connection.Handle,
            XcbSelectionNative.Owner(_connection.Handle, selection), out nint error);
        try
        {
            return reply != 0 && error == 0 && ((uint*)reply)[2] == owner;
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    internal bool Owns(uint selection, uint owner) =>
        _sources.TryGetValue(selection, out var payload) && payload.Owner == owner;

    internal void Forget(uint selection, uint owner)
    {
        if (_sources.TryGetValue(selection, out var payload) && payload.Owner == owner)
        {
            _sources.Remove(selection);
        }
    }

    internal ValueTask<Result<string, ClipboardUnavailableException>> GetText(uint timestamp, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var created = X11SelectionRead.Create(_connection, _atoms, _atoms["CLIPBOARD"],
            [_atoms["UTF8_STRING"], _atoms["text/plain;charset=utf-8"], _atoms["text/plain"], 31], timestamp, _time);
        if (!created.IsSuccess)
        {
            return new(new Result<string, ClipboardUnavailableException>(created.Error));
        }

        bool transferred = false;
        try
        {
            _reads.Add(created.Value);
            transferred = true;
            return cancellationToken.CanBeCanceled ? ReadWithCancellation(created.Value, cancellationToken) : created.Value.Completion;
        }
        finally
        {
            if (!transferred)
            {
                created.Value.Dispose();
            }
        }
    }

    internal void NativeEvent(nint nativeEvent)
    {
        if (_disposed)
        {
            return;
        }

        byte* data = (byte*)nativeEvent;
        if ((data[0] & 0x7f) == 29 && _sources.TryGetValue(*(uint*)(data + 12), out var payload)
            && *(uint*)(data + 8) == payload.Owner)
        {
            // An old acquisition's queued loss cannot clear a newer payload.
            if (unchecked((int)(*(uint*)(data + 32) - payload.Sequence)) >= 0)
            {
                _sources.Remove(*(uint*)(data + 12));
            }
        }
        else if ((data[0] & 0x7f) == 30
            && (*(uint*)(data + 16) == _atoms["CLIPBOARD"] || *(uint*)(data + 16) == _atoms["PRIMARY"]
                || *(uint*)(data + 16) == _atoms["XdndSelection"]))
        {
            _sources.TryGetValue(*(uint*)(data + 16), out var source);
            SelectionRequest(data, source);
        }

        foreach (var read in _reads)
        {
            read.NativeEvent(nativeEvent);
        }

        foreach (var write in _writes)
        {
            write.NativeEvent(nativeEvent);
        }
    }

    internal bool Pump()
    {
        bool progressed = false;
        long now = _time.GetTimestamp();
        for (int index = _reads.Count - 1; index >= 0; index--)
        {
            var read = _reads[index];
            progressed |= read.Pump(now);
            if (read.Finished)
            {
                _reads.RemoveAt(index);
                read.Dispose();
            }
        }

        for (int index = _writes.Count - 1; index >= 0; index--)
        {
            var write = _writes[index];
            if (write.Finished || now >= write.Deadline)
            {
                progressed = true;
                _writes.RemoveAt(index);
                write.Dispose();
                ReleaseWatch(write.Requestor);
            }
        }

        return progressed;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            foreach (var reader in _reads)
            {
                reader.Dispose();
            }

            foreach (var writer in _writes)
            {
                writer.Dispose();
            }

            _writes.Clear();
            foreach (uint window in _watched.Keys)
            {
                RestoreWatch(window);
            }

            _watched.Clear();
            _reads.Clear();
            _sources.Clear();
            _ = XcbWindowNative.Destroy(_connection.Handle, Window);
        }
    }
}
