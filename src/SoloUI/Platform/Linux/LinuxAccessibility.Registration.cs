namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxAccessibility
{
    private enum RegistrationStep { Address, Hello, Owners, Listeners, Embed, RegisteredEvents }
    private DbusCall? _pending;
    private ValueTask<Result<DbusMessage, Exception>> _pendingCompletion;
    private RegistrationStep _step;
    private long _retryAt = long.MinValue;
    private int _retrySeconds = 1;
    private bool _registered;
    private bool _registryLost;

    internal long Deadline => _disposed || _surfaces.Count == 0 || _pending is not null || _registered
        ? long.MaxValue : _retryAt;

    internal void Pump()
    {
        if (_disposed || _surfaces.Count == 0) { return; }
        if (_session is { Failure: not null } || _bus is { Failure: not null } || _registryLost)
        { Retry(); }
        var completion = _pendingCompletion;
        if (_pending is not null && completion.IsCompletedSuccessfully)
        {
            var completed = completion.Result;
            _pending = null;
            _pendingCompletion = default;
            if (!completed.IsSuccess) { Retry(); }
            else
            {
                using var reply = completed.Value;
                if (!CompleteStep(reply)) { Retry(); }
            }
        }
        if (_pending is not null || _registered || desktop.Time.GetTimestamp() < _retryAt) { return; }
        if (_session is null)
        {
            var session = DbusClient.CreateSession(desktop.Time);
            if (!session.IsSuccess) { Retry(); return; }
            _session = session.Value;
            poll.Add(_session);
        }
        if (!Queue(_session, RegistrationStep.Address, "org.a11y.Bus", "/org/a11y/bus", "org.a11y.Bus", "GetAddress"))
        { Retry(); }
    }

    private bool CompleteStep(DbusMessage reply)
    {
        var reader = reply.Read();
        switch (_step)
        {
            case RegistrationStep.Address:
                if (!reader.TryString(out string address) || address.Length == 0) { return false; }
                var opened = DbusClient.OpenAddress(address, desktop.Time);
                if (!opened.IsSuccess) { return false; }
                _bus = opened.Value;
                poll.Add(_bus);
                _bus.MethodCall = Handle;
                _bus.Signal = Signal;
                return Queue(_bus, RegistrationStep.Hello, "org.freedesktop.DBus", "/org/freedesktop/DBus",
                    "org.freedesktop.DBus", "Hello");
            case RegistrationStep.Hello:
                return reader.TryString(out string name) && _bus?.SetUniqueName(name) == true &&
                    Watch(RegistrationStep.Owners, "type='signal',sender='org.freedesktop.DBus',interface='org.freedesktop.DBus'," +
                        "member='NameOwnerChanged'");
            case RegistrationStep.Owners:
                return Watch(RegistrationStep.Listeners, "type='signal',interface='org.a11y.atspi.Registry'");
            case RegistrationStep.Listeners:
                return _bus is { } bus && Queue(bus, RegistrationStep.Embed, "org.a11y.atspi.Registry", RootPath,
                    "org.a11y.atspi.Socket", "Embed", ReferenceSelf);
            case RegistrationStep.Embed:
                if (!reader.TryContainer(out var reference) || !reference.TryString(out string registry) ||
                    !reference.TryString(out string path)) { return false; }
                RegistryName = registry;
                RegistryPath = path;
                return _bus is { } current && Queue(current, RegistrationStep.RegisteredEvents,
                    "org.a11y.atspi.Registry", "/org/a11y/atspi/registry", "org.a11y.atspi.Registry", "GetRegisteredEvents");
            case RegistrationStep.RegisteredEvents:
                if (!reader.TryContainer(out var events)) { return false; }
                while (events.TryContainer(out var entry))
                {
                    if (!entry.TryString(out string peer) || !entry.TryString(out string kind)) { return false; }
                    Subscribe(peer, kind, add: true);
                }
                _registered = true;
                _retrySeconds = 1;
                return true;
            default: return false;
        }
    }

    private delegate bool WriteRequest(ref DbusWriter writer);

    private bool Queue(DbusClient bus, RegistrationStep step, string destination, string path, string contract,
        string method, WriteRequest? write = null)
    {
        var made = DbusMessage.CreateCall(System.Text.Encoding.UTF8.GetBytes(destination + '\0'),
            System.Text.Encoding.UTF8.GetBytes(path + '\0'), System.Text.Encoding.UTF8.GetBytes(contract + '\0'),
            System.Text.Encoding.UTF8.GetBytes(method + '\0'));
        if (!made.IsSuccess) { return false; }
        using var message = made.Value;
        var writer = message.Append();
        if (write is not null && !write(ref writer)) { return false; }
        var queued = bus.Queue(message, TimeSpan.FromSeconds(3));
        if (!queued.IsSuccess) { return false; }
        _pending = queued.Value;
        _pendingCompletion = queued.Value.Completion;
        _step = step;
        return true;
    }

    private bool Watch(RegistrationStep step, string match) => _bus is { } bus &&
        Queue(bus, step, "org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "AddMatch",
            (ref DbusWriter writer) => writer.String(match));

    private bool ReferenceSelf(ref DbusWriter writer) => AtSpiWire.Reference(ref writer, BusName, RootPath);

    private void Retry()
    {
        CloseTransport(closeSession: true);
        _retryAt = (long)Int128.Min(long.MaxValue - 1,
            (Int128)desktop.Time.GetTimestamp() + (Int128)desktop.Time.TimestampFrequency * _retrySeconds);
        _retrySeconds = Math.Min(30, _retrySeconds * 2);
    }

    private void CloseTransport(bool closeSession)
    {
        var completion = _pendingCompletion;
        if (_pending is not null && completion.IsCompletedSuccessfully)
        {
            var completed = completion.Result;
            if (completed.IsSuccess) { completed.Value.Dispose(); }
        }
        else { _pending?.Cancel(); }
        _pending = null;
        _pendingCompletion = default;
        _registered = _registryLost = false;
        _geometryChanges.Clear();
        foreach (var consumer in _consumers.Values) { consumer.Dispose(); }
        _consumers.Clear();
        EndObservation();
        foreach (var node in _nodes.Values) { node.Consumers = 0; }
        _nodes.Clear();
        _controlReferences.Clear();
        if (_bus is { } bus) { _bus = null; poll.Remove(bus); bus.Dispose(); }
        if (closeSession && _session is { } session) { _session = null; poll.Remove(session); session.Dispose(); }
        RegistryName = string.Empty;
        RegistryPath = NullPath;
    }
}
