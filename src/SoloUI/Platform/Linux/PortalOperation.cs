using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed class PortalOperation : IDisposable
{
    private readonly DbusClient _bus;
    private readonly string _predictedPath;
    private readonly TaskCompletionSource<Result<DbusMessage, Exception>> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private DbusMessage? _prepared;
    private DbusMessage? _earlyResponse;
    private DbusCall? _method;
    private PortalCancellation? _cancellation;
    private string? _path;
    private bool _cancelled;
    private bool _done;
    private bool _disposed;

    internal PortalOperation(DbusClient bus, DbusMessage prepared, string predictedPath, IPlatformWindow? owner)
    {
        _bus = bus;
        _prepared = prepared;
        _predictedPath = predictedPath;
        Owner = owner;
    }

    internal IPlatformWindow? Owner { get; }

    internal bool Retired => _done && _method is null && _cancellation is null;

    internal ValueTask<Result<DbusMessage, Exception>> Completion => new(_completion.Task);

    internal void Cancel() => _cancelled = true;

    internal void Pump(bool mayStart)
    {
        if (_prepared is { } prepared && !_done)
        {
            if (_cancelled)
            {
                Fail(new OperationCanceledException());
            }
            else if (mayStart)
            {
                var queued = _bus.Queue(prepared, TimeSpan.FromSeconds(30));
                prepared.Dispose();
                _prepared = null;
                if (queued.IsSuccess)
                {
                    _method = queued.Value;
                }
                else
                {
                    Fail(queued.Error);
                }
            }
        }

        ReadHandle();
        if (!_done && _cancelled && _path is { } path)
        {
            _cancellation ??= new(_bus, path);
            _cancellation.Pump();
            if (_cancellation.Done)
            {
                var outcome = _cancellation.Outcome;
                Fail(outcome.IsSuccess ? new OperationCanceledException() : outcome.Error);
            }
        }
    }

    // Called from the central borrowed-signal route. Refresh the completed
    // method first, so even an older, different handle is matched immediately.
    internal void OnResponse(DbusMessage message)
    {
        ReadHandle();
        if (_done || !string.Equals(message.Path, _path ?? _predictedPath, StringComparison.Ordinal))
        {
            return;
        }

        if (_path is null)
        {
            if (_earlyResponse is null)
            {
                var copy = message.Copy();
                if (copy.IsSuccess)
                {
                    _earlyResponse = copy.Value;
                }
                else
                {
                    Fail(copy.Error);
                }
            }

            return;
        }

        CompleteResponse(message);
    }

    private void ReadHandle()
    {
        if (!TryResult(_method, out var method))
        {
            return;
        }

        _method = null;
        if (!method.IsSuccess)
        {
            Fail(method.Error);
            return;
        }

        using var reply = method.Value;
        var reader = reply.Read();
        if (reader.Type != 'o' || !reader.TryString(out string path) || reader.Type != 0)
        {
            Fail(new PlatformException("The portal did not return a request object path."));
            return;
        }

        _path = path;
        if (_earlyResponse is { } early)
        {
            _earlyResponse = null;
            using (early)
            {
                if (string.Equals(early.Path, path, StringComparison.Ordinal))
                {
                    CompleteResponse(early);
                }
            }
        }
    }

    private void CompleteResponse(DbusMessage message)
    {
        var reader = message.Read();
        if (!reader.TryUInt32(out uint response) || reader.Type != 'a'
            || !reader.TryContainer(out _) || reader.Type != 0)
        {
            Fail(new PlatformException("The portal returned an invalid response signature."));
            return;
        }

        if (_cancelled || response == 1)
        {
            Fail(new OperationCanceledException());
            return;
        }

        if (response != 0)
        {
            Fail(new PlatformException("The portal did not carry out the request."));
            return;
        }

        var copied = message.Copy();
        if (!copied.IsSuccess)
        {
            Fail(copied.Error);
            return;
        }

        _done = true;
        _cancellation?.Dispose();
        _cancellation = null;
        _completion.SetResult(new(copied.Value));
    }

    internal void Fail(Exception error)
    {
        if (_done)
        {
            return;
        }

        _done = true;
        _cancellation?.Dispose();
        _cancellation = null;
        _prepared?.Dispose();
        _prepared = null;
        _earlyResponse?.Dispose();
        _earlyResponse = null;
        _completion.SetResult(new(error));
    }

    private static bool TryResult(DbusCall? call, out Result<DbusMessage, Exception> result)
    {
        if (call is not null)
        {
            var pending = call.Completion;
            if (pending.IsCompletedSuccessfully)
            {
                result = pending.Result;
                return true;
            }
        }

        result = default;
        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Fail(new PlatformException("The portal request owner was disposed."));
        ReleaseCall(_method);
        _method = null;
    }

    private static void ReleaseCall(DbusCall? call)
    {
        if (TryResult(call, out var result) && result.IsSuccess)
        {
            result.Value.Dispose();
        }
        else
        {
            call?.Cancel();
        }
    }
}
