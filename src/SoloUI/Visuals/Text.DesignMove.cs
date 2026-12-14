using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Text;

namespace SoloUI.Visuals;

public partial class Text
{
    internal SizeF MeasureDesignMove(Control owner, TextRenderer renderer, float width)
    {
        var font = FontFor(owner, owner.EffectiveTheme, owner.Font);
        using var prepared = PrepareLayout(renderer, font, LayoutOptions(renderer, font, width, TextTrimming.None));
        return new((float)prepared.Value.Width, (float)prepared.Value.Height);
    }

    internal TextLruCache<TextLayoutCache.Key, TextLayoutBuffer>.Lease PrepareDesignGeometry(Control owner,
        in PaintContext context, TextRenderer renderer, RectangleF bounds, PointF offset, out DevicePoint origin,
        Alignment? alignment = null)
    {
        var font = FontFor(owner, context.Theme, context.Font);
        var prepared = PrepareLayout(renderer, font, LayoutOptions(renderer, font, bounds.Width, Trimming, alignment));
        origin = Placement(prepared.Value, bounds, offset, alignment);
        return prepared;
    }

    internal void PaintDesignMove(Control owner, in PaintContext context, TextRenderer renderer, RectangleF bounds,
        PointF? scroll = null, Color? foreground = null, Alignment? alignment = null)
    {
        using var prepared = PrepareDesignGeometry(owner, context, renderer, bounds, scroll ?? ScrollOffset, out var origin, alignment);
        PaintPrepared(owner, context, renderer, prepared.Value, bounds, origin, foreground);
    }
}
