using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    private Control? _requestedMove;
    private MovingLayer? _moving;
    private long _lastMove;

    internal void Moving(Control control) => _requestedMove = control;

    private void PrepareMovement()
    {
        var target = _requestedMove;
        _requestedMove = null;
        // Raw pointer events can arrive more slowly than the display refreshes. Keep the most recent
        // layer across those gaps, but do not keep an idle subtree alive.
        if (target is not null) _lastMove = _host.Application.Timestamp;
        else if (_moving is { } recent && _host.Application.Time.GetElapsedTime(_lastMove).TotalMilliseconds < 250)
            target = recent.Root;
        if (target is null || target.Surface != _host.Root || !target.Visible || _host.Window?.ActiveDesignSurface is not null)
        {
            EndMovement();
            return;
        }
        if (_moving?.Root == target) return;
        EndMovement();
        _moving = new MovingLayer(target);
    }

    private void EndMovement()
    {
        _moving?.Dispose();
        _moving = null;
    }

    private bool CanComposite(Canvas canvas, Control control, Rectangle bounds, Point shift) =>
        canvas == _canvas && canvas.ExportCapture is null && canvas.PdfObservation is null &&
        _designMove is null && shift.IsEmpty && control.ScrollPaintRefusal() is null &&
        _image is { } image && bounds.Width <= image.Width && bounds.Height <= image.Height;

    private bool PaintMoving(Control control, Canvas canvas, float scale, DamageRegion damage, Rectangle bounds, Rectangle clip)
    {
        var layer = _moving ?? throw new InvalidOperationException();
        if (!layer.Matches(bounds, scale, _layoutFontGeneration, _host.Root.EffectiveTheme))
        {
            var local = layer.Begin(bounds, scale, _layoutFontGeneration, _host.Root.EffectiveTheme, TextRenderer);
            // Descriptions store text and icons relative to each control. Capture them on the layer
            // only when its pixels change. Live PDF and document exports always paint directly.
            if (_descriptionCapture is { } capture) capture.WholeLayer = true;
            local.DescriptionObservation = canvas.DescriptionObservation;
            try
            {
                if (!Paint(control, local, scale, layer.Area, new Point(-bounds.X, -bounds.Y))) return false;
            }
            finally
            {
                local.DescriptionObservation = null;
                if (_descriptionCapture is { } observer) observer.WholeLayer = false;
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
        private readonly record struct Item(Control Control, int Revision, Rectangle Bounds);
        private readonly List<Item> _items = [];
        private Bitmap? _image;
        private Canvas? _canvas;
        private Theme? _theme;
        private float _scale;
        private long _fonts;

        internal Control Root => root;
        internal DamageRegion Area { get; } = new(1);

        internal bool Matches(Rectangle bounds, float scale, long fonts, Theme theme)
        {
            if (_items.Count == 0 || scale != _scale || fonts != _fonts || theme != _theme) return false;
            int index = 0;
            return Visit(root, bounds, bounds.Location, false, ref index) && index == _items.Count;
        }

        internal Canvas Begin(Rectangle bounds, float scale, long fonts, Theme theme, Text.TextRenderer? text)
        {
            _items.Clear();
            if (_image is null || bounds.Size != Area.Bounds.Size || _scale != scale || _theme != theme)
            {
                _image?.Dispose();
                _image = new Bitmap(bounds.Width, bounds.Height);
                _canvas = text is null ? new Canvas(_image) : new Canvas(_image, text);
                Area.Set(new Rectangle(Point.Empty, bounds.Size));
            }
            else _image.WritablePixels.Clear();
            (_scale, _fonts, _theme) = (scale, fonts, theme);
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
            var item = new Item(control, control.PaintRevision, bounds);
            if (record) _items.Add(item);
            else if (index >= _items.Count || _items[index++] != item) return false;
            foreach (var child in control.Children)
                if (!Visit(child, clip, origin, record, ref index)) return false;
            return true;
        }

        internal void Composite(Canvas canvas, Rectangle bounds) =>
            canvas.DrawRasterImage(_image ?? throw new InvalidOperationException(), bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);

        public void Dispose() => _image?.Dispose();
    }
}
