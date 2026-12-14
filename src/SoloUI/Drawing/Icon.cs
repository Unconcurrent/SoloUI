using System.Drawing;
using System.Xml;

namespace SoloUI.Drawing;

/// <summary>Immutable bitmap artwork or parsed SVG geometry shared by controls and canvases.</summary>
public sealed partial class Icon
{
    private Icon(Bitmap bitmap) { Image = bitmap; Size = new(bitmap.Width, bitmap.Height); }
    internal Icon(SvgDocument vector, bool catalogue = false)
    {
        Vector = vector;
        IsCatalogue = catalogue;
        Size = vector.ViewBox.Size;
    }

    /// <summary>Gets the artwork's unscaled dimensions, which determine its aspect ratio.</summary>
    public SizeF Size { get; }
    internal Bitmap? Image { get; }
    internal SvgDocument? Vector { get; }
    internal bool IsCatalogue { get; }
    /// <summary>Gets the original input, or null when the icon was copied from pixels with no remaining origin.</summary>
    public ArtworkOrigin? Origin { get; internal init; }

    /// <summary>Copies an image's premultiplied pixels independently of subsequent mutation or disposal.</summary>
    public static Icon FromBitmap(Bitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        return new(new Bitmap(bitmap.Width, bitmap.Height, bitmap.Pixels)) { Origin = bitmap.Origin };
    }

    /// <summary>Parses supported SVG geometry. Unsupported syntax and invalid data return an explicit failure.</summary>
    /// <remarks>Supports paths, basic shapes, groups, affine transforms, solid fills/strokes and currentColor.</remarks>
    public static Result<Icon, ImageDecodeException> FromSvg(string svg)
    {
        ArgumentNullException.ThrowIfNull(svg);
        try { return new(new Icon(SvgDocument.Parse(svg)) { Origin = new(ArtworkOriginKind.Svg, svg, isVector: true) }); }
        catch (XmlException error) { return Invalid(error); }
        catch (InvalidDataException error) { return Invalid(error); }
        catch (ArgumentException error) { return Invalid(error); }
        catch (OverflowException error) { return Invalid(error); }
    }

    internal Bitmap Render(int edge)
    {
        var bitmap = new Bitmap(edge, edge);
        var canvas = new Canvas(bitmap);
        Rectangle[] damage = [new(0, 0, edge, edge)];
        canvas.BeginPaint(Point.Empty, 1, damage);
        try
        {
            canvas.DrawIconArtwork(this, 0, 0, edge, edge, edge / 24f, Color.Black);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
        finally { canvas.AbortPaint(); }
    }

    private static Result<Icon, ImageDecodeException> Invalid(Exception error)
        => new(new ImageDecodeException("The SVG icon could not be imported.", error));
}
