using System.Drawing;
using System.Globalization;
using System.Text;
using SoloUI.Controls;
using SoloUI.Drawing;
using static SoloUI.Export.PdfObjects;

namespace SoloUI.Export;

internal sealed partial class PdfPageCapture(PdfDocument document, PdfObjects objects, PdfGeometry geometry, int pageNumber) : PageCapture
{
    private readonly PdfDocument _document = document;
    private readonly StringBuilder _content = new();
    private readonly Dictionary<byte, int> _alpha = [];
    private readonly List<int> _images = [];
    private readonly HashSet<int> _forms = [];
    private readonly List<(Rectangle Bounds, string Commands)> _textForms = [];
    private readonly List<int> _annotations = [];
    private PointF _origin;
    private Rectangle? _flowSlice;

    internal int PageNumber => pageNumber;
    internal Rectangle? ObservationBounds { get; set; }
    internal PdfExportException? ObservationFailure { get; private set; }
    internal void SetFlowSlice(Rectangle? slice) => _flowSlice = slice;

    internal void BeginRegion(RectangleF clip, PointF origin)
    {
        _origin = origin;
        Command($"q {Number(clip.X)} {Number(geometry.Paper.Height - clip.Bottom)} {Number(clip.Width)} {Number(clip.Height)} re W n");
        string pixels = Number(geometry.PointsPerPixel);
        Command($"{pixels} 0 0 -{pixels} {Number(origin.X)} {Number(geometry.Paper.Height - origin.Y)} cm");
    }

    internal void EndRegion() => _content.Append("Q\n");

    internal override void Fill(Rectangle rectangle, uint premultipliedColor)
    {
        _content.Append("q\n");
        SetColor(premultipliedColor);
        Command($"{Box(rectangle)} re f Q");
    }

    internal override void Image(Bitmap image, Rectangle placement, Rectangle clip, bool link = false)
    {
        if (placement.Width <= 0 || placement.Height <= 0 || clip.Width <= 0 || clip.Height <= 0) { return; }
        var pixels = image.Pixels;
        int count = pixels.Length / 4;
        var colors = new byte[count * 3];
        var opacity = new byte[count];
        bool transparent = false;
        for (int i = 0; i < count; i++)
        {
            int pixel = i * 4;
            byte alpha = pixels[pixel + 3];
            opacity[i] = alpha;
            transparent |= alpha != 255;
            colors[i * 3] = Straight(pixels[pixel + 2], alpha);
            colors[i * 3 + 1] = Straight(pixels[pixel + 1], alpha);
            colors[i * 3 + 2] = Straight(pixels[pixel], alpha);
        }
        string bounds = FormattableString.Invariant($"/Width {image.Width} /Height {image.Height} /BitsPerComponent 8");
        int mask = transparent ? objects.Stream($"/Type /XObject /Subtype /Image {bounds} /ColorSpace /DeviceGray", opacity) : 0;
        string softMask = mask == 0 ? "" : FormattableString.Invariant($" /SMask {mask} 0 R");
        int imageObject = objects.Stream($"/Type /XObject /Subtype /Image {bounds} /ColorSpace /DeviceRGB{softMask}", colors);
        _images.Add(imageObject);
        BeginClip(clip);
        Command($"{placement.Width} 0 0 {-placement.Height} {placement.X} {placement.Bottom} cm /Im{_images.Count} Do Q");
        if (link) { AddLink(Rectangle.Intersect(placement, clip)); }
    }

    internal override void AddLink(RectangleF clip)
    {
        if (Control is not LinkLabel { LinkUri: { } uri } || clip.Width <= 0 || clip.Height <= 0) { return; }
        float unit = geometry.PointsPerPixel;
        RectangleF media = RectangleF.FromLTRB(
            _origin.X + clip.Left * unit, _origin.Y + clip.Top * unit,
            _origin.X + clip.Right * unit, _origin.Y + clip.Bottom * unit);
        media = RectangleF.Intersect(media, geometry.Content);
        if (media.Width <= 0 || media.Height <= 0) { return; }
        string rect = $"{Number(media.Left)} {Number(geometry.Paper.Height - media.Bottom)} " +
            $"{Number(media.Right)} {Number(geometry.Paper.Height - media.Top)}";
        string destination = Convert.ToHexString(Encoding.UTF8.GetBytes(uri.AbsoluteUri));
        string action = $"/A << /S /URI /URI <{destination}> >>";
        _annotations.Add(objects.Add($"<< /Type /Annot /Subtype /Link /Rect [{rect}] /Border [0 0 0] {action} >>"));
    }

