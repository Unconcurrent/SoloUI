namespace SoloUI.Platform.Linux;

internal sealed partial class LinuxAccessibility
{
    private bool _refreshQueued;
    private readonly HashSet<ILinuxAccessibilitySurface> _geometryChanges = [];

    internal void GeometryChanged(ILinuxAccessibilitySurface surface)
    {
        if (_disposed || _consumers.Count == 0 || !_surfaces.TryGetValue(surface, out var host)) { return; }
        _geometryChanges.Add(surface);
        Changed(host.Root.Root);
    }

    private void Changed(Control control)
    {
        if (_disposed || _refreshQueued || _consumers.Count == 0 || control.Surface?.Host is not { } host ||
            !_surfaces.ContainsValue(host)) { return; }
        _refreshQueued = true;
        host.Application.Dispatcher.Post(Refresh);
    }

    private void Refresh()
    {
        _refreshQueued = false;
        if (_disposed || _consumers.Count == 0) { return; }
        // Only references actually requested/exported to native consumers participate in the refresh.
        var nodes = _nodes.Values.ToArray();
        foreach (var node in nodes) { if (node.Key is null) { Refresh(node); } }
        foreach (var node in nodes) { if (node.Key.HasValue) { Refresh(node); } }
        _geometryChanges.Clear();
    }

    private void Refresh(AtSpiNode node)
    {
        try { if (node.Consumers > 0 && !node.Retired) { node.Refresh(_geometryChanges.Contains(node.Surface)); } }
        catch (ObjectDisposedException) { Retire(node); }
        catch (KeyNotFoundException) { Retire(node); }
    }

    internal bool SelectionDelivered(Control control, IControlRecords records) =>
        _controls.TryGetValue(control, out var cache) && cache.DeliveredSelection == Stamp(control, records);

    internal void RememberSelectionDelivery(Control control, IControlRecords records)
    {
        if (_controls.TryGetValue(control, out var cache)) { cache.DeliveredSelection = Stamp(control, records); }
    }

    private SelectionStamp Stamp(Control control, IControlRecords records) => new(control.Attachment,
        _sources.GetValue(records.SourceIdentity, _ => new(++_nextIdentity)).Value, records.Version, records.SelectionVersion);

    private readonly record struct SelectionStamp(int Attachment, int Source, int Identity, int Selection);
}
