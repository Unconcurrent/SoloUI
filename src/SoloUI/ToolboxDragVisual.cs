using System.Drawing;
using SoloUI.Text;
using SoloUI.Drawing;

namespace SoloUI;

internal sealed class ToolboxDragVisual(Bitmap image, SizeF size, Point hotspot) : IDisposable
{
    internal Bitmap Image { get; } = image;
    internal SizeF Size { get; } = size;
    internal Point Hotspot { get; } = hotspot;
    internal Control? Specimen { get; private init; }
    private Rectangle _visible;
    private Bitmap? _destinationImage;
    private (Control Owner, Theme Theme, Font Font, Color Foreground, (string? Title, Icon? Icon, WindowState? State) Caption)?
        _destinationAppearance;

    internal Bitmap? ImageAt(Control destination)
    {
        if (Specimen is not { Surface.Host.Frame: { } frame } specimen) { return null; }
        var caption = (specimen as Controls.TitleBar)?.CaptionWindow;
        var appearance = (destination, destination.EffectiveTheme, destination.Font, destination.ForeColor,
            (caption?.Title, caption?.Icon, caption?.State));
        if (_destinationAppearance == appearance) { return _destinationImage; }

        var replacement = frame.RenderToolboxSpecimen(specimen, _visible, destination);
        _destinationImage?.Dispose();
        _destinationImage = replacement;
        _destinationAppearance = appearance;
        return replacement;
    }

    internal static ToolboxDragVisual? Capture(Control specimen, PointF pressOrigin, PointF localPress)
    {
        if (specimen.Surface is not { Host.Frame: { Image: { } image } frame } surface) { return null; }
        var visible = Rectangle.Intersect(WindowFrame.ClipOf(specimen), new Rectangle(0, 0, image.Width, image.Height));
        if (frame.RenderToolboxSpecimen(specimen, visible) is not { } copy) { return null; }
        float scale = surface.Scale;
        var hotspot = new Point(LayoutRounding.PhysicalEdge(pressOrigin.X + localPress.X, scale) - visible.X,
            LayoutRounding.PhysicalEdge(pressOrigin.Y + localPress.Y, scale) - visible.Y);
        return new(copy, new SizeF(visible.Width / scale, visible.Height / scale), hotspot) { Specimen = specimen, _visible = visible };
    }

    public void Dispose()
    {
        _destinationImage?.Dispose();
        Image.Dispose();
    }
}
