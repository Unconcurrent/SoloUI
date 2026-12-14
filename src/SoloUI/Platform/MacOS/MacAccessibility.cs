using System.Runtime.CompilerServices;

namespace SoloUI.Platform.MacOS;

// AppKit supplies no remote-client release handshake. A queried host keeps requested identities until UI retirement.
// See NSObject.accessibilityNotifiesWhenDestroyed: per-request autoreleased proxies lose their observers.
internal sealed class MacAccessibility(MacSurface surface, WindowHost host) : IDisposable
{
    private readonly Dictionary<Identity, MacAccessibleNode> _nodes = [];
    private readonly ConditionalWeakTable<object, SourceIdentity> _sources = new();
    private int _nextSource;
    private IDisposable? _observation;
    private bool _refreshQueued;
    private bool _retired;

    internal MacSurface Surface => surface;
    internal WindowHost Host => host;
    internal bool Retired => _retired || host.IsRetiring;
    internal int Count => _nodes.Count;

    internal MacAccessibleNode Node(Control control, long? key = null, RecordColumn? column = null)
    {
        host.Application.ThrowIfNotOwningThread();
        ObjectDisposedException.ThrowIf(Retired, this);
        if (_observation is null)
        {
            _observation = host.Application.ObserveDescriptions();
            host.Application.DescriptionChanged += Changed;
        }
        var expected = MacAccessibleNode.RelationshipRevision(control);
        var records = key.HasValue ? control.Describe().Records : null;
        int membership = records is IControlOutline outline && key is { } row ? outline.Disclosure(row).Membership : 0;
        var identity = new Identity(control, control.Attachment, records is null ? 0 : SourceId(records.SourceIdentity),
            records?.Version ?? 0, Binding(records), key, column, membership);
        if (expected != MacAccessibleNode.RelationshipRevision(control)) { throw new KeyNotFoundException(); }
        if (_nodes.TryGetValue(identity, out var known)) { return known; }
        var node = new MacAccessibleNode(this, identity);
        _nodes.Add(identity, node);
        return node;
    }

    internal nint Focused()
    {
        var control = host.Root.FocusedControl;
        if (control is not { HasKeyboardFocus: true }) { return 0; }
        var records = control.Describe().Records;
        return Node(control, records?.FocusedKey).Handle;
    }

    internal nint Hit(MacPoint point)
    {
        var origin = surface.ContentOnScreen;
        var local = new System.Drawing.PointF((float)(point.X - origin.Origin.X),
            (float)(origin.Origin.Y + origin.Size.Height - point.Y));
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y)) { return 0; }
        var control = host.Root.Router.HitTestWithin(host.Root.Root, local);
        if (control is null) { return Node(host.Root.Root).Handle; }
        var expected = MacAccessibleNode.RelationshipRevision(control);
        var records = control.Describe().Records;
        var key = records?.HitTest(local);
        var column = (records as IControlTable)?.HitColumn(local);
        if (expected != MacAccessibleNode.RelationshipRevision(control)) { return 0; }
        return Node(control, key, column).Handle;
    }

    private void Changed(Control control) => QueueRefresh();

    internal void QueueRefresh()
    {
        if (Retired || _observation is null || _refreshQueued) { return; }
        _refreshQueued = true;
        host.Application.Dispatcher.Post(Refresh);
    }

    private void Refresh()
    {
        _refreshQueued = false;
        if (Retired) { return; }
        // Only exported identities are visited. No traversal of the control tree or virtual source.
        var layouts = new HashSet<MacAccessibleNode>();
        foreach (var node in _nodes.Values.OrderByDescending(static node => node.IsCell).ToArray())
        {
            if (node.TryDescribe(out var description, out bool orderChanged)) { node.Refresh(description, layouts); }
            // An interrupted read cannot establish key removal. Keep the last published facts for the next comparison.
            else if (orderChanged) { QueueRefresh(); }
            else
            {
                _nodes.Remove(node.Identity);
                node.Retire();
            }
        }
        foreach (var node in layouts)
        { if (node.TryDescribe(out _)) { MacAccessibilityNative.Notify(node.Handle, "AXLayoutChanged"); } }
    }

    internal MacAccessibleNode? ExistingParent(MacAccessibleNode node)
    {
        if (node.IsCell) { return _nodes.GetValueOrDefault(node.Identity with { Column = null }); }
        var parent = node.IsControl ? node.Control.Parent : node.Control;
        return parent is not null && _nodes.TryGetValue(new(parent, parent.Attachment, 0, 0, 0, null), out var known) ? known : null;
    }

    public void Dispose()
    {
        if (_retired) { return; }
        _retired = true;
        host.Application.DescriptionChanged -= Changed;
        // Retire requested descendants before their ancestors while their existing identity relationships still exist.
        foreach (var node in _nodes.Values.OrderByDescending(static node => node.RetirementDepth)) { node.Retire(); }
        _nodes.Clear();
        _observation?.Dispose();
        _observation = null;
    }

    internal int SourceId(object source) => _sources.GetValue(source, _ => new(++_nextSource)).Id;

    internal static int Binding(IControlRecords? records) =>
        records is IControlRecordSelection owner ? owner.Revision.Binding : 0;

    internal readonly record struct Identity(Control Control, int Attachment, int Source, int Version, int Binding,
        long? Key, RecordColumn? Column = null, int Membership = 0);
    private sealed record SourceIdentity(int Id);
}
