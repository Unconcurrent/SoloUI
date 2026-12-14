using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Visuals;

namespace SoloUI.Controls;

public sealed partial class VirtualGridView
{
    private void PrepareTileIndicators(PreparedRectangles marks, in PreparationContext context)
    {
        int focus = HasKeyboardFocus ? FocusedIndex : -1;
        var viewport = ItemViewport;
        if (viewport.IsEmpty || (focus < 0 && SelectedCount == 0)) { return; }

        Color selection = ReceivesKeyboard ? context.Theme.Selection : context.Theme.InactiveSelection;
        marks.ClipTo(in viewport);
        foreach (var item in RealizedItems)
        {
            if (!IsPresented(item) || !item.Bounds.IntersectsWith(viewport)) { continue; }
            bool selected = selection.A != 0 && IsSelected(item.Index);
            if (selected) { PrepareSelection(marks, in context, item.Bounds, selection); }
            if (item.Index == focus) { PrepareGridFocus(marks, in context, item.Bounds); }
        }
    }

    private static void PrepareSelection(PreparedRectangles marks, in PreparationContext context, RectangleF bounds, Color fill)
    {
        var edges = PixelGeometry.RoundBounds(bounds, context.PaintOrigin, context.Scale);
        long width = (long)edges.Right - edges.Left;
        long height = (long)edges.Bottom - edges.Top;
        if (width <= 0 || height <= 0) { return; }

        // Both keyline colors remain visible as an edge even when an item's actual paint is unknown.
        float pixel = 1 / context.Scale;
        if (width == 1)
        {
            float keyLength = Math.Min(bounds.Height / 3, 3);
            if (height > 1)
            {
                var edge = new RectangleF(bounds.X, bounds.Y, bounds.Width, Math.Max(pixel, keyLength));
                marks.AddFill(in edge, Color.Black);
                edge.Y = bounds.Bottom - edge.Height;
                marks.AddFill(in edge, Color.White);
                bounds.Y += edge.Height;
                bounds.Height = Math.Max(0, bounds.Height - (2 * edge.Height));
            }
            marks.AddFill(in bounds, fill);
            return;
        }

        if (width == 2)
        {
            marks.AddFill(new(bounds.X, bounds.Y, pixel, bounds.Height), fill);
            // On a two-pixel tile the edge shares one column, leaving the other for the authored color.
            float split = height == 1 ? bounds.Height : bounds.Height / 2;
            marks.AddFill(new(bounds.X + pixel, bounds.Y, pixel, split), Color.Black);
            marks.AddFill(new(bounds.X + pixel, bounds.Y + split, pixel, bounds.Height - split), Color.White);
            return;
        }

        float stripe = Math.Max(pixel, Math.Min(3, bounds.Width - (2 * pixel)));
        marks.AddFill(new(bounds.X, bounds.Y, stripe, bounds.Height), fill);
        marks.AddFill(new(bounds.X + stripe, bounds.Y, pixel, bounds.Height), Color.Black);
        marks.AddFill(new(bounds.X + stripe + pixel, bounds.Y, pixel, bounds.Height), Color.White);
    }

    private static void PrepareGridFocus(PreparedRectangles marks, in PreparationContext context, RectangleF bounds)
    {
        var theme = context.Theme;
        float width = theme.Metrics.FocusRingWidth;
        if (width <= 0 || theme.Ring.A == 0) { return; }

        float pixel = 1 / context.Scale;
        float inset = 3 + (3 * pixel);
        float stroke = Math.Max(1, LayoutRounding.PhysicalEdge(width, context.Scale)) * pixel;
        if (Math.Min(bounds.Width, bounds.Height) <= 2 * (inset + stroke + (2 * pixel)))
        {
            // A narrow tile still has a focus cue without erasing its entire leading marker.
            bounds.Height = Math.Min(bounds.Height, stroke);
            marks.AddFill(in bounds, theme.Ring);
            return;
        }

        bounds.Inflate(-inset, -inset);
        marks.AddOutline(in bounds, Color.Black, pixel);
        bounds.Inflate(-pixel, -pixel);
        marks.AddOutline(in bounds, theme.Ring, width);
        bounds.Inflate(-stroke, -stroke);
        marks.AddOutline(in bounds, Color.White, pixel);
    }
}
