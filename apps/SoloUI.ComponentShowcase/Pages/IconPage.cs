using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloUI.ComponentShowcase.Pages;

internal static class IconPage
{
    internal static Control Create()
    {
        string[] names = ["search", "play", "pause", "skip-forward", "heart", "folder", "list-music", "settings"];
        Icon[] icons = new Icon[names.Length];
        for (int i = 0; i < names.Length; i++) { icons[i] = Lucide.Get(names[i]); }
        var imported = Icon.FromSvg("<svg viewBox='0 0 32 16'><rect width='16' height='16' fill='#ef4444'/>"
            + "<circle cx='24' cy='8' r='7' fill='currentColor'/></svg>");
        Icon coloured = imported.Value;
        PaintBox canvas = new() { Size = new(440, 240) };
        canvas.Paint += (object _, in PaintContext p) =>
        {
            for (int row = 0; row < 3; row++)
            {
                float size = row switch { 0 => p.Theme.Metrics.SmallIconSize, 1 => p.Theme.Metrics.IconSize, _ => 32 };
                for (int i = 0; i < icons.Length; i++)
                {
                    p.Canvas.DrawIcon(icons[i], new(12 + (i * 52), 12 + (row * 52), size, size), p.Theme.Foreground);
                }
            }
            p.Canvas.DrawIcon(coloured, new(12, 178, 112, 56), p.Theme.Primary);
            p.Canvas.DrawIcon(coloured, new(156, 178, 112, 56), p.Theme.Foreground);
            return default;
        };
        return new StackPanel
        {
            Padding = new(16),
            Spacing = 12,
            Controls =
            [
                new Label { Text = "Lucide: SmallIconSize, IconSize and 32 logical units" }, canvas,
                new Label { Text = "The SVG red square retains its colour; the circle follows the supplied theme colour." },
                new Label { Text = Lucide.Names.Count + " bundled icons use the same managed rasterizer." },
            ],
        };
    }
}
