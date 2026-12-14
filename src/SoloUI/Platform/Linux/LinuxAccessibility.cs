using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;

namespace SoloUI.Platform.Linux;

// The native routing table holds exported references, never a copy of the control or record hierarchy.
[SupportedOSPlatform("linux")]
internal sealed partial class LinuxAccessibility(ILinuxDesktop desktop, LinuxBusPoll poll) : IDisposable
{
    internal const string RootPath = "/org/a11y/atspi/accessible/root";
    internal const string NullPath = "/org/a11y/atspi/null";
    private readonly Dictionary<ILinuxAccessibilitySurface, WindowHost> _surfaces = [];
    private readonly ConditionalWeakTable<Control, NodeCache> _controls = new();
    private readonly ConditionalWeakTable<object, SourceId> _sources = new();
    private readonly Dictionary<int, WeakReference<Control>> _controlReferences = [];
    private readonly Dictionary<string, AtSpiNode> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Consumer> _consumers = new(StringComparer.Ordinal);
    private DbusClient? _session;
    private DbusClient? _bus;
    private Consumer? _requestConsumer;
    private int _nextIdentity;
    private bool _disposed;

    internal string BusName => _bus?.UniqueName ?? string.Empty;
    internal string RegistryName { get; private set; } = string.Empty;
    internal string RegistryPath { get; private set; } = NullPath;
    internal int ApplicationId { get; set; }
    internal IEnumerable<AtSpiNode> ExportedNodes => _nodes.Values;
    internal int WindowCount => _surfaces.Count;

    internal void Register(ILinuxAccessibilitySurface surface)
    {
        if (_disposed || surface.AccessibilityHost is not { } host) { return; }
        _surfaces.Add(surface, host);
        if (_surfaces.Count == 1) { _retryAt = long.MinValue; }
        if (_registered) { RootChildChanged(Node(surface, host.Root.Root), "add", WindowIndex(surface)); }
    }

    internal void Unregister(ILinuxAccessibilitySurface surface)
    {
        if (!_surfaces.TryGetValue(surface, out var host)) { return; }
        if (_registered) { RootChildChanged(Node(surface, host.Root.Root), "remove", WindowIndex(surface)); }
        _surfaces.Remove(surface);
        _geometryChanges.Remove(surface);
        // Bounded by exported native references, not the control/virtual-record tree.
        foreach (var node in _nodes.Values.Where(node => node.Host == host).ToArray()) { Retire(node); }
        if (_surfaces.Count == 0) { CloseTransport(closeSession: true); }
    }

    internal AtSpiNode Node(ILinuxAccessibilitySurface surface, Control control, long? key = null)
    {
        var host = surface.AccessibilityHost ?? throw new ObjectDisposedException(nameof(surface));
        host.Application.ThrowIfNotOwningThread();
        var cache = _controls.GetValue(control, _ => new(++_nextIdentity));
        if (!_controlReferences.ContainsKey(cache.Id)) { _controlReferences.Add(cache.Id, new(control)); }
        var records = key.HasValue ? control.Describe().Records : null;
        var identity = new NodeIdentity(control.Attachment,
            records is null ? 0 : _sources.GetValue(records.SourceIdentity, _ => new(++_nextIdentity)).Value,
            records?.Version ?? 0, key);
        string prefix = string.Create(CultureInfo.InvariantCulture,
            $"/org/a11y/atspi/accessible/c{unchecked((uint)cache.Id):x}_a{unchecked((uint)identity.Attachment):x}");
        string path = prefix + string.Create(CultureInfo.InvariantCulture,
            $"_s{unchecked((uint)identity.Source):x}_v{unchecked((uint)identity.Version):x}");
        if (key is { } record) { path += "_k" + unchecked((ulong)record).ToString("x", CultureInfo.InvariantCulture); }
        return _nodes.TryGetValue(path, out var existing) ? existing : new(this, surface, host, control, identity, path);
    }

    internal AtSpiNode? WindowAt(int index)
    {
        if (index < 0) { return null; }
        foreach (var pair in _surfaces)
        {
            if (index-- == 0) { return Node(pair.Key, pair.Value.Root.Root); }
        }
        return null;
    }

    internal int WindowIndex(ILinuxAccessibilitySurface surface)
    {
        int index = 0;
        foreach (var current in _surfaces.Keys) { if (current == surface) { return index; } index++; }
        return -1;
    }

    internal AtSpiNode? Find(string? path)
    {
        if (path is null) { return null; }
        if (_nodes.TryGetValue(path, out var known)) { return known; }
        const string prefix = "/org/a11y/atspi/accessible/c";
        if (!path.StartsWith(prefix, StringComparison.Ordinal)) { return null; }
        var identity = path.AsSpan(prefix.Length);
        int end = identity.IndexOf('_');
        if (end < 0 || !uint.TryParse(identity[..end], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint id) ||
            !_controlReferences.TryGetValue(unchecked((int)id), out var weak) || !weak.TryGetTarget(out var control) ||
            control.IsDisposingOrDisposed || control.Surface?.Host is not { } host) { return null; }
        long? key = null;
        int record = identity.IndexOf("_k", StringComparison.Ordinal);
        if (record >= 0)
        {
            if (!ulong.TryParse(identity[(record + 2)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong parsed))
            { return null; }
            key = unchecked((long)parsed);
        }
        foreach (var pair in _surfaces)
        {
            if (pair.Value != host) { continue; }
            var node = Node(pair.Key, control, key);
            return node.Path == path ? node : null;
        }
        return null;
    }

    internal bool MatchesSource(object source, int identity) => _sources.TryGetValue(source, out var known) && known.Value == identity;

    internal void Export(AtSpiNode node)
    {
        _nodes.TryAdd(node.Path, node);
        if (_requestConsumer is { } consumer && consumer.Nodes.Add(node))
        {
            if (node.Consumers++ == 0) { node.Remember(); }
        }
        ReconcileObservation();
    }

    internal void Retire(AtSpiNode node)
    {
        if (node.Retired) { return; }
        node.Retired = true;
        if (node.PreviousParent is { } parentPath && _nodes.TryGetValue(parentPath, out var parent))
        { ChildChanged(parent, node, "remove", node.PreviousIndex); }
        StateChanged(node, "defunct", true);
        RemoveCache(node);
        _nodes.Remove(node.Path);
        foreach (var consumer in _consumers.Values) { consumer.Nodes.Remove(node); }
        node.Consumers = 0;
        if (node.Control.IsDisposingOrDisposed || node.Control.Surface is null)
        {
            if (_controls.TryGetValue(node.Control, out var cache)) { _controlReferences.Remove(cache.Id); }
        }
        ReconcileObservation();
    }

    internal bool Send(DbusMessage message) => _bus?.Send(message) == true;

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        CloseTransport(closeSession: true);
        _surfaces.Clear();
    }

    internal readonly record struct NodeIdentity(int Attachment, int Source, int Version, long? Key);
    private sealed record SourceId(int Value);
    private sealed class NodeCache(int id)
    {
        internal int Id { get; } = id;
        internal SelectionStamp? DeliveredSelection { get; set; }
    }
}
