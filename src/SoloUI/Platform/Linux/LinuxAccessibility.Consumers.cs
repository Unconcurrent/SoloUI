namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxAccessibility
{
    private readonly Dictionary<Application, IDisposable> _observations = [];

    private Consumer? ConsumerFor(string? name)
    {
        if (string.IsNullOrEmpty(name) || name[0] != ':' || name == RegistryName) { return null; }
        if (_consumers.TryGetValue(name, out var existing)) { return existing; }
        var consumer = new Consumer();
        _consumers.Add(name, consumer);
        return consumer;
    }

    private void ReconcileObservation()
    {
        if (!_consumers.Values.Any(consumer => consumer.Application || consumer.Nodes.Count > 0 || consumer.Subscriptions.Count > 0))
        { EndObservation(); return; }
        foreach (var host in _surfaces.Values)
        {
            if (_observations.ContainsKey(host.Application)) { continue; }
            host.Application.DescriptionChanged += Changed;
            _observations.Add(host.Application, host.Application.ObserveDescriptions());
        }
    }

    private void DropConsumer(string name)
    {
        if (!_consumers.Remove(name, out var consumer)) { return; }
        foreach (var node in consumer.Nodes)
        {
            if (--node.Consumers == 0) { _nodes.Remove(node.Path); }
        }
        consumer.Dispose();
        ReconcileObservation();
    }

    private void EndObservation()
    {
        foreach (var pair in _observations)
        {
            pair.Key.DescriptionChanged -= Changed;
            pair.Value.Dispose();
        }
        _observations.Clear();
    }

    private void Subscribe(string name, string kind, bool add)
    {
        if (add) { ConsumerFor(name)?.Subscriptions.Add(kind); }
        else if (_consumers.TryGetValue(name, out var consumer)) { consumer.Subscriptions.Remove(kind); }
        ReconcileObservation();
    }

    private void Signal(DbusMessage message)
    {
        var reader = message.Read();
        if (message.Sender == "org.freedesktop.DBus" &&
            message.IsSignal("org.freedesktop.DBus\0"u8, "NameOwnerChanged\0"u8) &&
            reader.TryString(out string name) && reader.TryString(out string before) && reader.TryString(out string after))
        {
            if (name == "org.a11y.atspi.Registry" && before.Length > 0) { _registryLost = true; }
            else if (name.StartsWith(':') && before.Length > 0 && after.Length == 0) { DropConsumer(name); }
        }
        else if (message.Sender == RegistryName && message.Interface == "org.a11y.atspi.Registry" &&
            reader.TryString(out string peer) && reader.TryString(out string kind))
        {
            if (message.Member == "EventListenerRegistered") { Subscribe(peer, kind, add: true); }
            else if (message.Member == "EventListenerDeregistered") { Subscribe(peer, kind, add: false); }
        }
    }

    private sealed class Consumer : IDisposable
    {
        internal bool Application { get; set; }
        internal HashSet<AtSpiNode> Nodes { get; } = [];
        internal HashSet<string> Subscriptions { get; } = new(StringComparer.Ordinal);
        public void Dispose() { Nodes.Clear(); Subscriptions.Clear(); }
    }
}
