using System.Drawing;
using System.Xml;
using System.Xml.Linq;

namespace SoloUI.Drawing;

internal sealed record SvgDocument(RectangleF ViewBox, SvgElement[] Elements)
{
    internal static SvgDocument Parse(string text)
    {
        using StringReader input = new(text);
        using XmlReader reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = false,
        });
        XDocument document = XDocument.Load(reader);
        foreach (XNode node in document.Nodes())
        {
            if (node is XProcessingInstruction) { throw new InvalidDataException("SVG processing instructions are unsupported."); }
        }
        XElement root = document.Root ?? throw new InvalidDataException("SVG has no root element.");
        if (root.Name.LocalName != "svg") { throw new InvalidDataException("The root element must be SVG."); }
        RectangleF viewBox;
        if (root.Attribute("viewBox") is { } attribute)
        {
            SvgNumbers numbers = new(attribute.Value);
            viewBox = new(numbers.Read(), numbers.Read(), numbers.Read(), numbers.Read());
            if (!numbers.End) { throw new InvalidDataException("Invalid SVG viewBox."); }
        }
        else { viewBox = new(0, 0, SvgGeometry.Get(root, "width", true), SvgGeometry.Get(root, "height", true)); }
        if (viewBox.Width <= 0 || viewBox.Height <= 0) { throw new InvalidDataException("SVG needs positive viewBox dimensions."); }
        List<SvgElement> elements = [];
        Visit(root, SvgStyle.Default, DeviceTransform.Identity, elements, 0);
        return new(viewBox, elements.ToArray());
    }

    private static void Visit(XElement element, SvgStyle inherited, DeviceTransform parent, List<SvgElement> elements, int depth)
    {
        if (depth > 64) { throw new InvalidDataException("SVG groups are nested too deeply."); }
        if (element.Name.NamespaceName is not ("" or "http://www.w3.org/2000/svg"))
        {
            throw new InvalidDataException("Unsupported SVG namespace.");
        }
        string name = element.Name.LocalName;
        if (name is "title" or "desc") { return; }
        ValidateAttributes(element);
        SvgStyle style = inherited.Apply(element);
        DeviceTransform transform = parent;
        if (element.Attribute("transform") is { } attribute)
        {
            transform = DeviceTransform.Multiply(parent, SvgTransforms.Parse(attribute.Value));
            if (!transform.IsFinite) { throw new InvalidDataException("SVG transform exceeds supported coordinates."); }
        }
        if (name is "svg" or "g")
        {
            if (depth > 0 && name == "svg") { throw new InvalidDataException("Nested SVG viewports are unsupported."); }
            foreach (XNode child in element.Nodes())
            {
                if (child is XElement shape) { Visit(shape, style, transform, elements, depth + 1); }
                else if (child is not XText text || !string.IsNullOrWhiteSpace(text.Value))
                {
                    throw new InvalidDataException("Unsupported SVG content.");
                }
            }
            return;
        }
        if (element.HasElements || !string.IsNullOrWhiteSpace(element.Value))
        {
            throw new InvalidDataException("SVG shapes cannot contain other content.");
        }
        elements.Add(new(SvgGeometry.Read(element), transform, style));
    }

    private static void ValidateAttributes(XElement element)
    {
        foreach (XAttribute attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration) { continue; }
            if (attribute.Name.NamespaceName.Length != 0) { throw new InvalidDataException("Unsupported SVG attribute namespace."); }
            string name = attribute.Name.LocalName;
            if (name is "fill" or "stroke" or "color" or "stroke-width" or "stroke-linecap" or "stroke-linejoin"
                or "fill-rule" or "fill-opacity" or "stroke-opacity" or "transform" or "id") { continue; }
            if (name == "stroke-miterlimit" && SvgGeometry.Number(attribute.Value) == 4) { continue; }
            if (name == "opacity" && SvgGeometry.Number(attribute.Value) == 1) { continue; }
            if (name == "preserveAspectRatio" && attribute.Value.Trim() is "xMidYMid" or "xMidYMid meet") { continue; }
            bool allowed = element.Name.LocalName switch
            {
                "svg" => name is "width" or "height" or "viewBox" or "version",
                "path" => name == "d",
                "line" => name is "x1" or "x2" or "y1" or "y2",
                "circle" => name is "cx" or "cy" or "r",
                "ellipse" => name is "cx" or "cy" or "rx" or "ry",
                "rect" => name is "x" or "y" or "width" or "height" or "rx" or "ry",
                "polyline" or "polygon" => name == "points",
                _ => false,
            };
            if (!allowed) { throw new InvalidDataException("Unsupported SVG attribute: " + name + "."); }
        }
    }
}

internal sealed record SvgElement(DrawingPath Path, DeviceTransform Transform, SvgStyle Style);
