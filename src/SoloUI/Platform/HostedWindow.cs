using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;

namespace SoloUI.Platform;

internal sealed class HostedWindow : IDisposable
{
    private readonly WindowHost _host;
    private SizeF _minimum;
    private SizeF _maximum;
    private SizeF _desired;
    private PointF? _location;
    private WindowState _restore;
    private PointF _press;
    private PointF _last;
    private RectangleF _start;
    private Edges? _drag;
    private Edges? _keyboard;
    private Menu? _menu;
    private bool _shown;

    internal HostedWindow(WindowHost host, WindowOptions options, HostedWindows group, IHostedWindowPeer peer)
    {
        _host = host;
        Owner = host.OwnerHost?.Hosted;
        Group = group;
        Peer = peer;
        _desired = options.Size;
        _minimum = options.MinimumSize;
        _maximum = options.MaximumSize;
        host.Hosted = this;
    }

    internal HostedWindow? Owner { get; }
    internal Window Window => _host.Root.Owner;
    internal HostedWindows Group { get; }
    internal IHostedWindowPeer Peer { get; }
    internal WindowState State { get; private set; }
    internal bool Blocked => Window.IsModalBlocked;
    internal bool Visible => _shown && State != WindowState.Minimized && (Owner?.Visible ?? true);
    internal bool OnShelf => _shown && State == WindowState.Minimized && (Owner?.Visible ?? true);
    internal RectangleF Bounds { get; private set; }
    internal bool BelongsTo(HostedWindow branch) => this == branch || Owner?.BelongsTo(branch) == true;

    internal void Show()
    {
        if (_shown) { return; }
        _shown = true;
        Group.Show(this);
    }

    internal void Limits(SizeF minimum, SizeF maximum)
    {
        _minimum = minimum;
        _maximum = maximum;
        Group.Arrange();
    }

    internal void RequestSize(SizeF size)
    {
        _desired = size;
        Group.Arrange();
    }

    internal void Restore() => RequestState(State == WindowState.Minimized ? _restore : WindowState.Normal);

    internal void RequestState(WindowState state)
    {
        if (state == State) { return; }
        if (state == WindowState.Minimized) { _restore = State; }
        Stop();
        _keyboard = null;
        State = state;
        Group.Arrange();
        if (!Visible) { Group.Top?.Peer.SelectWindow(); }
        else
        {
            Group.Activate(this);
            (Blocked ? Group.Top : this)?.Peer.SelectWindow();
        }
    }

    internal void Arrange(RectangleF area, int slot, int index)
    {
        if (State is WindowState.Maximized or WindowState.FullScreen) { Bounds = area; }
        else
        {
            var size = Limit(_desired, area.Size);
            var center = Owner?.Bounds ?? area;
            var step = (index % 6) * 18;
            var point = _location ?? new PointF(center.X + (center.Width - size.Width) / 2 + step,
                center.Y + (center.Height - size.Height) / 2 + step);
            Bounds = new(Math.Clamp(MathF.Round(point.X), area.Left, Math.Max(area.Left, area.Right - size.Width)),
                Math.Clamp(MathF.Round(point.Y), area.Top, Math.Max(area.Top, area.Bottom - size.Height)), size.Width, size.Height);
            _location ??= Bounds.Location;
        }
        Peer.Place(this, slot);
    }

    private SizeF Limit(SizeF wanted, SizeF room)
    {
        static float Axis(float value, float min, float max, float available, float floor)
        {
            float upper = max > 0 ? Math.Min(max, available) : available;
            return Math.Clamp(MathF.Round(value), Math.Min(Math.Max(min, floor), upper), upper);
        }
        return new(Axis(wanted.Width, _minimum.Width, _maximum.Width, room.Width, 124),
            Axis(wanted.Height, _minimum.Height, _maximum.Height, room.Height, 36));
    }

