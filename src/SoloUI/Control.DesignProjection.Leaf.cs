using System.Drawing;
using SoloUI.Controls;
using SoloUI.Visuals;

namespace SoloUI;

public abstract partial class Control
{
    // These stock controls measure by composition. A derived control may change its measure or arrange policy.
    internal bool CanProjectComposedLeaf
    {
        get
        {
            var type = GetType();
            if (type != typeof(ProgressBar) && type != typeof(Separator) && type != typeof(Image) &&
                this is not PaintBox { CanProjectEmptyPaintBox: true }) { return false; }
            if (!Children.IsEmpty || CompositionIfAny is not { } composition) { return false; }
            foreach (var entry in composition.Parts)
            {
                if (entry.Part is not IProjectedLeafVisual || entry.Layer == CompositionLayer.Overlay) { return false; }
            }
            return true;
        }
    }

    private SizeF MeasureProjectedLeaf(SizeF available)
    {
        var padding = Padding;
        var inner = padding.Inset(available);
        var size = SizeF.Empty;
        if (CompositionIfAny is { } composition)
        {
            foreach (var entry in composition.Parts)
            {
                if (entry.Layer != CompositionLayer.Content || entry.Part is not IProjectedLeafVisual part) { continue; }
                var desired = part.Measure(inner);
                size = new(Math.Max(size.Width, desired.Width), Math.Max(size.Height, desired.Height));
            }
        }
        return padding.Outset(size);
    }

    internal void PaintProjectedLeaf(in PaintContext context, RectangleF bounds)
    {
        if (CompositionIfAny is not { } composition) { return; }
        if (!composition.HasVisualLayer(CompositionLayer.Background))
        {
            PaintFrameBackground(context, bounds);
        }

        PaintLayer(CompositionLayer.Background, in context, in bounds);
        var inset = Padding.Inset(bounds.Size);
        var content = new RectangleF(Padding.Left, Padding.Top, inset.Width, inset.Height);
        PaintLayer(CompositionLayer.Content, in context, in content);

        void PaintLayer(CompositionLayer layer, in PaintContext context, in RectangleF box)
        {
            foreach (var entry in composition.Parts)
            {
                if (entry.Layer == layer && entry.Part is IProjectedLeafVisual part)
                {
                    part.PaintProjected(in context, in box);
                }
            }
        }
    }
}
