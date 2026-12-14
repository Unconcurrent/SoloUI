using System.Drawing;
using System.Runtime.CompilerServices;
using SoloUI.Drawing;
using SoloUI.Text;
using Icon = SoloUI.Drawing.Icon;

namespace SoloUI.Visuals;

// A small stock composition whose contents are resolved from the current route's geometry and appearance.
internal sealed class PreparedPrimitives(PreparedPrimitives.PrepareParts prepare) : VisualPart
{
    internal delegate void PrepareParts(ref Commands commands, Theme theme, Font font, VisualState state);

    public override SizeF Measure(SizeF available) => SizeF.Empty;

    public override void Arrange(RectangleF bounds) { }

    public override void Paint(in PaintContext context)
    {
        Commands commands = default;
        prepare(ref commands, context.Theme, context.Font, context.State);
        commands.Paint(context);
    }

    internal struct Commands
    {
        private Items _items;
        private int _count;

        internal void Box(RectangleF bounds, Color fill) => _items[_count++] = new(bounds, fill);

        internal void Outline(RectangleF bounds, Color ink, float width) =>
            _items[_count++] = new(bounds, ink, Kind: Shape.Outline, Stroke: width);

        internal void Ellipse(RectangleF bounds, Color ink) =>
            _items[_count++] = new(bounds, ink, Kind: Shape.Ellipse);

        internal void EllipseOutline(RectangleF bounds, Color ink, float width) =>
            _items[_count++] = new(bounds, ink, Kind: Shape.EllipseOutline, Stroke: width);

        internal void Artwork(RectangleF bounds, Color ink, Icon icon) =>
            _items[_count++] = new(bounds, ink, Icon: icon);

        internal void Text(RectangleF bounds, Color ink, string text, Font font, Alignment alignment,
            TextTrimming trimming = TextTrimming.None, int mnemonic = -1, TextWrapping wrapping = TextWrapping.NoWrap) =>
            _items[_count++] = new(bounds, ink, Text: text, Font: font, Alignment: alignment, Trimming: trimming,
                Mnemonic: mnemonic, Wrapping: wrapping);

        internal void Paint(in PaintContext context)
        {
            for (int index = 0; index < _count; index++)
            {
                ref readonly var item = ref _items[index];
                if (item.Icon is { } icon) { context.Canvas.DrawIcon(icon, item.Bounds, item.Color); }
                else if (item.Text is { } text && item.Font is { } font) { PaintText(context, in item, text, font); }
                else { PaintShape(context.Canvas, in item); }
            }
        }

        private static void PaintShape(Canvas canvas, in Item item)
        {
            switch (item.Kind)
            {
                case Shape.Outline: canvas.DrawRectangle(item.Bounds, item.Color, item.Stroke); break;
                case Shape.Ellipse: canvas.FillEllipse(item.Bounds, item.Color); break;
                case Shape.EllipseOutline: canvas.DrawEllipse(item.Bounds, item.Color, item.Stroke); break;
                default: canvas.FillRectangle(item.Bounds, item.Color); break;
            }
        }

        private static void PaintText(in PaintContext context, in Item item, string text, Font font)
        {
            if (context.Canvas.Text is not { } renderer || item.Bounds.Width <= 0 || item.Bounds.Height <= 0) { return; }
            var options = renderer.ShortcutOptions(font, item.Bounds.Width, item.Wrapping, item.Trimming,
                horizontalAlignment: item.Alignment);
            using var layout = renderer.Prepare(text, font, options);
            var prepared = layout.Value;
            var origin = TextRenderer.Placement(item.Bounds, prepared.Width, prepared.Height,
                item.Alignment, Alignment.Center);
            renderer.DrawPreparedAt(context.Canvas, prepared, item.Bounds, item.Color, origin);
            if (item.Mnemonic >= 0 && context.Theme.Metrics.BorderWidth > 0)
            {
                PaintMnemonic(context.Canvas, prepared, origin, item.Bounds, item.Mnemonic, item.Color,
                    context.Theme.Metrics.BorderWidth);
            }
        }

        private static void PaintMnemonic(Canvas canvas, TextLayoutBuffer layout, DevicePoint origin,
            RectangleF bounds, int mnemonic, Color ink, float height)
        {
            var geometry = layout.Geometry;
            int row = geometry.FirstSelectedLine(mnemonic);
            if (row >= layout.Lines.Length) { return; }
            ref readonly var line = ref layout.Lines[row];
            if (mnemonic < line.Start || mnemonic >= line.Start + line.VisibleLength) { return; }
            var range = geometry.SelectionRectangle(row, mnemonic, mnemonic + 1, includeEllipsis: false);
            using var clip = canvas.Clip(bounds);
            canvas.FillRectangle(new((float)origin.X + range.X, (float)origin.Y + range.Bottom - 1,
                range.Width, height), ink);
        }

        // One surface fill, leading artwork, caption and trailing text or artwork.
        [InlineArray(4)]
        private struct Items { private Item _first; }

        private enum Shape { Box, Outline, Ellipse, EllipseOutline }

        private readonly record struct Item(RectangleF Bounds, Color Color, Icon? Icon = null, string? Text = null,
            Font? Font = null, Alignment Alignment = Alignment.Start, TextTrimming Trimming = TextTrimming.None,
            int Mnemonic = -1, Shape Kind = Shape.Box, float Stroke = 0, TextWrapping Wrapping = TextWrapping.NoWrap);
    }
}
