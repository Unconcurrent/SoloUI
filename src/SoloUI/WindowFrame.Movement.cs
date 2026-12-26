using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Platform;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    private Control? _requestedMove;
    private MovingLayer? _moving, _previous;
    // Two layers share their icon budget. Reopening a panel replaces its pixels but often draws the same artwork.
    private MediaRasterCache? _layerIcons;

    internal void Moving(Control control) => _requestedMove = control;

    private void PrepareMovement()
    {
        Retire(ref _moving);
        Retire(ref _previous);
        if (_moving is null) (_moving, _previous) = (_previous, null);
        if (_requestedMove is { } target && IsLive(target)) Promote(target);
        _requestedMove = null;
    }

    private bool IsLive(Control control) => control.Surface == _host.Root && control.IsVisibleInTree
        && _host.Window?.ActiveDesignSurface is null;

    private void Retire(ref MovingLayer? layer)
    {
        if (layer is null || IsLive(layer.Root)) return;
        layer.Dispose();
        layer = null;
    }

    // The first paint pays for the pixels once. Moving a tooltip must not evict the window behind it.
    // When more than two overlap, only movement may evict another visible control.
    private MovingLayer? LayerFor(Control control)
    {
        if (_moving?.Root == control) return _moving;
        if (_previous?.Root == control) return _previous;
        if (_moving is null) return _moving = new(control);
        if (_previous is null) return _previous = new(control);
        return null;
    }

    private void Promote(Control target)
    {
        if (_moving?.Root == target) return;
        if (_previous?.Root == target) (_moving, _previous) = (_previous, _moving);
        else
        {
            _previous?.Dispose();
            (_moving, _previous) = (new(target), _moving);
        }
    }

    private void EndMovement()
    {
        _moving?.Dispose();
        _previous?.Dispose();
        (_moving, _previous, _requestedMove) = (null, null, null);
    }

    private bool CanComposite(Canvas canvas, Control control, Rectangle bounds, Point shift) =>
        _host.Graphics is not null && _host.Window?.ActiveDesignSurface is null &&
        canvas == _canvas && canvas.ExportCapture is null && canvas.PdfObservation is null &&
        _designMove is null && shift.IsEmpty && control.ScrollPaintRefusal() is null &&
        _image is { } image && bounds.Width <= image.Width && bounds.Height <= image.Height;

    private bool PaintMoving(MovingLayer layer, Canvas canvas, float scale, DamageRegion damage, Rectangle bounds, Rectangle clip)
    {
        if (layer.NeedsPaint(bounds, scale, _layoutFontGeneration, _host.Root.EffectiveTheme, _descriptionCapture))
        {
            var local = layer.Begin(bounds, scale, _layoutFontGeneration, _host.Root.EffectiveTheme, _descriptionCapture,
                TextRenderer, _layerIcons ??= new(64));
            // Descriptions store text and icons relative to each control. Capture them on the layer
            // only when its pixels change. Live PDF and document exports always paint directly.
            if (_descriptionCapture is { } capture) capture.Layer = (layer.Area, bounds.Location);
            local.DescriptionObservation = canvas.DescriptionObservation;
            try
            {
                if (!Paint(layer.Root, local, scale, layer.Area, new Point(-bounds.X, -bounds.Y))) return false;
            }
            finally
            {
                local.DescriptionObservation = null;
                if (_descriptionCapture is { } observer) observer.Layer = null;
            }
            layer.Remember(bounds);
        }
        canvas.BeginPaint(bounds.Location, scale, damage.Rectangles);
        try
        {
            // The retained image covers the control. Only the composite is cut by its ancestors.
            using (canvas.ClipPhysical(clip)) layer.Composite(canvas, bounds);
            canvas.EndPaint();
        }
        finally { canvas.AbortPaint(); }
        return true;
    }

    // Compare visible descendants in paint order. A scroll, replacement, new value, or rearranged child
    // invalidates the picture even when the outer size and the number of children are unchanged.
    private sealed class MovingLayer(Control root) : IDisposable
    {
        private readonly record struct Item(Control Control, int Attachment, int Revision, Rectangle Bounds, Rectangle Clip, int End);
        private readonly List<Item> _items = [];
        private Bitmap? _image;
        private Canvas? _canvas;
        private Theme? _theme;
        private DescriptionPaintCapture? _observer;
        private float _scale;
        private long _fonts;

        internal Control Root => root;
        internal DamageRegion Area { get; } = new(8);

        internal bool NeedsPaint(Rectangle bounds, float scale, long fonts, Theme theme, DescriptionPaintCapture? observer)
        {
            Area.Clear();
            int index = 0;
            if (_items.Count == 0 || _items[0].Bounds.Size != bounds.Size || scale != _scale || fonts != _fonts ||
                theme != _theme || observer != _observer ||
                !Visit(root, bounds, bounds.Location, false, ref index) || index != _items.Count)
            {
                Area.Set(new Rectangle(Point.Empty, bounds.Size));
            }
            return !Area.IsEmpty;
        }

        internal Canvas Begin(Rectangle bounds, float scale, long fonts, Theme theme, DescriptionPaintCapture? observer,
            Text.TextRenderer? text, MediaRasterCache icons)
        {
            _items.Clear();
            if (_image is null || bounds.Width != _image.Width || bounds.Height != _image.Height || _scale != scale || _theme != theme)
            {
                _image?.Dispose();
                _image = new Bitmap(bounds.Width, bounds.Height);
                _canvas = text is null ? new Canvas(_image) { LayerIcons = icons } : new Canvas(_image, text) { LayerIcons = icons };
            }
            else RasterPixels.Clear(_image.WritablePixels, _image.Stride, Area.Rectangles.Span);
            (_scale, _fonts, _theme, _observer) = (scale, fonts, theme, observer);
            return _canvas ?? throw new InvalidOperationException();
        }

        internal void Remember(Rectangle bounds)
        {
            int index = 0;
            if (!Visit(root, bounds, bounds.Location, true, ref index)) _items.Clear();
        }

        private bool Visit(Control control, Rectangle clip, Point origin, bool record, ref int index)
        {
            if (!control.Visible) return true;
            var bounds = control.PhysicalBounds;
            clip.Intersect(bounds);
            if (clip.Width <= 0 || clip.Height <= 0) return true;
            if (control.ScrollPaintRefusal() is not null) return false;
            bounds.Offset(-origin.X, -origin.Y);
            var local = new Rectangle(clip.X - origin.X, clip.Y - origin.Y, clip.Width, clip.Height);
            int here = index++;
            if (record) _items.Add(default);
            else
            {
                if (here >= _items.Count) return false;
                var old = _items[here];
                if (old.Control != control || old.Attachment != control.Attachment) return false;
                if (old.Bounds != bounds || old.Clip != local || old.Revision != control.PaintRevision)
                {
                    // Both footprints are repainted from the layer root. Every child is inside them,
                    // including rows newly exposed by a scroll. Remember walks the new subtree after paint.
                    Area.Add(old.Clip);
                    if (local != old.Clip) Area.Add(local);
                    index = old.End;
                    return true;
                }
            }
            foreach (var child in control.Children)
                if (!Visit(child, clip, origin, record, ref index)) return false;
            if (record) _items[here] = new(control, control.Attachment, control.PaintRevision, bounds, local, index);
            return true;
        }

        internal void Composite(Canvas canvas, Rectangle bounds) =>
            canvas.DrawRasterImage(_image ?? throw new InvalidOperationException(), bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);

        public void Dispose() => _image?.Dispose();
    }
}
