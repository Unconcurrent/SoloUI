using System.Drawing;
using SoloUI.Input;
using SoloUI.Visuals;
using Bitmap = SoloUI.Drawing.Bitmap;

namespace SoloUI.Controls;

public sealed partial class ColorPicker
{
    private readonly record struct ColorCoordinates(float Hue, float Saturation, float Brightness)
    {
        internal static ColorCoordinates FromRgb(Color color, float previousHue)
        {
            int maximum = Math.Max(color.R, Math.Max(color.G, color.B));
            int minimum = Math.Min(color.R, Math.Min(color.G, color.B));
            int delta = maximum - minimum;
            return new(delta == 0 ? previousHue : color.GetHue(),
                maximum == 0 ? 0 : (float)delta / maximum, maximum / 255f);
        }

        internal Color ToRgb()
        {
            float hue = Hue == 360 ? 0 : Hue / 60;
            float chroma = Brightness * Saturation;
            float middle = chroma * (1 - MathF.Abs(hue % 2 - 1));
            var (red, green, blue) = (int)hue switch
            {
                0 => (chroma, middle, 0f),
                1 => (middle, chroma, 0f),
                2 => (0f, chroma, middle),
                3 => (0f, middle, chroma),
                4 => (middle, 0f, chroma),
                _ => (chroma, 0f, middle),
            };
            float offset = Brightness - chroma;
            return Color.FromArgb(Channel(red + offset), Channel(green + offset), Channel(blue + offset));
        }

        internal static byte Channel(float component) => (byte)Math.Clamp((int)MathF.Round(component * 255), 0, 255);
    }

    private sealed class HueSlider : Slider
    {
        private static readonly Bitmap _ramp = CreateRamp();

        internal HueSlider() => Composition.Add(new RampVisual(this), CompositionLayer.Content);

        protected override SizeF MeasureChoice(SizeF available) => new(240, 24);

        // Keep the ordinary slider's capture and keyboard handling, including its thumb's endpoint geometry.
        private protected override void PrepareChoice(ref PreparedPrimitives.Commands commands, in PaintContext context, RectangleF bounds)
        {
        }

        private void PaintRamp(in PaintContext context)
        {
            var bounds = ChoiceBounds;
            float side = GripSide(bounds);
            var track = RectangleF.Inflate(bounds, -side / 2, -3);
            if (track.IsEmpty) { return; }
            context.Canvas.DrawImage(_ramp, track);
            float x = track.Left + track.Width * (float)(Value / Maximum);
            DrawMarker(in context, new(x, track.Top + track.Height / 2));
        }

        private sealed class RampVisual(HueSlider owner) : VisualPart(typeof(RampVisual))
        {
            public override SizeF Measure(SizeF available) => SizeF.Empty;
            public override void Arrange(RectangleF bounds) { }
            public override void Paint(in PaintContext context) => owner.PaintRamp(in context);
        }

        private static Bitmap CreateRamp()
        {
            var result = new Bitmap(361, 1);
            var pixels = result.WritablePixels;
            for (int hue = 0, index = 0; hue <= 360; hue++, index += 4)
            {
                var color = new ColorCoordinates(hue, 1, 1).ToRgb();
                pixels[index] = color.B;
                pixels[index + 1] = color.G;
                pixels[index + 2] = color.R;
                pixels[index + 3] = 255;
            }
            return result;
        }
    }

    private sealed class ColorPlane(Action<float, float> changed) : Control
    {
        private Bitmap? _raster;
        private ColorCoordinates _position;
        private float _rasterHue = -1;
        private int _held = -1;
        private long _touch;

        protected override bool DefaultFocusable => true;
        protected override bool DefaultTabStop => true;
        protected override TouchGestures SupportedTouchGestures => TouchGestures.Drag;
        protected override SizeF MeasureCore(SizeF available) => new(268, 148);

        // The marker stays inside the hit rectangle even at maximum saturation and brightness.
        private RectangleF ImageBounds => RectangleF.Inflate(LocalBounds, -6, -6);

        internal void Show(ColorCoordinates position)
        {
            if (_position == position) { return; }
            _position = position;
            Invalidate(Affects.Paint);
        }

