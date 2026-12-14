using System.Drawing;
using SoloUI.Drawing;
using SoloUI.Export;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    internal bool LayoutExportPage(SizeF layoutSize, float scale)
    {
        var surface = _host.Root;
        SizeF desired = surface.Root.Measure(layoutSize);
        float rounding = 1 / scale;
        if (desired.Width > layoutSize.Width + rounding || desired.Height > layoutSize.Height + rounding) { return false; }
        Layout(surface, layoutSize);
        return true;
    }

    internal void PaintExportPage(PageCapture page, Size pixels, float scale)
    {
        var renderer = TextRenderer ?? throw page.Unsupported("The export frame has retired.");
        var canvas = new Canvas(pixels, renderer) { ExportCapture = page };
        var damage = new DamageRegion(1);
        damage.Add(new Rectangle(Point.Empty, pixels));
        _ = Paint(_host.Root.Root, canvas, scale, damage);
    }
}