    private void Adjust(RectangleF original, Edges edges, float dx, float dy)
    {
        var point = original.Location;
        if (edges == Edges.None) { point = new(point.X + dx, point.Y + dy); }
        else
        {
            var area = Group.Viewport;
            var width = edges.HasFlag(Edges.Left) ? original.Right - Math.Max(area.Left, original.X + dx) :
                edges.HasFlag(Edges.Right) ? Math.Min(area.Right, original.Right + dx) - original.X : original.Width;
            var height = edges.HasFlag(Edges.Top) ? original.Bottom - Math.Max(area.Top, original.Y + dy) :
                edges.HasFlag(Edges.Bottom) ? Math.Min(area.Bottom, original.Bottom + dy) - original.Y : original.Height;
            _desired = Limit(new(width, height), area.Size);
            if (edges.HasFlag(Edges.Left)) { point.X = original.Right - _desired.Width; }
            if (edges.HasFlag(Edges.Top)) { point.Y = original.Bottom - _desired.Height; }
        }
        _location = point;
        Group.Arrange();
    }

    internal bool Pointer(in PointerInput input)
    {
        _last = input.Position;
        if (input.Kind == PointerInputKind.Down)
        {
            _press = input.Position;
            _keyboard = null;
            Group.Activate(this);
        }
        if (_drag is not { } edges) { return false; }
        if (input.Kind is PointerInputKind.Move or PointerInputKind.Up)
        {
            Adjust(_start, edges, Bounds.X + _last.X - _start.X - _press.X, Bounds.Y + _last.Y - _start.Y - _press.Y);
        }
        if (input.Kind == PointerInputKind.Up || input.Buttons == PointerButtons.None) { Stop(); }
        return true;
    }

    internal void Stop()
    {
        if (_drag is null) { return; }
        _drag = null;
        _host.Surface?.SetPointerCapture(false);
    }

    internal Result<ValueTask<Result<PlatformException>>, PlatformException> Begin(Edges edges)
    {
        if (State == WindowState.Normal)
        {
            _start = Bounds;
            _drag = edges;
            _host.Surface?.SetPointerCapture(true);
            Adjust(_start, edges, _last.X - _press.X, _last.Y - _press.Y);
        }
        return new(default(ValueTask<Result<PlatformException>>));
    }

    internal IWindowTouchInteraction Touch(PointF down, Edges edges) => new Interaction(this, Bounds, down, edges);

    private sealed class Interaction(HostedWindow window, RectangleF start, PointF down, Edges edges) : IWindowTouchInteraction
    {
        public void Move(in TouchInput input) => window.Adjust(start, edges,
            input.Position.X + window.Bounds.X - start.X - down.X, input.Position.Y + window.Bounds.Y - start.Y - down.Y);
    }

    internal Menu Menu()
    {
        _menu?.Dispose();
        var menu = _menu = new Menu();
        void Add(string text, bool enabled, Action invoke)
        {
            var item = new MenuItem(text) { Enabled = enabled };
            item.Click += (_, _) => { invoke(); return default; };
            menu.Controls.Add(item);
        }
        Add("&Restore", State != WindowState.Normal, Restore);
        Add("&Move", State == WindowState.Normal, () => BeginKeys(Edges.None));
        Add("&Size", State == WindowState.Normal, () => BeginKeys(Edges.Right | Edges.Bottom));
        Add("Mi&nimize", true, () => Window.State = WindowState.Minimized);
        Add("Ma&ximize", State != WindowState.Maximized, () => Window.State = WindowState.Maximized);
        Add("&Close", true, _host.CloseRequested);
        return menu;
    }

    private void BeginKeys(Edges edges)
    {
        _keyboard = edges;
        _start = Bounds;
    }

    internal bool Keyboard(in KeyInput key)
    {
        if (_keyboard is not { } edges || !key.IsDown) { return false; }
        if (key.Key == Key.Escape)
        {
            _location = _start.Location;
            _desired = _start.Size;
            Group.Arrange();
        }
        if (key.Key is Key.Escape or Key.Enter) { _keyboard = null; return true; }
        int delta = key.Modifiers.HasFlag(KeyModifiers.Shift) ? 1 : 8;
        Adjust(Bounds, edges, key.Key == Key.Left ? -delta : key.Key == Key.Right ? delta : 0,
            key.Key == Key.Up ? -delta : key.Key == Key.Down ? delta : 0);
        return true;
    }

    public void Dispose()
    {
        _shown = false;
        _host.Hosted = null;
        Group.Remove(this);
        _menu?.Dispose();
    }
}
