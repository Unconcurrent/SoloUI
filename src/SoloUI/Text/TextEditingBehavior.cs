using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI.Text;

internal sealed partial class TextEditingBehavior
{
    private readonly Control _owner;
    private readonly ITextEditingClient _client;
    private readonly TextEditState _state = new();
    private RectangleF[] _selection = [];
    private bool _released;
    private bool _active;
    private bool _selectable;
    private float? _preferredX;

    internal TextEditingBehavior(Control owner, ITextEditingClient client)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(client);
        owner.ThrowIfTerminal();
        _owner = owner;
        _client = client;
        Synchronize();
    }

    internal Control Owner => _owner;
    internal bool IsReleased => _released;

    // Section 17: the read-only display engine takes focus from the pointer only when a selection starts in it.
    internal bool TakesFocusOnlyBySelection => true;
    internal TextEditState State => _state;
    internal bool CanCopy => !_released && _owner.IsFocused && _client.TextSelectable
        && string.Equals(_state.Text, _client.Text, StringComparison.Ordinal) && _state.HasSelection;

    internal bool SelectAll()
    {
        _ = Context;
        Synchronize();
        if (!_client.TextSelectable || !_owner.Focus()) { return false; }
        _active = true;
        EndSelectionGesture();
        Changed(_state.SelectAll());
        return true;
    }

    internal Result<ClipboardUnavailableException> Copy()
    {
        SurfaceRoot surface = Context;
        Synchronize();
        if (!CanCopy) { return default; }
        WindowHost host = surface.Host ?? throw new InvalidOperationException("Text requires a live surface.");
        return host.Application.Platform.Services.SetClipboardText(_state.SelectedText.ToString());
    }

    internal void Synchronize(bool invalidate = true)
    {
        if (_released) { return; }
        bool selectable = _client.TextSelectable;
        bool eligibilityChanged = selectable != _selectable;
        _selectable = selectable;
        bool changed = _state.SetText(_client.Text);
        if (!selectable && _state.HasSelection) { changed |= _state.ClearSelection(); }
        if (changed || !selectable || eligibilityChanged)
        {
            _active = false;
            EndSelectionGesture();
            _preferredX = null;
            Changed((changed || eligibilityChanged) && invalidate);
        }
    }

    internal void FocusChanged(bool focused)
    {
        if (_released || focused) { return; }
        _active = false;
        EndSelectionGesture(preservePendingCandidate: true);
        _preferredX = null;
        if (_state.HasSelection) { Changed(_state.ClearSelection()); }
    }

    internal void Release()
    {
        _released = true;
        _active = false;
        EndSelectionGesture();
        _preferredX = null;
        _selection = [];
        _state.Release();
    }

    internal void PaintSelection(in PaintContext context)
    {
        _ = Context;
        Synchronize(invalidate: false);
        if (!CanCopy) { return; }
        using var lease = Acquire();
        TextLayoutBuffer layout = lease.Value;
        TextGeometry geometry = layout.Geometry;
        int count = geometry.CopySelectionRectangles(_state.SelectionStart, _state.SelectionLength, Span<RectangleF>.Empty);
        if (_selection.Length < count) { Array.Resize(ref _selection, Math.Max(count, Math.Max(4, _selection.Length * 2))); }
        geometry.CopySelectionRectangles(_state.SelectionStart, _state.SelectionLength, _selection);
        DevicePoint origin = TextRenderer.Placement(_client.TextBounds, layout.Width, layout.Height,
            _client.HorizontalTextAlignment, _client.VerticalTextAlignment);
        Color color = context.Theme.ResolveTextSelection(_owner.HasKeyboardFocus, _owner.ForeColor).Fill;
        using var clip = context.Canvas.Clip(_client.TextBounds);
        for (int index = 0; index < count; index++)
        {
            RectangleF rectangle = _selection[index];
            rectangle.Offset((float)origin.X, (float)origin.Y);
            if (rectangle.Width == 0) { rectangle.Width = 1 / context.Canvas.Scale; }
            context.Canvas.FillRectangle(rectangle, color);
        }
    }

    internal bool IsOverText(PointF point)
    {
        _ = Context;
        Synchronize(invalidate: false);
        if (!_client.TextSelectable || _client.Text.Length == 0 || !_client.TextBounds.Contains(point)) { return false; }
        using var lease = Acquire();
        TextLayoutBuffer layout = lease.Value;
        DevicePoint origin = TextRenderer.Placement(_client.TextBounds, layout.Width, layout.Height,
            _client.HorizontalTextAlignment, _client.VerticalTextAlignment);
        foreach (BufferLine line in layout.Lines)
        {
            if (point.X >= origin.X + line.X && point.X <= origin.X + line.X + line.Width
                && point.Y >= origin.Y + line.Y && point.Y < origin.Y + line.Y + line.Height) { return true; }
        }

        return false;
    }

    private TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease Acquire()
    {
        SurfaceRoot surface = Context;
        TextRenderer renderer = surface.TextRenderer ?? throw new InvalidOperationException("Text requires a live surface.");
        TextLayoutOptions options = renderer.ShortcutOptions(_client.TextFont, _client.TextBounds.Width,
            _client.Wrapping, _client.Trimming, _client.HorizontalTextAlignment);
        WindowHost host = surface.Host ?? throw new InvalidOperationException("Text requires a live surface.");
        return host.Application.TextLayouts.Acquire(_state.Text, _client.TextFont, options);
    }

    private SurfaceRoot Context
    {
        get
        {
            _owner.ThrowIfTerminal();
            ObjectDisposedException.ThrowIf(_released, this);
            SurfaceRoot surface = _owner.Surface ?? throw new InvalidOperationException("Text requires an attached control.");
            WindowHost host = surface.Host ?? throw new InvalidOperationException("Text requires a live surface.");
            if (!host.Application.Dispatcher.CheckAccess())
            {
                throw new InvalidOperationException("Use text on the owning application's UI thread.");
            }

            return surface;
        }
    }

    private void Changed(bool changed)
    {
        if (changed && !_owner.IsDisposingOrDisposed) { _owner.Invalidate(Affects.Paint); }
    }
}
