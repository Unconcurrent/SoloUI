using System.Drawing;
using System.Globalization;
using System.Xml.Linq;

namespace SoloUI.Drawing;

internal readonly record struct SvgPaint(bool None, bool Current, Color Color)
{
    internal Color Resolve(Color supplied, SvgPaint current, float opacity)
    {
        Color color = Current ? current.Current ? supplied : current.Color : Color;
        return Color.FromArgb((int)MathF.Round(color.A * opacity), color);
    }

    internal static SvgPaint Parse(string text)
    {
        text = text.Trim();
        if (text == "none") { return new(true, false, Color.Transparent); }
        if (text == "currentColor") { return new(false, true, default); }
        if (text.StartsWith('#')) { return new(false, false, Hex(text.AsSpan(1))); }
        if (text.StartsWith("rgb(", StringComparison.Ordinal) || text.StartsWith("rgba(", StringComparison.Ordinal))
        {
            bool alpha = text[3] == 'a';
            int first = alpha ? 5 : 4;
            if (!text.EndsWith(')')) { throw new InvalidDataException("Invalid SVG colour."); }
            SvgNumbers numbers = new(text.AsSpan(first, text.Length - first - 1));
            int r = Component(numbers.Read());
            int g = Component(numbers.Read());
            int b = Component(numbers.Read());
            int a = alpha ? Component(numbers.Read() * 255) : 255;
            if (!numbers.End) { throw new InvalidDataException("Invalid SVG colour components."); }
            return new(false, false, Color.FromArgb(a, r, g, b));
        }
        Color named = Color.FromName(text);
        if (!named.IsKnownColor) { throw new InvalidDataException("Unsupported SVG colour."); }
        return new(false, false, named);
    }

    private static int Component(float value)
    {
        if (value < 0 || value > 255) { throw new InvalidDataException("SVG colour component exceeds its range."); }
        return (int)MathF.Round(value);
    }

    private static Color Hex(ReadOnlySpan<char> text)
    {
        Span<byte> components = stackalloc byte[4];
        components[3] = 255;
        bool shortForm = text.Length is 3 or 4;
        if (!shortForm && text.Length is not (6 or 8)) { throw new InvalidDataException("Invalid SVG hex colour."); }
        int count = shortForm ? text.Length : text.Length / 2;
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<char> number = shortForm ? text.Slice(i, 1) : text.Slice(i * 2, 2);
            if (!byte.TryParse(number, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte value))
            {
                throw new InvalidDataException("Invalid SVG hex colour.");
            }
            components[i] = shortForm ? (byte)(value * 17) : value;
        }
        return Color.FromArgb(components[3], components[0], components[1], components[2]);
    }
}

internal readonly record struct SvgStyle(SvgPaint Fill, SvgPaint Stroke, SvgPaint CurrentColor, float Width,
    float FillOpacity, float StrokeOpacity, FillRule Rule, LineCap Cap, LineJoin Join)
{
    internal static SvgStyle Default => new(new(false, false, Color.Black), new(true, false, Color.Transparent),
        new(false, true, default), 1, 1, 1, FillRule.NonZero, LineCap.Butt, LineJoin.Miter);

    internal SvgStyle Apply(XElement element)
    {
        SvgStyle style = this;
        foreach (XAttribute attribute in element.Attributes())
        {
            string value = attribute.Value;
            style = attribute.Name.LocalName switch
            {
                "fill" => style with { Fill = SvgPaint.Parse(value) },
                "stroke" => style with { Stroke = SvgPaint.Parse(value) },
                "color" => style with { CurrentColor = Current(value, style.CurrentColor) },
                "stroke-width" => style with { Width = SvgGeometry.Number(value, nonnegative: true) },
                "fill-opacity" => style with { FillOpacity = Opacity(value) },
                "stroke-opacity" => style with { StrokeOpacity = Opacity(value) },
                "fill-rule" => style with
                {
                    Rule = value switch
                    {
                        "nonzero" => FillRule.NonZero,
                        "evenodd" => FillRule.EvenOdd,
                        _ => throw new InvalidDataException("Unsupported SVG fill rule.")
                    }
                },
                "stroke-linecap" => style with
                {
                    Cap = value switch
                    {
                        "butt" => LineCap.Butt,
                        "round" => LineCap.Round,
                        "square" => LineCap.Square,
                        _ => throw new InvalidDataException("Unsupported SVG line cap.")
                    }
                },
                "stroke-linejoin" => style with
                {
                    Join = value switch
                    {
                        "miter" => LineJoin.Miter,
                        "round" => LineJoin.Round,
                        "bevel" => LineJoin.Bevel,
                        _ => throw new InvalidDataException("Unsupported SVG line join.")
                    }
                },
                _ => style,
            };
        }
        return style;
    }

    private static SvgPaint Current(string value, SvgPaint inherited)
    {
        SvgPaint paint = SvgPaint.Parse(value);
        if (paint.None) { throw new InvalidDataException("SVG color cannot be none."); }
        return paint.Current ? inherited : paint;
    }

    private static float Opacity(string value)
    {
        float amount = SvgGeometry.Number(value, nonnegative: true);
        if (amount > 1) { throw new InvalidDataException("SVG opacity exceeds one."); }
        return amount;
    }
}
