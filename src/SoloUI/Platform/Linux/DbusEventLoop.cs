using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed unsafe partial class DbusEventLoop : IDisposable
{
    private readonly DbusConnection _connection;
    private readonly TimeProvider _time;
    private readonly List<Entry> _watches = [];
    private readonly List<Entry> _timeouts = [];
    private GCHandle _watchContext;
    private GCHandle _timeoutContext;
    private ExceptionDispatchInfo? _callbackFailure;
    private bool _disposed;

    private DbusEventLoop(DbusConnection connection, TimeProvider time)
    {
        _connection = connection;
        _time = time;
    }

    internal int DescriptorCount
    {
        get
        {
            int count = 0;
            foreach (Entry entry in _watches)
            {
                if (entry.Enabled)
                {
                    count++;
                }
            }

            return count;
        }
    }

    internal long Deadline
    {
        get
        {
            long deadline = long.MaxValue;
            foreach (Entry entry in _timeouts)
            {
                deadline = Math.Min(deadline, entry.Deadline);
            }

            return deadline;
        }
    }

    internal static Result<DbusEventLoop, PlatformException> Create(DbusConnection connection, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(time);
        var loop = new DbusEventLoop(connection, time);
        bool transferred = false;
        try
        {
            loop._watchContext = GCHandle.Alloc(new Registration(loop, Timeout: false));
            loop._timeoutContext = GCHandle.Alloc(new Registration(loop, Timeout: true));
            int watches = DbusNative.SetWatchFunctions(connection.Handle, &AddNative, &RemoveNative, &ToggleNative,
                GCHandle.ToIntPtr(loop._watchContext), 0);
            loop.ThrowCallbackFailure();
            int timeouts = DbusNative.SetTimeoutFunctions(connection.Handle, &AddNative, &RemoveNative, &ToggleNative,
                GCHandle.ToIntPtr(loop._timeoutContext), 0);
            loop.ThrowCallbackFailure();
            if (watches == 0 || timeouts == 0)
            {
                return new(new PlatformException("The desktop bus could not register its native event sources."));
            }

            transferred = true;
            return new(loop);
        }
        finally
        {
            if (!transferred)
            {
                loop.Dispose();
            }
        }
    }

    internal void ThrowCallbackFailure()
    {
        ExceptionDispatchInfo? failure = _callbackFailure;
        _callbackFailure = null;
        failure?.Throw();
        failure = _unassociatedFailure;
        _unassociatedFailure = null;
        failure?.Throw();
    }

    internal int FillDescriptors(Span<PollDescriptor> descriptors)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowCallbackFailure();
        if (descriptors.Length < DescriptorCount)
        {
            throw new ArgumentException("The poll storage must hold every enabled D-Bus watch.", nameof(descriptors));
        }

        int index = 0;
        foreach (Entry entry in _watches)
        {
            if (entry.Enabled)
            {
                descriptors[index++] = new PollDescriptor
                {
                    Descriptor = entry.Descriptor,
                    Events = (short)(((entry.Flags & 1) != 0 ? 1 : 0) | ((entry.Flags & 2) != 0 ? 4 : 0)),
                };
            }
        }

        return index;
    }

    internal Result<PlatformException> HandleReady(ReadOnlySpan<PollDescriptor> descriptors)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int index = 0;
        int remaining = _watches.Count;
        while (index < _watches.Count && remaining-- > 0)
        {
            Entry entry = _watches[index];
            uint flags = 0;
            foreach (PollDescriptor descriptor in descriptors)
            {
                if (entry.Enabled && descriptor.Descriptor == entry.Descriptor)
                {
                    flags |= (uint)(((descriptor.ReturnedEvents & 1) != 0 ? 1 : 0)
                        | ((descriptor.ReturnedEvents & 4) != 0 ? 2 : 0)) & entry.Flags;
                    flags |= (uint)(((descriptor.ReturnedEvents & (8 | 32)) != 0 ? 4 : 0)
                        | ((descriptor.ReturnedEvents & 16) != 0 ? 8 : 0));
                }
            }

            if (flags != 0)
            {
                int handled = DbusNative.HandleWatch(entry.Handle, flags);
                ThrowCallbackFailure();
                if (handled == 0)
                {
                    return new(new PlatformException("The desktop bus could not process a native event."));
                }
            }

            if (index < _watches.Count && ReferenceEquals(_watches[index], entry))
            {
                index++;
            }
        }

        return HandleTimeouts();
    }

    internal Result<PlatformException> HandleTimeouts()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowCallbackFailure();
        long now = _time.GetTimestamp();
        int index = 0;
        int remaining = _timeouts.Count;
        while (index < _timeouts.Count && remaining-- > 0)
        {
            Entry entry = _timeouts[index];
            if (entry.Enabled && entry.Deadline <= now)
            {
                entry.Deadline = NextDeadline(now, entry.Interval);
                int handled = DbusNative.HandleTimeout(entry.Handle);
                ThrowCallbackFailure();
                if (handled == 0)
                {
                    return new(new PlatformException("The desktop bus could not process a native timeout."));
                }
            }

            if (index < _timeouts.Count && ReferenceEquals(_timeouts[index], entry))
            {
                index++;
            }
        }

        return default;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            // Removal callbacks still have their owned context until both
            // native registrations are detached. No managed failure is thrown
            // until native cleanup and both handle releases have completed.
            if (_watchContext.IsAllocated && !_connection.IsDisposed)
            {
                _ = DbusNative.SetWatchFunctions(_connection.Handle, null, null, null, 0, 0);
            }

            if (_timeoutContext.IsAllocated && !_connection.IsDisposed)
            {
                _ = DbusNative.SetTimeoutFunctions(_connection.Handle, null, null, null, 0, 0);
            }
        }
        finally
        {
            if (_watchContext.IsAllocated)
            {
                _watchContext.Free();
            }

            if (_timeoutContext.IsAllocated)
            {
                _timeoutContext.Free();
            }

            _watches.Clear();
            _timeouts.Clear();
        }

        ThrowCallbackFailure();
    }

    private void Add(nint handle, bool timeout)
    {
        var entry = new Entry(handle);
        Refresh(entry, timeout);
        (timeout ? _timeouts : _watches).Add(entry);
    }

    private void Remove(nint handle, bool timeout)
    {
        List<Entry> entries = timeout ? _timeouts : _watches;
        for (int index = entries.Count - 1; index >= 0; index--)
        {
            if (entries[index].Handle == handle)
            {
                entries.RemoveAt(index);
                return;
            }
        }
    }

    private void Toggle(nint handle, bool timeout)
    {
        foreach (Entry entry in timeout ? _timeouts : _watches)
        {
            if (entry.Handle == handle)
            {
                Refresh(entry, timeout);
                return;
            }
        }

        throw new InvalidOperationException("D-Bus toggled an event source that was not registered.");
    }

    private void Refresh(Entry entry, bool timeout)
    {
        if (timeout)
        {
            entry.Enabled = DbusNative.IsTimeoutEnabled(entry.Handle) != 0;
            entry.Interval = DbusNative.GetTimeoutInterval(entry.Handle);
            entry.Deadline = entry.Enabled ? NextDeadline(_time.GetTimestamp(), entry.Interval) : long.MaxValue;
        }
        else
        {
            entry.Enabled = DbusNative.IsWatchEnabled(entry.Handle) != 0;
            entry.Descriptor = DbusNative.GetWatchDescriptor(entry.Handle);
            entry.Flags = DbusNative.GetWatchFlags(entry.Handle);
        }
    }

    private long NextDeadline(long now, int milliseconds) =>
        (long)Int128.Min(long.MaxValue, now + Int128.Max(1, (Int128)milliseconds * _time.TimestampFrequency / 1000));

    private sealed record Registration(DbusEventLoop Owner, bool Timeout);

    private sealed class Entry(nint handle)
    {
        internal nint Handle { get; } = handle;
        internal int Descriptor { get; set; }
        internal uint Flags { get; set; }
        internal bool Enabled { get; set; }
        internal int Interval { get; set; }
        internal long Deadline { get; set; } = long.MaxValue;
    }
}
