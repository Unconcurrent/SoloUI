using System.Xml.Linq;

namespace SoloUI.Drawing;

internal static class SvgGeometry
{
    internal static DrawingPath Read(XElement element)
    {
        string name = element.Name.LocalName;
        if (name == "path") { return SvgPathReader.Parse((string?)element.Attribute("d") ?? string.Empty); }
        DrawingPath path = new();
        switch (name)
        {
            case "line":
                path.MoveTo(new(Get(element, "x1"), Get(element, "y1")));
                path.LineTo(new(Get(element, "x2"), Get(element, "y2")));
                break;
            case "polyline":
            case "polygon":
                SvgNumbers points = new((string?)element.Attribute("points") ?? string.Empty);
                if (points.End) { break; }
                path.MoveTo(new(points.Read(), points.Read()));
                while (!points.End) { path.LineTo(new(points.Read(), points.Read())); }
                if (name == "polygon") { path.Close(); }
                break;
            case "rect": Rectangle(path, element); break;
            case "circle":
            case "ellipse":
                float x = Get(element, "cx");
                float y = Get(element, "cy");
                float rx = Get(element, name == "circle" ? "r" : "rx", nonnegative: true);
                float ry = name == "circle" ? rx : Get(element, "ry", nonnegative: true);
                if (rx == 0 || ry == 0) { break; }
                path.MoveTo(new(x + rx, y));
                path.ArcTo(new(rx, ry), 0, false, true, new(x, y + ry));
                path.ArcTo(new(rx, ry), 0, false, true, new(x - rx, y));
                path.ArcTo(new(rx, ry), 0, false, true, new(x, y - ry));
                path.ArcTo(new(rx, ry), 0, false, true, new(x + rx, y));
                path.Close();
                break;
            default: throw new InvalidDataException("Unsupported SVG geometry.");
        }
        return path;
    }

    internal static float Number(string value, bool nonnegative = false)
    {
        ReadOnlySpan<char> text = value.AsSpan().Trim();
        if (text.EndsWith("px", StringComparison.Ordinal)) { text = text[..^2]; }
        SvgNumbers numbers = new(text);
        float result = numbers.Read();
        if (!numbers.End || (nonnegative && result < 0)) { throw new InvalidDataException("Invalid SVG dimension."); }
        return result;
    }

    internal static float Get(XElement element, string attribute, bool nonnegative = false)
        => element.Attribute(attribute) is { } value ? Number(value.Value, nonnegative) : 0;

    private static void Rectangle(DrawingPath path, XElement element)
    {
        float x = Get(element, "x");
        float y = Get(element, "y");
        float width = Get(element, "width", nonnegative: true);
        float height = Get(element, "height", nonnegative: true);
        if (width == 0 || height == 0) { return; }
        float rx = Get(element, "rx", nonnegative: true);
        float ry = element.Attribute("ry") is null ? rx : Get(element, "ry", nonnegative: true);
        if (element.Attribute("rx") is null) { rx = ry; }
        rx = Math.Min(rx, width / 2);
        ry = Math.Min(ry, height / 2);
        path.MoveTo(new(x + rx, y));
        path.LineTo(new(x + width - rx, y));
        path.ArcTo(new(rx, ry), 0, false, true, new(x + width, y + ry));
        path.LineTo(new(x + width, y + height - ry));
        path.ArcTo(new(rx, ry), 0, false, true, new(x + width - rx, y + height));
        path.LineTo(new(x + rx, y + height));
        path.ArcTo(new(rx, ry), 0, false, true, new(x, y + height - ry));
        path.LineTo(new(x, y + ry));
        path.ArcTo(new(rx, ry), 0, false, true, new(x + rx, y));
        path.Close();
    }
}
