namespace SoloUI.Drawing;

internal static class SvgTransforms
{
    internal static DeviceTransform Parse(string text)
    {
        DeviceTransform result = DeviceTransform.Identity;
        ReadOnlySpan<char> remaining = text.AsSpan().Trim();
        while (!remaining.IsEmpty)
        {
            int open = remaining.IndexOf('(');
            int close = remaining.IndexOf(')');
            if (open <= 0 || close <= open) { throw new InvalidDataException("Invalid SVG transform."); }
            string name = remaining[..open].Trim().ToString();
            SvgNumbers numbers = new(remaining[(open + 1)..close]);
            DeviceTransform next = Read(name, ref numbers);
            if (!numbers.End) { throw new InvalidDataException("Too many SVG transform arguments."); }
            result = DeviceTransform.Multiply(result, next);
            if (!result.IsFinite) { throw new InvalidDataException("SVG transform exceeds supported coordinates."); }
            remaining = remaining[(close + 1)..].TrimStart();
            if (!remaining.IsEmpty && remaining[0] == ',') { remaining = remaining[1..].TrimStart(); }
        }
        return result;
    }

    private static DeviceTransform Read(string name, ref SvgNumbers numbers)
    {
        double first = numbers.Read();
        switch (name)
        {
            case "matrix": return new(first, numbers.Read(), numbers.Read(), numbers.Read(), numbers.Read(), numbers.Read());
            case "translate": return new(1, 0, 0, 1, first, numbers.End ? 0 : numbers.Read());
            case "scale": return new(first, 0, 0, numbers.End ? first : numbers.Read(), 0, 0);
            case "rotate":
                double radians = first * Math.PI / 180;
                double c = Math.Cos(radians);
                double s = Math.Sin(radians);
                DeviceTransform rotation = new(c, s, -s, c, 0, 0);
                if (numbers.End) { return rotation; }
                double x = numbers.Read();
                double y = numbers.Read();
                return new(c, s, -s, c, x - (c * x) + (s * y), y - (s * x) - (c * y));
            case "skewX": return new(1, 0, Math.Tan(first * Math.PI / 180), 1, 0, 0);
            case "skewY": return new(1, Math.Tan(first * Math.PI / 180), 0, 1, 0, 0);
            default: throw new InvalidDataException("Unsupported SVG transform.");
        }
    }
}
