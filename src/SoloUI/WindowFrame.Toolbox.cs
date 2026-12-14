using System.Drawing;
using SoloUI.Drawing;

namespace SoloUI;

internal sealed partial class WindowFrame
{
    internal Bitmap? RenderToolboxSpecimen(Control specimen, Rectangle visible, Control? destination = null)
    {
        if (specimen.Surface != _host.Root || PaintVersion == 0 ||
            visible.Width <= 0 || visible.Height <= 0 || _designMove is not null)
        {
            return null;
        }
        return RenderToolboxBitmap(specimen, visible, destination);
    }

    internal Bitmap? RenderStagedToolboxButton(Control specimen, Control destination)
    {
        if (specimen.Surface != _host.Root || _host.Native is not null || !specimen.IsStockDesignButton() ||
            specimen.PhysicalBounds is not { Width: > 0, Height: > 0 } bounds) { return null; }
        return RenderToolboxBitmap(specimen, bounds, destination);
    }

    private Bitmap? RenderToolboxBitmap(Control specimen, Rectangle visible, Control? destination)
    {
        var bounds = new Rectangle(0, 0, visible.Width, visible.Height);
        var damage = new DamageRegion(1);
        damage.Add(bounds);
        var image = new Bitmap(bounds.Width, bounds.Height);
        bool rendered = false;
        try
        {
            float scale = _host.Root.Scale;
            Theme? theme = destination?.EffectiveTheme;
            var text = destination is null ? TextRenderer : destination.Surface?.Host?.Frame.TextRenderer;
            if (theme is not null && text?.Scale != scale)
            {
                // The bitmap uses the specimen's arranged pixels even when the destination has another scale.
                text = new Text.TextRenderer(_host.Application.TextLayouts, scale, theme);
            }
            var canvas = text is null ? new Canvas(image) { ProjectedTheme = theme } : new Canvas(image, text) { ProjectedTheme = theme };
            using var appearance = destination is null ? default : new Control.ToolboxAppearanceScope(specimen, destination);
            var shift = new Point(-visible.X, -visible.Y);
            rendered = Paint(specimen, canvas, scale, damage, shift, bounds);
            return rendered ? image : null;
        }
        finally
        {
            if (!rendered) { image.Dispose(); }
        }
    }
}
