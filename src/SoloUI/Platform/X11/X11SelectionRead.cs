using System.Buffers;
using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.X11;

// One private requestor window prevents concurrent conversions or stale replies
// from sharing a property. INCR chunks progress only through the native pump.
[SupportedOSPlatform("linux")]
internal sealed unsafe class X11SelectionRead : IDisposable
{
    private static readonly UTF8Encoding _utf8 = new(false, true);
    private readonly X11Connection _connection;
    private readonly X11Atoms _atoms;
    private readonly uint _selection;
    private readonly uint[] _targets;
    private readonly uint _timestamp;
    private readonly bool _emptyIfUnowned;
    private readonly uint _expectedOwner;
    private readonly bool _raw;
    private readonly ArrayBufferWriter<byte> _bytes = new();
    private readonly TaskCompletionSource<Result<string, ClipboardUnavailableException>> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Result<byte[], ClipboardUnavailableException>>? _rawCompletion;
    private XcbCookie _reply;
    private uint _propertyOffset;
    private int _target;
    private bool _incremental;
    private bool _ownerReply = true;
    private bool _confirmOwner;
    private bool _waitingNotify;
    private bool _disposed;

    private X11SelectionRead(X11Connection connection, X11Atoms atoms, uint window, uint selection,
        uint[] targets, uint timestamp, TimeProvider time, bool emptyIfUnowned, uint expectedOwner, bool raw)
    {
        _connection = connection;
        _atoms = atoms;
        Window = window;
        _selection = selection;
        _targets = targets;
        _timestamp = timestamp;
        _emptyIfUnowned = emptyIfUnowned;
        _expectedOwner = expectedOwner;
        _raw = raw;
        if (raw) { _rawCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously); }
        Deadline = (long)Int128.Min(long.MaxValue, (Int128)time.GetTimestamp() + (Int128)time.TimestampFrequency * 30);
        _reply = XcbSelectionNative.Owner(connection.Handle, selection);
    }

    internal uint Window { get; }

    internal long Deadline { get; }

    internal bool Finished => Outcome is not null;

    internal Result<string, ClipboardUnavailableException>? Outcome { get; private set; }

    internal ValueTask<Result<string, ClipboardUnavailableException>> Completion => new(_completion.Task);
    internal ValueTask<Result<byte[], ClipboardUnavailableException>> RawCompletion =>
        _rawCompletion is { } completion ? new(completion.Task)
            : throw new InvalidOperationException("The X11 read requires text.");

    internal static Result<X11SelectionRead, ClipboardUnavailableException> Create(X11Connection connection,
        X11Atoms atoms, uint selection, uint[] targets, uint timestamp, TimeProvider time,
        bool emptyIfUnowned = true, uint expectedOwner = 0, bool raw = false)
    {
        if (targets.Length == 0)
        {
            throw new ArgumentException("At least one selection target is required.", nameof(targets));
        }

        uint window = connection.NewId();
        uint mask = 4194304;
        var created = connection.Check(XcbWindowNative.Create(connection.Handle, 0, window, connection.Screen.Root,
            0, 0, 1, 1, 0, 2, 0, 1 << 11, &mask));
        if (!created.IsSuccess)
        {
            return new(new ClipboardUnavailableException("The X11 selection requestor could not be created.", created.Error));
        }

        bool transferred = false;
        try
        {
            var reader = new X11SelectionRead(connection, atoms, window, selection, targets, timestamp, time,
                emptyIfUnowned, expectedOwner, raw);
            transferred = true;
            return new(reader);
        }
        finally
        {
            if (!transferred)
            {
                _ = XcbWindowNative.Destroy(connection.Handle, window);
            }
        }
    }

    internal bool Pump(long now)
    {
        if (Finished)
        {
            return false;
        }

        if (now >= Deadline)
        {
            Finish(new(new ClipboardUnavailableException("The X11 selection transfer timed out.")));
            return true;
        }

        if (_reply.Sequence == 0
            || XcbExtensions.PollReply(_connection.Handle, _reply.Sequence, out nint reply, out nint error) == 0)
        {
            return false;
        }

        _reply = default;
        try
        {
            if (error != 0 || reply == 0)
            {
                Finish(new(new ClipboardUnavailableException("The X11 selection request failed.", error != 0
                    ? X11Connection.ProtocolFailure(error) : new PlatformException("The X11 connection ended."))));
            }
            else if (_ownerReply || _confirmOwner)
            {
                AcceptOwner(((uint*)reply)[2]);
            }
            else
            {
                ReadProperty(reply);
            }
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }

        return true;
    }

    private void AcceptOwner(uint owner)
    {
        if (_expectedOwner != 0 && owner != _expectedOwner)
        {
            Finish(new(new ClipboardUnavailableException("The X11 drag selection no longer belongs to its source.")));
        }
        else if (_confirmOwner)
        {
            Decode();
        }
        else if (owner == 0)
        {
            Finish(_emptyIfUnowned ? new(string.Empty)
                : new(new ClipboardUnavailableException("The X11 selection owner ended before transfer.")));
        }
        else
        {
            _ownerReply = false;
            Convert();
        }
    }

    internal void NativeEvent(nint nativeEvent)
    {
        if (Finished)
        {
            return;
        }

        byte* data = (byte*)nativeEvent;
        switch (data[0] & 0x7f)
        {
            case 31 when _waitingNotify && *(uint*)(data + 8) == Window && *(uint*)(data + 12) == _selection
                && *(uint*)(data + 16) == _targets[_target]:
                _waitingNotify = false;
                if (*(uint*)(data + 20) == 0)
                {
                    if (!TryNextTarget())
                    {
                        Finish(new(new ClipboardUnavailableException("The X11 selection owner refused text conversion.")));
                    }
                }
                else if (*(uint*)(data + 20) == _atoms["_SOLOUI_SELECTION"])
                {
                    BeginRead();
                }

                break;
            case 28 when _incremental && _reply.Sequence == 0 && *(uint*)(data + 4) == Window
                && *(uint*)(data + 8) == _atoms["_SOLOUI_SELECTION"] && data[16] == 0:
                BeginRead();
                break;
        }
    }

    private void Convert()
    {
        _waitingNotify = true;
        _ = XcbSelectionNative.Convert(_connection.Handle, Window, _selection,
            _targets[_target], _atoms["_SOLOUI_SELECTION"], _timestamp);
    }

    private bool TryNextTarget(bool clearProperty = false)
    {
        if (_target == _targets.Length - 1) { return false; }
        if (clearProperty)
        {
            _ = XcbWindowNative.DeleteProperty(_connection.Handle, Window, _atoms["_SOLOUI_SELECTION"]);
        }
        _target++;
        Convert();
        return true;
    }

    private void BeginRead()
    {
        _reply = XcbWindowNative.GetProperty(_connection.Handle, 1, Window, _atoms["_SOLOUI_SELECTION"],
            0, _propertyOffset, 16384);
    }

    private void ReadProperty(nint reply)
    {
        uint type = ((uint*)reply)[2];
        int length = XcbWindowNative.PropertyLength(reply);
        uint after = ((uint*)reply)[3];
        if (type == _atoms["INCR"] && !_incremental && _bytes.WrittenCount == 0)
        {
            if (((byte*)reply)[1] != 32 || length != sizeof(uint) || after != 0)
            {
                Finish(new(new ClipboardUnavailableException("The X11 selection owner sent an invalid INCR header.")));
                return;
            }

            _incremental = true;
            return;
        }

        bool atoms = _raw && _targets[_target] == _atoms["TARGETS"];
        byte format = ((byte*)reply)[1];
        if (format != (atoms ? 32 : 8) || type != (atoms ? 4u : _targets[_target]))
        {
            RejectProperty(format, type, after);
            return;
        }

        if (_raw && length > 64 * 1024 * 1024 - _bytes.WrittenCount)
        {
            Finish(new(new ClipboardUnavailableException("The X11 selection exceeds the clipboard data limit.")));
            return;
        }
        _bytes.Write(new ReadOnlySpan<byte>((void*)XcbWindowNative.PropertyValue(reply), length));
        if (after != 0)
        {
            // Property offsets count four-byte units. Non-final chunks must be
            // aligned, otherwise advancing would skip bytes in the wire value.
            if (length == 0 || length % 4 != 0)
            {
                Finish(new(new ClipboardUnavailableException("The X11 selection property has an invalid chunk extent.")));
                return;
            }

            _propertyOffset = checked(_propertyOffset + (uint)length / 4);
            BeginRead();
            return;
        }

        _propertyOffset = 0;
        if (!_incremental || length == 0)
        {
            _incremental = false;
            if (_expectedOwner == 0) { Decode(); }
            else
            {
                _confirmOwner = true;
                _reply = XcbSelectionNative.Owner(_connection.Handle, _selection);
            }
        }
    }

    private void RejectProperty(byte format, uint type, uint after)
    {
        // Some owners acknowledge a conversion but return a different text alias.
        // Retry before admitting any bytes, using the next target's own validation.
        if (!_raw && _expectedOwner == 0 && !_incremental && _bytes.WrittenCount == 0 &&
            format == 8 && _targets.AsSpan().Contains(type) && TryNextTarget(clearProperty: after != 0))
        {
            return;
        }
        Finish(new(new ClipboardUnavailableException("The X11 selection owner returned an unexpected text format.")));
    }

    private void Decode()
    {
        if (_raw) { Finish(new(string.Empty)); return; }
        try
        {
            Finish(new(_targets[_target] == 31 ? Encoding.Latin1.GetString(_bytes.WrittenSpan)
                : _utf8.GetString(_bytes.WrittenSpan)));
        }
        catch (DecoderFallbackException error)
        {
            Finish(new(new ClipboardUnavailableException("The X11 selection is not valid UTF-8.", error)));
        }
    }

    private void Finish(Result<string, ClipboardUnavailableException> result)
    {
        if (!Finished)
        {
            Outcome = result;
            _completion.SetResult(result);
            _rawCompletion?.SetResult(result.IsSuccess ? new(_bytes.WrittenSpan.ToArray()) : new(result.Error));
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            if (_reply.Sequence != 0)
            {
                XcbExtensions.DiscardReply(_connection.Handle, _reply.Sequence);
                _reply = default;
            }

            _ = XcbWindowNative.Destroy(_connection.Handle, Window);
            Finish(new(new ClipboardUnavailableException("The X11 selection service ended before completion.")));
        }
    }
}
