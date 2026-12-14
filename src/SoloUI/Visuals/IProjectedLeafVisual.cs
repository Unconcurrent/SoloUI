using System.Drawing;

namespace SoloUI.Visuals;

// These visuals derive their pixels from the assigned box without arranging the live visual.
internal interface IProjectedLeafVisual
{
    SizeF Measure(SizeF available);
    void PaintProjected(in PaintContext context, in RectangleF bounds);
}
