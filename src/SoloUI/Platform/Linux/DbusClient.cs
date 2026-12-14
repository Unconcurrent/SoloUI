using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

// Service calls queue during a UI turn. Pump runs only between turns, alongside
// native dispatch; no user continuation runs inside this transport.
[SupportedOSPlatform("linux")]
internal sealed class DbusClient : ILinuxBusPoll, IDisposable
{
    private readonly DbusConnection _connection;
    private readonly TimeProvider _time;
    private readonly List<DbusCall> _calls = [];
    private PlatformException? _failure;
    private bool _disposed;

    private DbusClient(DbusConnection connection, DbusEventLoop loop, TimeProvider time)
    {
        _connection = connection;
        Loop = loop;
        _time = time;
    }

    private DbusEventLoop Loop { get; }

    internal string UniqueName => _connection.UniqueName;

    internal bool SetUniqueName(string name) => _connection.SetUniqueName(name);

    internal TimeProvider Time => _time;

    internal PlatformException? Failure => _failure;

    internal int DescriptorCount => _failure is null ? Loop.DescriptorCount : 0;

    internal int FillDescriptors(Span<PollDescriptor> descriptors)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _failure is null ? Loop.FillDescriptors(descriptors) : 0;
    }

    internal void HandleReady(ReadOnlySpan<PollDescriptor> descriptors)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_failure is not null)
        {
            return;
        }

        var handled = Loop.HandleReady(descriptors);
        if (!handled.IsSuccess)
        {
            Fail(handled.Error);
            return;
        }

        Pump();
    }

    // The receiver is framework service code, not an application event handler.
    // It reads synchronously; the message is disposed as soon as this returns.
    internal Action<DbusMessage>? Signal { get; set; }

    internal Action<DbusMessage>? MethodCall { get; set; }

    internal bool Send(DbusMessage message) => _failure is null && _connection.Send(message).IsSuccess;

    int ILinuxBusPoll.DescriptorCount => DescriptorCount;
    long ILinuxBusPoll.Deadline => Deadline;
    void ILinuxBusPoll.Pump() => Pump();
    int ILinuxBusPoll.FillDescriptors(Span<PollDescriptor> descriptors) => FillDescriptors(descriptors);
    void ILinuxBusPoll.HandleReady(ReadOnlySpan<PollDescriptor> descriptors) => HandleReady(descriptors);

    internal long Deadline
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_failure is not null)
            {
                return long.MaxValue;
            }

            long deadline = Loop.Deadline;
            foreach (DbusCall call in _calls)
            {
                if (call.IsCancellationRequested)
                {
                    return _time.GetTimestamp();
                }

                deadline = Math.Min(deadline, call.Request is null ? call.Deadline : Math.Min(call.SendAfter, call.Deadline));
            }

            return deadline;
        }
    }

    internal static Result<DbusClient, PlatformException> CreateSession(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        var created = DbusConnection.CreateSession();
        if (!created.IsSuccess)
        {
            return new(created.Error);
        }

        return Create(created.Value, time);
    }

    internal static Result<DbusClient, PlatformException> OpenAddress(string address, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        var opened = DbusConnection.OpenAddress(address);
        return opened.IsSuccess ? Create(opened.Value, time) : new(opened.Error);
    }

    private static Result<DbusClient, PlatformException> Create(DbusConnection connection, TimeProvider time)
    {
        DbusEventLoop? loop = null;
        bool transferred = false;
        try
        {
            var registered = DbusEventLoop.Create(connection, time);
            if (!registered.IsSuccess)
            {
                return new(registered.Error);
            }

            loop = registered.Value;
            var client = new DbusClient(connection, loop, time);
            transferred = true;
            return new(client);
        }
        finally
        {
            if (!transferred)
            {
                try
                {
                    loop?.Dispose();
                }
                finally
                {
                    connection.Dispose();
                }
            }
        }
    }

    // The caller may dispose or modify its message after this returns. The copy
    // has a fresh native serial, including when the caller queued the same message twice.
    internal Result<DbusCall, PlatformException> Queue(DbusMessage request, TimeSpan timeout, Action<DbusMessage>? readReply = null) =>
        QueueAfter(request, timeout, TimeSpan.Zero, readReply);

    // Timeout includes the delay. A deferred call does not block later ready calls;
    // calls eligible in the same pass retain queue order.
    internal Result<DbusCall, PlatformException> QueueAfter(
        DbusMessage request, TimeSpan timeout, TimeSpan delay, Action<DbusMessage>? readReply = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(request);
        if (request.Type != 1)
        {
            throw new ArgumentException("Only method calls may be queued for a reply.", nameof(request));
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);

        if (_failure is { } failure)
        {
            return new(failure);
        }

        var copied = request.Copy();
        if (!copied.IsSuccess)
        {
            return new(copied.Error);
        }

        bool transferred = false;
        try
        {
            long now = _time.GetTimestamp();
            long deadline = AddDuration(now, timeout);
            long sendAfter = AddDuration(now, delay);
            var call = new DbusCall(copied.Value, sendAfter, deadline, readReply);
            _calls.Add(call);
            transferred = true;
            return new(call);
        }
        finally
        {
            if (!transferred)
            {
                copied.Value.Dispose();
            }
        }
    }

    private long AddDuration(long now, TimeSpan duration)
    {
        // Round positive delays up so a coarse clock cannot send before the
        // requested duration. Int128 also keeps saturation free of overflow.
        Int128 ticks = ((Int128)duration.Ticks * _time.TimestampFrequency
            + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond;
        return (long)Int128.Min(long.MaxValue, (Int128)now + ticks);
    }

    internal void Pump()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_failure is not null)
        {
            return;
        }

        Loop.ThrowCallbackFailure();
        if (!_connection.IsConnected)
        {
            Fail(new PlatformException("The desktop session bus disconnected."));
            return;
        }

        SendAndExpire();
        while (_failure is null && _connection.Pop() is { } message)
        {
            bool transferred = false;
            try
            {
                if (message.Type is 2 or 3)
                {
                    transferred = DeliverReply(message);
                }
                else if (message.Type == 4)
                {
                    Signal?.Invoke(message);
                }
                else if (message.Type == 1)
                {
                    MethodCall?.Invoke(message);
                }
            }
            finally
            {
                if (!transferred)
                {
                    message.Dispose();
                }
            }
        }
    }

    private void SendAndExpire()
    {
        long now = _time.GetTimestamp();
        int index = 0;
        while (index < _calls.Count)
        {
            DbusCall call = _calls[index];
            if (call.IsCancellationRequested || call.Deadline <= now)
            {
                _calls.RemoveAt(index);
                call.Complete(new(call.IsCancellationRequested ? new OperationCanceledException()
                    : new TimeoutException("The desktop bus service did not reply before its deadline.")));
                continue;
            }

            if (call.Request is not { } request || call.SendAfter > now)
            {
                index++;
                continue;
            }

            var sent = _connection.Send(request);
            call.ReleaseRequest();
            if (!sent.IsSuccess)
            {
                _calls.RemoveAt(index);
                call.Complete(new(sent.Error));
                continue;
            }

            uint serial = sent.Value;
            foreach (DbusCall other in _calls)
            {
                if (!ReferenceEquals(other, call) && other.Serial == serial)
                {
                    Fail(new PlatformException("The desktop bus reused an outstanding request serial."));
                    return;
                }
            }

            call.Serial = serial;
            index++;
        }
    }

    private bool DeliverReply(DbusMessage message)
    {
        for (int index = 0; index < _calls.Count; index++)
        {
            DbusCall call = _calls[index];
            if (call.Serial == 0 || call.Serial != message.ReplySerial)
            {
                continue;
            }

            if (message.Type == 2) { call.ReadReply(message); }
            _calls.RemoveAt(index);
            if (message.Type == 3)
            {
                var reader = message.Read();
                string? detail = reader.TryString(out string text) ? text : null;
                call.Complete(new(new DbusRemoteException(message.ErrorName ?? "org.freedesktop.DBus.Error.Failed", detail)));
                return false;
            }

            call.Complete(new(message));
            return true;
        }

        return false; // A late reply to a cancelled or expired request owns no continuation.
    }

    private void Fail(PlatformException failure)
    {
        _failure = failure;
        foreach (DbusCall call in _calls)
        {
            call.Complete(new(failure));
        }

        _calls.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Signal = null;
        MethodCall = null;
        Fail(new PlatformException("The desktop bus service owner was disposed."));
        try
        {
            Loop.Dispose();
        }
        finally
        {
            _connection.Dispose();
        }
    }
}