        protected override void OnPaint(in PaintContext context)
        {
            var image = ImageBounds;
            if (image.Width <= 0 || image.Height <= 0) { return; }
            // Match the snapped destination so dragging hue does not resample the whole plane on every frame.
            var canvas = context.Canvas;
            var (left, top, right, bottom) = Drawing.PixelGeometry.SnapEdges(image, canvas.PhysicalOrigin, canvas.Scale);
            int width = (int)Math.Clamp(right - left, 2, 1024);
            int height = (int)Math.Clamp(bottom - top, 2, 1024);
            if (_raster is null || _raster.Width != width || _raster.Height != height)
            {
                var previous = _raster;
                _raster = new Bitmap(width, height);
                previous?.Dispose();
                _rasterHue = -1;
            }
            if (_rasterHue != _position.Hue) { PaintRaster(_raster); }
            context.Canvas.DrawImage(_raster, image);
            context.Canvas.DrawRectangle(RectangleF.Inflate(image, .5f, .5f), context.Theme.Border);
            DrawMarker(in context, new(image.Left + _position.Saturation * image.Width,
                image.Top + (1 - _position.Brightness) * image.Height));
        }

        private void PaintRaster(Bitmap raster)
        {
            _rasterHue = _position.Hue;
            var hue = new ColorCoordinates(_rasterHue, 1, 1).ToRgb();
            var pixels = raster.WritablePixels;
            int index = 0;
            for (int y = 0; y < raster.Height; y++)
            {
                float brightness = 1 - (float)y / (raster.Height - 1);
                for (int x = 0; x < raster.Width; x++, index += 4)
                {
                    float saturation = (float)x / (raster.Width - 1);
                    pixels[index] = PlaneChannel(hue.B, saturation, brightness);
                    pixels[index + 1] = PlaneChannel(hue.G, saturation, brightness);
                    pixels[index + 2] = PlaneChannel(hue.R, saturation, brightness);
                    pixels[index + 3] = 255;
                }
            }
        }

        private static byte PlaneChannel(byte channel, float saturation, float brightness) =>
            (byte)MathF.Round((255 + (channel - 255) * saturation) * brightness);

        protected override ValueTask OnPointerDown(PointerEventArgs e)
        {
            if (_touch == 0 && e.Button == PointerButton.Left && Surface?.Router.TryTakeCapture(this, e.Gesture) == true)
            {
                _held = e.Gesture;
                MoveTo(e.GetPosition(this));
                e.Handled = true;
            }
            return default;
        }

        protected override ValueTask OnPointerMove(PointerEventArgs e)
        {
            if (_held == e.Gesture && (e.Buttons & PointerButtons.Left) != 0 && Surface?.Router.Capture == this)
            {
                MoveTo(e.GetPosition(this));
                e.Handled = true;
            }
            return default;
        }

        protected override void OnTouchGesture(in TouchGesture gesture)
        {
            if (gesture.Kind != TouchGestures.Drag) { return; }
            if (gesture.Phase == TouchGesturePhase.Started && _touch == 0 && Surface?.Router.Capture != this)
            {
                _touch = gesture.ContactId;
            }
            if (_touch != gesture.ContactId) { return; }
            if (gesture.Phase is TouchGesturePhase.Completed or TouchGesturePhase.Cancelled) { _touch = 0; }
            if (gesture.Phase == TouchGesturePhase.Cancelled) { return; }
            var origin = WindowOrigin;
            MoveTo(new(gesture.Position.X - origin.X, gesture.Position.Y - origin.Y));
        }

        protected override ValueTask OnKeyDown(KeyEventArgs e)
        {
            if (e.Modifiers is not (KeyModifiers.None or KeyModifiers.Shift)) { return default; }
            float step = e.Modifiers == KeyModifiers.Shift ? .1f : .01f;
            var next = e.Key switch
            {
                Key.Left => (-step, 0f),
                Key.Right => (step, 0f),
                Key.Down => (0f, -step),
                Key.Up => (0f, step),
                _ => default,
            };
            if (next == default) { return default; }
            changed(Math.Clamp(_position.Saturation + next.Item1, 0, 1), Math.Clamp(_position.Brightness + next.Item2, 0, 1));
            e.Handled = true;
            return default;
        }

        private void MoveTo(PointF point)
        {
            var area = ImageBounds;
            if (area.Width <= 0 || area.Height <= 0) { return; }
            changed(Math.Clamp((point.X - area.Left) / area.Width, 0, 1), 1 - Math.Clamp((point.Y - area.Top) / area.Height, 0, 1));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _raster?.Dispose(); }
            base.Dispose(disposing);
        }
    }

    private static void DrawMarker(in PaintContext context, PointF point)
    {
        var outer = new RectangleF(point.X - 5, point.Y - 5, 10, 10);
        context.Canvas.DrawEllipse(outer, Color.Black, 2);
        context.Canvas.DrawEllipse(RectangleF.Inflate(outer, -1.5f, -1.5f), Color.White, 1.5f);
    }
}
