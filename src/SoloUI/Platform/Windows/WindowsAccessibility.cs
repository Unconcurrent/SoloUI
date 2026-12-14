using System.Runtime.CompilerServices;

namespace SoloUI.Platform.Windows;

// Native providers retain references, not a second hierarchy. Every lookup uses the live description and control tree.
internal sealed partial class WindowsAccessibility(WindowsSurface surface, WindowHost host) : IDisposable
{
    private readonly ConditionalWeakTable<Control, ControlProviders> _providers = new();
    private readonly ConditionalWeakTable<object, SourceIdentity> _sources = new();
    private readonly HashSet<WindowsAccessibleNode> _live = [];
    private IDisposable? _observation;
    private int _nextId;
    private int _references;
    private volatile bool _retired;
    private WindowsAccessibleNode? _root;
    private nint _hostProvider;

    internal nint WindowHandle { get; } = surface.Handle;

    internal object Gate { get; } = new();
    internal WindowsSurface Surface => surface;
    internal WindowHost Host => host;
    internal bool Retired => _retired;

    internal WindowsAccessibleNode Node(Control control, long? key = null)
    {
        host.Application.ThrowIfNotOwningThread();
        bool root = key is null && ReferenceEquals(control, host.Root.Root);
        if (root && _root is { } knownRoot) { return knownRoot; }
        var cache = _providers.GetValue(control, _ => new(++_nextId));
        var records = key.HasValue ? control.Describe().Records : null;
        var identity = new RecordIdentity(control.Attachment, records is null ? 0 : SourceId(records.SourceIdentity),
            records?.Version ?? 0, key);
        if (cache.Nodes.TryGetValue(identity, out var weak) && weak.TryGetTarget(out var existing)) { return existing; }
        var node = new WindowsAccessibleNode(this, control, cache.Id, identity);
        cache.Nodes[identity] = new(node);
        if (root) { _root = node; }
        return node;
    }

    internal int SourceId(object source) => _sources.GetValue(source, _ => new(++_nextId)).Id;

    internal T Read<T>(Func<T> read)
    {
        host.Application.ThrowIfNotOwningThread();
        ObjectDisposedException.ThrowIf(_retired || host.IsRetiring, this);
        return read();
    }

    internal void Retain(WindowsAccessibleNode node)
    {
        host.Application.ThrowIfNotOwningThread();
        if (_hostProvider == 0) { _hostProvider = WindowsAutomationCom.HostProviderForWindow(WindowHandle); }
        _live.Add(node);
        if (_references++ == 0 && !_retired && !host.IsRetiring)
        {
            host.Application.DescriptionChanged += Changed;
            _observation = host.Application.ObserveDescriptions();
        }
    }

    internal void Release(WindowsAccessibleNode node)
    {
        if (_retired) { lock (Gate) { _references--; } return; }
        if (host.Application.Dispatcher.CheckAccess()) { ReleaseCore(node); }
        else
        {
            try { host.Application.Dispatcher.Post(() => Release(node)); }
            catch (InvalidOperationException) when (_retired) { lock (Gate) { _references--; } }
        }
    }

    private void ReleaseCore(WindowsAccessibleNode node)
    {
        if (!node.HasNativeReference)
        {
            _live.Remove(node);
            if (_providers.TryGetValue(node.Control, out var cache) && cache.Nodes.TryGetValue(node.Identity, out var weak) &&
                weak.TryGetTarget(out var current) && ReferenceEquals(current, node)) { cache.Nodes.Remove(node.Identity); }
        }
        if (--_references == 0)
        {
            host.Application.DescriptionChanged -= Changed;
            _observation?.Dispose();
            _observation = null;
            ReleaseHostProvider();
        }
    }

    internal nint ExportHostProvider()
    {
        if (_hostProvider == 0) { _hostProvider = WindowsAutomationCom.HostProviderForWindow(WindowHandle); }
        WindowsCom.AddReference(_hostProvider);
        return _hostProvider;
    }

    internal void ReleaseHostProvider()
    {
        nint provider = _hostProvider;
        _hostProvider = 0;
        WindowsCom.Release(provider);
    }

    public void Dispose()
    {
        if (_retired) { return; }
        _retired = true;
        host.Application.DescriptionChanged -= Changed;
        _observation?.Dispose();
        _observation = null;
        foreach (var node in _live.ToArray()) { node.Disconnect(); }
        _live.Clear();
        surface.RetireAccessibilityHost(this);
    }

    internal readonly record struct RecordIdentity(int Attachment, int Source, int Version, long? Key);
    private sealed record SourceIdentity(int Id);
    private sealed class ControlProviders(int id)
    {
        internal int Id { get; } = id;
        internal Dictionary<RecordIdentity, WeakReference<WindowsAccessibleNode>> Nodes { get; } = [];
        internal SelectionNotification? Selection { get; set; }
    }
}
