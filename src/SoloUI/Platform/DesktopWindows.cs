using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Platform;

internal sealed class DesktopWindows(WindowHost root)
{
    private DesktopChild? _active;
    private DesktopChild? _hover;
    private readonly Dictionary<TouchKey, DesktopChild> _contacts = [];
    internal WindowHost Root => root;
    internal IPlatformWindow Native => root.Surface ?? throw new InvalidOperationException("The desktop has closed.");
    internal HostedWindows Workspace { get; } = new();
    internal DesktopChild? Capture { get; set; }
    internal WindowHost? Active => _active?.Host;

    internal void Resize()
    {
        var size = root.Configuration.Size;
        var client = root.Window?.ClientContentBounds ?? default;
        if (client.IsEmpty || client.Right > size.Width || client.Bottom > size.Height) { client = new(PointF.Empty, size); }
        Workspace.Resize(client);
    }

    internal void Fit(RectangleF area) => Workspace.Resize(area);

    internal void Damage(RectangleF bounds)
    {
        if (!root.IsRetiring && !bounds.IsEmpty) { root.Window?.InvalidateRegion(bounds); }
    }

    internal bool Overlaps(Rectangle bounds, float scale)
    {
        var local = new RectangleF(bounds.X / scale, bounds.Y / scale, bounds.Width / scale, bounds.Height / scale);
        foreach (var item in Workspace.Order)
        {
            if (item.Visible && item.Bounds.IntersectsWith(local) ||
                item.OnShelf && item.Peer is DesktopChild child && child.Shelf.IntersectsWith(local)) { return true; }
        }
        return false;
    }

    internal void Paint(Canvas canvas, float scale, DamageRegion damage)
    {
        if (Workspace.Order.Count == 0) { return; }
        canvas.BeginPaint(Point.Empty, scale, damage.Rectangles);
        try
        {
            foreach (var item in Workspace.Order)
            {
                if (!item.Visible || item.Peer is not DesktopChild child || child.Host.Frame.Image is not { } image) { continue; }
                canvas.DrawImage(image, item.Bounds);
                canvas.DrawRectangle(RectangleF.Inflate(item.Bounds, -0.5f, -0.5f), Color.FromArgb(108, 128, 153));
            }
            canvas.EndPaint();
        }
        finally { canvas.AbortPaint(); }
    }

    internal void Select(DesktopChild? child)
    {
        if (_active == child || root.IsRetiring) { return; }
        var previous = _active;
        _active = child;
        if (previous is null) { root.ActivationTransferred(child ?? Native); }
        else { previous.Host.ActivationTransferred(child ?? Native); }
        if (child is null) { root.ActivationChanged(true); }
        else
        {
            Workspace.Activate(child.Item);
            child.Host.ActivationChanged(true);
        }
    }

    internal void Remove(DesktopChild child)
    {
        if (_hover == child) { _hover = null; }
        if (Capture == child) { Capture = null; Native.SetPointerCapture(false); }
        foreach (var key in _contacts.Where(pair => pair.Value == child).Select(pair => pair.Key).ToArray()) { _contacts.Remove(key); }
        if (_active == child) { Select(Workspace.Top?.Peer as DesktopChild); }
    }

    internal void LostCapture()
    {
        var previous = Capture;
        Capture = null;
        previous?.Host.PointerCaptureLost();
    }

    private DesktopChild? Hit(PointF point)
    {
        var order = Workspace.Order;
        for (int index = order.Count - 1; index >= 0; index--)
        {
            var item = order[index];
            if (item.Visible && item.Bounds.Contains(point)) { return (DesktopChild)item.Peer; }
        }
        return null;
    }

    private bool Restore(PointF point)
    {
        foreach (var item in Workspace.Order)
        {
            if (item.OnShelf && item.Peer is DesktopChild peer && peer.Shelf.Contains(point))
            {
                item.Restore();
                return true;
            }
        }
        return false;
    }

    internal bool Pointer(in PointerInput input)
    {
        if (input.Kind == PointerInputKind.Down && Restore(input.Position)) { return true; }
        var hit = Capture ?? (input.Kind == PointerInputKind.Leave ? null : Hit(input.Position));
        if (_hover != hit)
        {
            _hover?.Host.Pointer(input with { Kind = PointerInputKind.Leave, OutsideSurface = true });
            _hover = hit;
        }
        if (input.Kind == PointerInputKind.Down && hit?.Item.Blocked != true) { Select(hit); }
        if (hit is null) { return false; }
        var point = hit.Local(input.Position);
        hit.Host.Pointer(input with { Position = point, OutsideSurface = !hit.Item.Bounds.Contains(input.Position) });
        return true;
    }

    internal bool Touch(in TouchInput input)
    {
        if (input.Kind == TouchInputKind.Down)
        {
            if (Restore(input.Position)) { return true; }
            var hit = Hit(input.Position);
            if (hit?.Item.Blocked != true) { Select(hit); }
            if (hit is null) { return false; }
            _contacts[input.Key] = hit;
        }
        if (!_contacts.TryGetValue(input.Key, out var child)) { return false; }
        if (input.Kind is TouchInputKind.Up or TouchInputKind.Cancel) { _contacts.Remove(input.Key); }
        child.Host.Touch(input with { Position = child.Local(input.Position) });
        return true;
    }

    internal bool Wheel(in WheelInput input)
    {
        if (Hit(input.Position) is not { } hit) { return false; }
        hit.Host.Wheel(input with { Position = hit.Local(input.Position) });
        return true;
    }
}
