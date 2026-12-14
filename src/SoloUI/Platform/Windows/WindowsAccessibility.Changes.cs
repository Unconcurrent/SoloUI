namespace SoloUI.Platform.Windows;

internal sealed partial class WindowsAccessibility
{
    private bool _refreshQueued;

    private void Changed(Control control)
    {
        if (_retired || _refreshQueued || _references == 0 || control.Surface?.Host != Host) { return; }
        _refreshQueued = true;
        Host.Application.Dispatcher.Post(Refresh);
    }

    private void Refresh()
    {
        _refreshQueued = false;
        if (_retired || _references == 0) { return; }
        // Bounded by native references requested by clients; never walk or copy the application/virtual record tree.
        var live = _live.ToArray();
        // Containers deliver indexed selection deltas first. Retained rows supply only deltas not already delivered.
        foreach (var node in live)
        {
            if (node.Key is null) { Host.Application.Boundary.Run(new PostedWork(node.RefreshDescription)); }
        }
        foreach (var node in live)
        {
            if (node.Key is not null) { Host.Application.Boundary.Run(new PostedWork(node.RefreshDescription)); }
        }
    }
}
