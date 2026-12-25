using System.Drawing;
using SoloUI.Controls;
using SoloUI.Input;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Platform;

internal sealed class DesktopChild : IPlatformWindow, IHostedWindowPeer
{
    private RectangleF _previous;
    private Button? _entry;
    private bool _disposed;
    private SurfaceConfiguration _configuration;
    internal DesktopChild(DesktopWindows desktop, WindowHost host, WindowOptions options)
    {
        Desktop = desktop;
        Host = host;
        Item = new(host, options, desktop.Workspace, this);
    }

    internal DesktopWindows Desktop { get; }
    internal HostedWindow Item { get; }
    internal WindowHost Host { get; }
    internal RectangleF Shelf { get; private set; }
    internal PointF Local(PointF point) => new(point.X - Item.Bounds.X, point.Y - Item.Bounds.Y);
    public int BufferCount => 1;
    public WindowCapabilities Capabilities => new(true, true, true, false);
    public bool SupportsTouchWindowInteraction => true;
    public void Show()
    {
        Desktop.Resize();
        Item.Show();
        SelectWindow();
    }
    public void Hide() => Item.RequestState(WindowState.Minimized);
    public void SetTitle(string title)
    {
        if (_entry is not null) { _entry.Text = title; }
    }
    public void SetIcon(Icon? icon)
    {
        if (_entry is not null) { _entry.Icon = icon ?? Drawing.Lucide.Get("square"); }
    }
    public void SetSizeLimits(in SizeF minimum, in SizeF maximum) => Item.Limits(minimum, maximum);
    public void RequestSize(in SizeF size) => Item.RequestSize(size);
    public void RequestState(WindowState state) => Item.RequestState(state);
    public void SetModal(bool modal) { }
    public void SetModalBlocked(bool blocked) { }
    public void Stack(int index) => Desktop.Damage(_previous);
    public void SelectWindow()
    {
        if (!Item.Blocked && Item.Visible) { Desktop.Select(this); }
    }
    public ValueTask<Result<PlatformException>> RequestActivationAsync(IPlatformSurface? source, InputOrigin origin)
    {
        SelectWindow();
        return default;
    }
    public void Place(HostedWindow item, int shelfIndex)
    {
        if (_disposed) { return; }
        var bounds = item.Bounds;
        var visible = item.Visible ? bounds : default;
        if (visible != _previous)
        {
            Desktop.Damage(_previous);
            _previous = visible;
            Desktop.Damage(_previous);
        }
        if (!item.Visible && Desktop.Active == Host) { Desktop.Select(null); }
        DisplayEntry(shelfIndex);
        var scale = Desktop.Root.Configuration.Scale;
        if (scale <= 0) { scale = 1; }
        Size pixels = new(Math.Max(1, (int)(bounds.Width * scale + 0.5f)), Math.Max(1, (int)(bounds.Height * scale + 0.5f)));
        var next = new SurfaceConfiguration(bounds.Size, pixels, scale, item.State, false, bounds.Size);
        if (_configuration == next) { return; }
        _configuration = next;
        Host.Configured(next);
    }
    private void DisplayEntry(int index)
    {
        if (index < 0)
        {
            if (_entry is not null) { _entry.Visible = false; }
            Shelf = default;
            return;
        }
        if (_entry is null)
        {
            _entry = new Button { Text = Item.Window.Title, Icon = Item.Window.Icon ?? Drawing.Lucide.Get("square") };
            _entry.Click += (_, _) => { Item.Restore(); return default; };
            Desktop.Root.Window?.AddShelfEntry(_entry);
        }
        var area = Desktop.Workspace.Viewport;
        float width = Math.Min(174, area.Width / Desktop.Workspace.Order.Count(static child => child.OnShelf));
        Shelf = new(area.Left + width * index, area.Bottom - HostedWindows.ShelfHeight, width, HostedWindows.ShelfHeight);
        _entry.Visible = true;
        _entry.Measure(Shelf.Size);
        _entry.ArrangeExact(Shelf);
    }
    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveMove(InputOrigin origin) =>
        Item.Begin(Edges.None);
    public Result<ValueTask<Result<PlatformException>>, PlatformException> BeginInteractiveResize(Edges edges, InputOrigin origin) =>
        Item.Begin(edges);
    public IWindowTouchInteraction BeginTouchWindowInteraction(in TouchInput down, Edges edges) => Item.Touch(down.Position, edges);
    public void SetCursor(Cursor cursor) => Desktop.Native.SetCursor(cursor);
    public void SetPointerCapture(bool captured, InputOrigin continuingPress = default)
    {
        if (!captured && Desktop.Capture != this) { return; }
        Desktop.Capture = captured ? this : null;
        Desktop.Native.SetPointerCapture(captured, continuingPress);
    }
    public void SetTextInput(in TextInputState state) => SetTextInput(state, state.SurroundingText.AsSpan());
    public void SetTextInput(in TextInputState state, ReadOnlySpan<char> surrounding)
    {
        if (Desktop.Active != Host) { return; }
        var rect = state.CaretBounds;
        rect.Offset(Item.Bounds.Location);
        Desktop.Native.SetTextInput(state with { CaretBounds = Desktop.Root.ToSystem(rect) }, surrounding);
    }
    public void RequestFrame() => Host.Application.Dispatcher.Post(Host.FrameReady);
    public bool TryPresent(PresentationTracker presentation, ReadOnlySpan<byte> pixels)
    {
        if (Item.Visible)
        {
            float scale = _configuration.Scale;
            foreach (var area in presentation.ChangedSinceLastPresent)
            {
                Desktop.Damage(new(Item.Bounds.X + area.X / scale, Item.Bounds.Y + area.Y / scale,
                    area.Width / scale, area.Height / scale));
            }
        }
        presentation.MarkPresented(0);
        return true;
    }
    public Result<ValueTask<Result<DragEffects, PlatformException>>, PlatformException> StartDrag(
        DragData data, DragEffects allowedEffects, InputOrigin origin) => Desktop.Native.StartDrag(data, allowedEffects, origin);
    public void AcceptDrag(DragSessionId session, DragEffects effect) => Desktop.Native.AcceptDrag(session, effect);
    public void CompleteDrop(DragSessionId session, bool accept) => Desktop.Native.CompleteDrop(session, accept);

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        Item.Dispose();
        Desktop.Remove(this);
        _entry?.Dispose();
        Desktop.Damage(_previous);
    }
}