    internal int Write(int parent, string fonts)
    {
        var resources = new StringBuilder($"/Font << {fonts}>>");
        resources.Append(" /ExtGState << ");
        foreach (var pair in _alpha) { resources.Append(CultureInfo.InvariantCulture, $"/A{pair.Key} {pair.Value} 0 R "); }
        resources.Append(">> /XObject << ");
        for (int index = 0; index < _images.Count; index++)
        {
            resources.Append(CultureInfo.InvariantCulture, $"/Im{index + 1} {_images[index]} 0 R ");
        }
        foreach (int form in _forms) { resources.Append(CultureInfo.InvariantCulture, $"/G{form} {form} 0 R "); }
        if (_textForms.Count > 0)
        {
            int inner = objects.Add($"<< {resources}>> >>");
            for (int index = 0; index < _textForms.Count; index++)
            {
                var (bounds, commands) = _textForms[index];
                string dictionary = FormattableString.Invariant($"""
                    /Type /XObject /Subtype /Form /FormType 1 /Resources {inner} 0 R
                    /BBox [{bounds.Left} {bounds.Top} {bounds.Right} {bounds.Bottom}]
                    """);
                int form = objects.Stream(dictionary, Encoding.ASCII.GetBytes(commands));
                resources.Append(CultureInfo.InvariantCulture, $"/T{index + 1} {form} 0 R ");
            }
        }
        resources.Append(">>");
        int stream = objects.Stream("", Encoding.ASCII.GetBytes(_content.ToString()));
        var annotations = new StringBuilder();
        foreach (int id in _annotations) { annotations.Append(CultureInfo.InvariantCulture, $"{id} 0 R "); }
        return objects.Add(FormattableString.Invariant($"""
            << /Type /Page /Parent {parent} 0 R /MediaBox [0 0 {Number(geometry.Paper.Width)} {Number(geometry.Paper.Height)}]
            /Resources << {resources} >> /Annots [{annotations}] /Contents {stream} 0 R >>
            """));
    }

    internal override PdfExportException Unsupported(string description) =>
        new(PdfExportErrorKind.UnsupportedVisual, description, pageNumber, ControlName);

    internal override void CannotRecord(string description) => CannotRecord(Unsupported(description));

    internal void CannotRecord(PdfExportException error)
    {
        if (ObservationBounds is null) { throw error; }
        ObservationFailure ??= error;
    }
    private void SetColor(uint premultiplied, bool stroke = false)
    {
        byte alpha = (byte)(premultiplied >> 24);
        string red = Number(Straight((premultiplied >> 16) & 255, alpha) / 255d);
        string green = Number(Straight((premultiplied >> 8) & 255, alpha) / 255d);
        string blue = Number(Straight(premultiplied & 255, alpha) / 255d);
        if (!_alpha.ContainsKey(alpha))
        {
            string opacity = Number(alpha / 255d);
            _alpha.Add(alpha, objects.Add($"<< /Type /ExtGState /ca {opacity} /CA {opacity} >>"));
        }
        Command($"/A{alpha} gs {red} {green} {blue} {(stroke ? "RG" : "rg")}");
    }

    private void BeginClip(Rectangle clip) => Command($"q {Box(clip)} re W n");
    private static string Box(Rectangle box) => FormattableString.Invariant($"{box.X} {box.Y} {box.Width} {box.Height}");
    private void Command(FormattableString content) => _content.Append(content.ToString(CultureInfo.InvariantCulture)).Append('\n');
}
