using System.Drawing;

namespace SoloUI.Platform;

// The work area is in logical coordinates of the outer surface. A viewport can
// start well below (0,0) when an application embeds a tall scrolling document.
internal sealed class HostedWindows
{
    private readonly List<HostedWindow> _order = [];
    private RectangleF _viewport;
    internal RectangleF Viewport => _viewport;
    internal IReadOnlyList<HostedWindow> Order => _order;
    internal HostedWindow? Top => _order.LastOrDefault(static item => item.Visible && !item.Blocked);
    internal const int ShelfHeight = 34;

    internal void Resize(RectangleF viewport)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0 || _viewport == viewport) { return; }
        _viewport = viewport;
        Arrange();
    }

    internal void Show(HostedWindow item)
    {
        _order.Add(item);
        Arrange();
        item.Peer.Stack(_order.Count - 1);
    }

    internal void Remove(HostedWindow item)
    {
        if (!_order.Remove(item)) { return; }
        Arrange();
    }

    internal void Activate(HostedWindow item)
    {
        if (!item.Visible || _order.Count == 0 || _order[^1] == item || !_order.Contains(item)) { return; }
        var root = item;
        while (root.Owner is { } parent) { root = parent; }
        // Keep a family together and preserve sibling order except for the activated branch.
        for (HostedWindow? branch = root; branch is not null;)
        {
            Raise(branch);
            if (branch == item) { break; }
            var next = item;
            while (next.Owner is { } ancestor && ancestor != branch) { next = ancestor; }
            branch = next;
        }
        for (var index = 0; index < _order.Count; index++) { _order[index].Peer.Stack(index); }
    }

    private void Raise(HostedWindow branch)
    {
        for (int i = 0, remaining = _order.Count; remaining > 0; remaining--)
        {
            var entry = _order[i];
            if (!entry.BelongsTo(branch)) { i++; continue; }
            _order.RemoveAt(i);
            _order.Add(entry);
        }
    }

    internal void Arrange()
    {
        if (_viewport.IsEmpty) { return; }
        var area = _viewport;
        if (_order.Exists(static item => item.OnShelf)) { area.Height = Math.Max(1, area.Height - ShelfHeight); }
        int slot = 0;
        for (int index = 0; index < _order.Count; index++)
        {
            var item = _order[index];
            item.Arrange(area, item.OnShelf ? slot++ : -1, index);
        }
    }
}

internal interface IHostedWindowPeer
{
    void Place(HostedWindow item, int shelfIndex);
    void Stack(int index);
    void SelectWindow();
}
