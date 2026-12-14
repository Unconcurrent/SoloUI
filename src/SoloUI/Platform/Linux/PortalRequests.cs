using System.Globalization;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed class PortalRequests : IDisposable
{
    private readonly DbusClient _bus;
    private readonly List<PortalOperation> _operations = [];
    private DbusCall? _responses;
    private DbusCall? _owners;
    private Exception? _failure;
    private bool _responsesReady;
    private bool _ownersReady;
    private bool _started;
    private bool _disposed;

    internal PortalRequests(DbusClient bus) => _bus = bus ?? throw new ArgumentNullException(nameof(bus));

    internal Action<bool>? OwnerChanged { get; set; }

    internal void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureSubscribed();
    }

    internal static string NewToken() => "soloui_" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

    internal Result<PortalOperation, Exception> Queue(DbusMessage method, string token, IPlatformWindow? owner)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(method);
        ArgumentException.ThrowIfNullOrEmpty(token);
        foreach (char character in token)
        {
            if (!(char.IsAsciiLetterOrDigit(character) || character == '_'))
            {
                throw new ArgumentException("A portal token must be an object path element.", nameof(token));
            }
        }

        EnsureSubscribed();
        if (_failure is { } failure)
        {
            return new(failure);
        }

        var copied = method.Copy();
        if (!copied.IsSuccess)
        {
            return new(copied.Error);
        }

        bool transferred = false;
        try
        {
            string predicted = "/org/freedesktop/portal/desktop/request/" + _bus.UniqueName[1..].Replace('.', '_') + '/' + token;
            var operation = new PortalOperation(_bus, copied.Value, predicted, owner);
            _operations.Add(operation);
            transferred = true;
            return new(operation);
        }
        finally
        {
            if (!transferred)
            {
                copied.Value.Dispose();
            }
        }
    }

    internal void Pump()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        AdvanceSubscription(ref _responses, ref _responsesReady);
        AdvanceSubscription(ref _owners, ref _ownersReady);
        for (int index = 0; index < _operations.Count;)
        {
            PortalOperation operation = _operations[index];
            if (_failure is { } failure)
            {
                operation.Fail(failure);
            }

            operation.Pump(_responsesReady && _ownersReady && _failure is null);
            if (operation.Retired)
            {
                _operations.RemoveAt(index);
                operation.Dispose();
            }
            else
            {
                index++;
            }
        }
    }

    internal void CancelOwner(IPlatformWindow owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        foreach (PortalOperation operation in _operations)
        {
            if (ReferenceEquals(operation.Owner, owner))
            {
                operation.Cancel();
            }
        }
    }

    internal CleanupFailures EndOperations(PlatformException failure)
    {
        var failures = default(CleanupFailures);
        foreach (var operation in _operations)
        {
            failures.Capture((operation, failure), static state => state.operation.Fail(state.failure));
        }

        return failures;
    }

    internal void OnSignal(DbusMessage message)
    {
        if (message.IsSignal("org.freedesktop.portal.Request\0"u8, "Response\0"u8))
        {
            foreach (PortalOperation operation in _operations)
            {
                operation.OnResponse(message);
            }

            return;
        }

        if (!message.IsSignal("org.freedesktop.DBus\0"u8, "NameOwnerChanged\0"u8))
        {
            return;
        }

        var reader = message.Read();
        if (!reader.TryString(out string name) || !string.Equals(name, "org.freedesktop.portal.Desktop", StringComparison.Ordinal)
            || !reader.TryString(out string previous) || !reader.TryString(out string current) || reader.Type != 0)
        {
            return;
        }

        if (previous.Length != 0)
        {
            var failure = new PlatformException("The desktop portal owner changed during its request.");
            foreach (PortalOperation operation in _operations)
            {
                operation.Fail(failure);
            }
        }

        OwnerChanged?.Invoke(current.Length != 0);
    }

    private void EnsureSubscribed()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        // A broad Response match is deliberate: older portals may return a path
        // different from the predicted token path. Per-operation matching is exact.
        _responses = AddMatch("type='signal',sender='org.freedesktop.portal.Desktop',"
            + "interface='org.freedesktop.portal.Request',member='Response'");
        _owners = AddMatch("type='signal',sender='org.freedesktop.DBus',interface='org.freedesktop.DBus',"
            + "member='NameOwnerChanged',arg0='org.freedesktop.portal.Desktop'");
    }

    private DbusCall? AddMatch(string match)
    {
        var created = DbusMessage.CreateCall("org.freedesktop.DBus\0"u8, "/org/freedesktop/DBus\0"u8,
            "org.freedesktop.DBus\0"u8, "AddMatch\0"u8);
        if (!created.IsSuccess)
        {
            _failure ??= created.Error;
            return null;
        }

        using var request = created.Value;
        var writer = request.Append();
        if (!writer.String(match))
        {
            _failure ??= new PlatformException("The portal response subscription could not be written.");
            return null;
        }

        var queued = _bus.Queue(request, TimeSpan.FromSeconds(5));
        if (queued.IsSuccess)
        {
            return queued.Value;
        }

        _failure ??= queued.Error;
        return null;
    }

    private void AdvanceSubscription(ref DbusCall? call, ref bool ready)
    {
        if (call is null)
        {
            return;
        }

        var pending = call.Completion;
        if (pending.IsCompletedSuccessfully)
        {
            var result = pending.Result;
            call = null;
            if (result.IsSuccess)
            {
                result.Value.Dispose();
                ready = true;
            }
            else
            {
                _failure ??= result.Error;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (PortalOperation operation in _operations)
        {
            operation.Dispose();
        }

        _operations.Clear();
        AdvanceSubscription(ref _responses, ref _responsesReady);
        AdvanceSubscription(ref _owners, ref _ownersReady);
        _responses?.Cancel();
        _owners?.Cancel();
        _responses = null;
        _owners = null;
    }
}
