namespace SoloUI.Platform.X11;

internal sealed unsafe partial class X11Clipboard
{
    private void SelectionRequest(byte* request, X11SelectionPayload? payload)
    {
        uint requestor = *(uint*)(request + 12);
        uint target = *(uint*)(request + 20);
        // ICCCM permits None as an obsolete requestor convention; in that case
        // the target atom is the output property.
        uint property = *(uint*)(request + 24);
        if (property == 0)
        {
            property = target;
        }

        bool accepted = false;
        bool directText = false;
        if (payload is not null && payload.Owner == *(uint*)(request + 8))
        {
            if (target == _atoms["TARGETS"])
            {
                int count = payload.Formats.Count + 1 + (payload.Timestamp == 0 ? 0 : 1);
                Span<uint> targets = count <= 16 ? stackalloc uint[count] : new uint[count];
                targets[0] = _atoms["TARGETS"];
                int next = 1;
                foreach (uint atom in payload.Formats.Keys)
                {
                    targets[next++] = atom;
                }

                if (payload.Timestamp != 0)
                {
                    targets[next] = _atoms["TIMESTAMP"];
                }

                fixed (uint* pointer = targets)
                {
                    accepted = _connection.Check(XcbSelectionNative.SetProperty(_connection.Handle, 0,
                        requestor, property, 4, 32, (uint)count, pointer)).IsSuccess;
                }
            }
            else if (target == _atoms["TIMESTAMP"] && payload.Timestamp != 0)
            {
                uint timestamp = payload.Timestamp;
                accepted = _connection.Check(XcbSelectionNative.SetProperty(_connection.Handle, 0,
                    requestor, property, 19, 32, 1, &timestamp)).IsSuccess;
            }
            else if (payload.Formats.TryGetValue(target, out var bytes))
            {
                accepted = WriteText(requestor, property, target, bytes, out directText);
            }
        }

        Span<byte> notify = stackalloc byte[32];
        notify.Clear();
        notify[0] = 31;
        fixed (byte* pointer = notify)
        {
            *(uint*)(pointer + 4) = *(uint*)(request + 4);
            *(uint*)(pointer + 8) = requestor;
            *(uint*)(pointer + 12) = *(uint*)(request + 16);
            *(uint*)(pointer + 16) = target;
            *(uint*)(pointer + 20) = accepted ? property : 0;
            // The requestor may disappear at any moment. Keep this expected
            // BadWindow local instead of letting it poison native event dispatch.
            var notified = _connection.Check(XcbSelectionNative.SendEvent(_connection.Handle, 0, requestor, 0, pointer));
            if (accepted && directText && notified.IsSuccess && (request[0] & 0x80) == 0)
            {
                payload?.PublishedText?.Invoke(new(requestor, target, *(uint*)(request + 4), *(uint*)(request + 32)));
            }
        }
    }

    internal int DirectTextLimit => (int)Math.Min(65536, XcbNative.MaximumRequestLength(_connection.Handle) * 4L - 64);

    private bool WriteText(uint requestor, uint property, uint target, byte[] bytes, out bool direct)
    {
        int limit = DirectTextLimit;
        direct = bytes.Length <= limit;
        if (direct)
        {
            fixed (byte* pointer = bytes)
            {
                return _connection.Check(XcbSelectionNative.SetProperty(_connection.Handle, 0, requestor,
                    property, target, 8, (uint)bytes.Length, pointer)).IsSuccess;
            }
        }

        // One requestor/property pair is one protocol channel. Retire a prior
        // conversion on that channel instead of interleaving their chunks.
        for (int index = _writes.Count - 1; index >= 0; index--)
        {
            if (_writes[index].Requestor == requestor && _writes[index].Property == property)
            {
                _writes[index].Dispose();
                _writes.RemoveAt(index);
            }
        }

        if (!Watch(requestor))
        {
            return false;
        }

        bool transferred = false;
        try
        {
            uint length = (uint)bytes.Length;
            var header = _connection.Check(XcbSelectionNative.SetProperty(_connection.Handle, 0,
                requestor, property, _atoms["INCR"], 32, 1, &length));
            if (!header.IsSuccess)
            {
                return false;
            }

            long deadline = (long)Int128.Min(long.MaxValue,
                (Int128)_time.GetTimestamp() + (Int128)_time.TimestampFrequency * 30);
            var writer = new X11SelectionWrite(_connection, requestor, property, target, bytes, limit, deadline);
            _writes.Add(writer);
            transferred = true;
            return true;
        }
        finally
        {
            if (!transferred)
            {
                ReleaseWatch(requestor);
            }
        }
    }

    private bool Watch(uint window)
    {
        if (_watched.ContainsKey(window))
        {
            return true;
        }

        nint reply = XcbSelectionNative.AttributesReply(_connection.Handle,
            XcbSelectionNative.WindowAttributes(_connection.Handle, window), out nint error);
        try
        {
            if (reply == 0 || error != 0)
            {
                return false;
            }

            uint old = ((uint*)reply)[9];
            uint mask = old | 4194304 | 131072;
            var selected = _connection.Check(XcbSelectionNative.Attributes(_connection.Handle, window, 1 << 11, &mask));
            if (!selected.IsSuccess)
            {
                return false;
            }

            _watched.Add(window, old);
            return true;
        }
        finally
        {
            XcbNative.Free(error);
            XcbNative.Free(reply);
        }
    }

    private void ReleaseWatch(uint window)
    {
        foreach (var writer in _writes)
        {
            if (writer.Requestor == window)
            {
                return;
            }
        }

        if (_watched.ContainsKey(window))
        {
            RestoreWatch(window);
            _watched.Remove(window);
        }
    }

    private void RestoreWatch(uint window)
    {
        uint old = _watched[window];
        _ = _connection.Check(XcbSelectionNative.Attributes(_connection.Handle, window, 1 << 11, &old));
    }
}
