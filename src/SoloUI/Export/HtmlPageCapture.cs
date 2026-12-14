using System.Drawing;
using System.Globalization;
using System.Net;
using System.Text;
using SoloUI.Controls;
using SoloUI.Drawing;
using static SoloUI.Export.HtmlDocument;

namespace SoloUI.Export;

internal sealed partial class HtmlPageCapture(HtmlDocument document, HtmlGeometry geometry, int pageNumber) : PageCapture
{
    private readonly StringBuilder _content = new();
    private Rectangle? _activeClip;
    private bool _drawing;
    private int _clipCount;

    internal string Finish()
    {
        CloseDrawing();
        var size = geometry.Size;
        var layout = geometry.LayoutSize;
        double left = (size.Width - layout.Width * geometry.Fit) / 2;
        double top = (size.Height - layout.Height * geometry.Fit) / 2;
        double scale = geometry.Fit / geometry.RasterScale;
        string scene = CssBox(left, top, layout.Width * (double)geometry.RasterScale, layout.Height * (double)geometry.RasterScale);
        return FormattableString.Invariant($"""
            <section class="page" aria-label="Page {pageNumber}" style="width:{Number(size.Width)}px;height:{Number(size.Height)}px">
            <div class="scene" style="{scene};transform:scale({Number(scale)})">
            {_content}</div></section>
            """);
    }

    internal override void Fill(Rectangle rectangle, uint color)
    {
        OpenDrawing();
        Append($"<rect {SvgBox(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height)} fill=\"{ColorValue(color)}\"/>");
    }

    internal override void Image(Bitmap image, Rectangle placement, Rectangle clip, bool link = false)
    {
        if (placement.Width <= 0 || placement.Height <= 0 || clip.Width <= 0 || clip.Height <= 0) { return; }
        OpenDrawing(clip);
        string data = EncodePng(image);
        string box = SvgBox(placement.X, placement.Y, placement.Width, placement.Height);
        Append($"<image {box} preserveAspectRatio=\"none\" href=\"data:image/png;base64,{data}\"/>");
        if (link) { AddLink(Rectangle.Intersect(placement, clip)); }
    }

    internal override void AddLink(RectangleF clip) => AddLink(clip, null);

    private void AddLink(RectangleF clip, string? label)
    {
        if (Control is not LinkLabel { LinkUri: { } uri } || clip.Width <= 0 || clip.Height <= 0) { return; }
        CloseDrawing();
        string box = CssBox(clip.X, clip.Y, clip.Width, clip.Height);
        string text = WebUtility.HtmlEncode(label ?? uri.AbsoluteUri);
        Append($"<a class=\"link\" href=\"{WebUtility.HtmlEncode(uri.AbsoluteUri)}\" aria-label=\"{text}\" style=\"{box}\"></a>");
    }

    internal override HtmlExportException Unsupported(string description) =>
        new(HtmlExportErrorKind.UnsupportedVisual, description, pageNumber, ControlName);

    private void OpenDrawing(Rectangle? clip = null)
    {
        if (!_drawing)
        {
            Append($"<svg class=\"art\" aria-hidden=\"true\" width=\"{geometry.Pixels.Width}\" height=\"{geometry.Pixels.Height}\">");
            _drawing = true;
        }
        if (_activeClip == clip) { return; }
        if (_activeClip.HasValue) { _content.Append("</g>"); }
        _activeClip = clip;
        if (clip is not { } bounds) { return; }
        string id = FormattableString.Invariant($"p{pageNumber}c{++_clipCount}");
        Append($"<defs><clipPath id=\"{id}\"><rect {SvgBox(bounds.X, bounds.Y, bounds.Width, bounds.Height)}/></clipPath></defs>");
        Append($"<g clip-path=\"url(#{id})\">");
    }

    private void CloseDrawing()
    {
        if (!_drawing) { return; }
        if (_activeClip.HasValue) { _content.Append("</g>"); }
        _content.Append("</svg>");
        _activeClip = null;
        _drawing = false;
    }

    private static string ColorValue(uint pixel)
    {
        uint alpha = pixel >> 24;
        byte red = Straight((pixel >> 16) & 255, alpha);
        byte green = Straight((pixel >> 8) & 255, alpha);
        byte blue = Straight(pixel & 255, alpha);
        return FormattableString.Invariant($"#{red:x2}{green:x2}{blue:x2}{alpha:x2}");
    }

    private static string CssBox(double x, double y, double width, double height) =>
        $"left:{Number(x)}px;top:{Number(y)}px;width:{Number(width)}px;height:{Number(height)}px";

    private static string SvgBox(double x, double y, double width, double height) =>
        $"x=\"{Number(x)}\" y=\"{Number(y)}\" width=\"{Number(width)}\" height=\"{Number(height)}\"";

    private void Append(FormattableString text) => _content.Append(text.ToString(CultureInfo.InvariantCulture));
}
