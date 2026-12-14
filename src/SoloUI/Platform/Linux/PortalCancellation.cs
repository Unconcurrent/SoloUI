using System.Runtime.Versioning;
using System.Text;

namespace SoloUI.Platform.Linux;

// Owns one outstanding cancellation RPC at a time, including delayed retries.
[SupportedOSPlatform("linux")]
internal sealed class PortalCancellation : IDisposable
{
    private readonly DbusClient _bus;
    private readonly byte[] _path;
    private readonly PortalCloseState _state;
    private DbusCall? _call;

    internal PortalCancellation(DbusClient bus, string path)
    {
        _bus = bus;
        _path = Encoding.UTF8.GetBytes(path + '\0');
        _state = new(bus.Time);
    }

    internal bool Done => _state.Done;

    internal Result<Exception> Outcome => _state.Outcome;

    internal void Pump()
    {
        if (_call is { } call)
        {
            var pending = call.Completion;
            if (pending.IsCompletedSuccessfully)
            {
                _call = null;
                ReadResult(pending.Result);
            }
        }

        if (_state.Done || _call is not null)
        {
            return;
        }

        TimeSpan timeout = _state.Remaining();
        if (!_state.Done)
        {
            Queue(timeout);
        }
    }

    private void ReadResult(Result<DbusMessage, Exception> result)
    {
        if (!result.IsSuccess)
        {
            if (_state.Step == PortalCloseStep.Close)
            {
                _state.Closed(result.Error);
            }
            else
            {
                _state.Inspected(null, result.Error);
            }

            return;
        }

        using var reply = result.Value;
        if (_state.Step == PortalCloseStep.Close)
        {
            _state.Closed(null);
        }
        else
        {
            var reader = reply.Read();
            string? xml = reader.TryString(out string text) && reader.Type == 0 ? text : null;
            _state.Inspected(xml, null);
        }
    }

    private void Queue(TimeSpan timeout)
    {
        bool close = _state.Step == PortalCloseStep.Close;
        var created = DbusMessage.CreateCall("org.freedesktop.portal.Desktop\0"u8, _path,
            close ? "org.freedesktop.portal.Request\0"u8 : "org.freedesktop.DBus.Introspectable\0"u8,
            close ? "Close\0"u8 : "Introspect\0"u8);
        if (!created.IsSuccess)
        {
            _state.Fail(created.Error);
            return;
        }

        using var request = created.Value;
        var queued = _bus.QueueAfter(request, timeout, _state.Delay);
        if (queued.IsSuccess)
        {
            _call = queued.Value;
        }
        else
        {
            _state.Fail(queued.Error);
        }
    }

    public void Dispose()
    {
        if (_call is { } call)
        {
            var pending = call.Completion;
            if (pending.IsCompletedSuccessfully)
            {
                var result = pending.Result;
                if (result.IsSuccess)
                {
                    result.Value.Dispose();
                }
            }
            else
            {
                call.Cancel();
            }

            _call = null;
        }
    }
}
