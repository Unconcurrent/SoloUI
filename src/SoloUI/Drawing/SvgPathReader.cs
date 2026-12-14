using System.Drawing;

namespace SoloUI.Drawing;

internal static class SvgPathReader
{
    internal static DrawingPath Parse(string text)
    {
        DrawingPath path = new();
        SvgNumbers numbers = new(text);
        PointF current = default;
        PointF start = default;
        PointF control = default;
        char command = '\0';
        char previous = '\0';
        while (!numbers.End)
        {
            if (char.IsAsciiLetter(numbers.Peek)) { command = numbers.Take(); }
            else if (command == '\0') { throw new InvalidDataException("An SVG path must begin with a command."); }
            bool relative = char.IsAsciiLetterLower(command);
            PointF origin = relative ? current : default;
            char kind = char.ToUpperInvariant(command);
            if (previous == '\0' && kind != 'M') { throw new InvalidDataException("An SVG path must begin with moveto."); }
            switch (kind)
            {
                case 'M':
                    current = Point(ref numbers, origin);
                    path.MoveTo(current);
                    start = current;
                    command = relative ? 'l' : 'L';
                    break;
                case 'L':
                    current = Point(ref numbers, origin);
                    path.LineTo(current);
                    break;
                case 'H':
                    current = new(origin.X + numbers.Read(), current.Y);
                    path.LineTo(current);
                    break;
                case 'V':
                    current = new(current.X, origin.Y + numbers.Read());
                    path.LineTo(current);
                    break;
                case 'Q':
                case 'T':
                    control = kind == 'Q' ? Point(ref numbers, origin)
                        : previous is 'Q' or 'T' ? Reflect(current, control) : current;
                    current = Point(ref numbers, origin);
                    path.QuadraticTo(control, current);
                    break;
                case 'C':
                case 'S':
                    PointF first = kind == 'C' ? Point(ref numbers, origin)
                        : previous is 'C' or 'S' ? Reflect(current, control) : current;
                    control = Point(ref numbers, origin);
                    current = Point(ref numbers, origin);
                    path.CubicTo(first, control, current);
                    break;
                case 'A':
                    SizeF radii = new(numbers.Read(), numbers.Read());
                    float rotation = numbers.Read();
                    bool large = numbers.Flag();
                    bool sweep = numbers.Flag();
                    current = Point(ref numbers, origin);
                    path.ArcTo(radii, rotation, large, sweep, current);
                    break;
                case 'Z':
                    path.Close();
                    current = start;
                    command = '\0';
                    break;
                default: throw new InvalidDataException("Unsupported SVG path command.");
            }
            previous = kind;
        }
        return path;
    }

    private static PointF Point(ref SvgNumbers numbers, PointF origin) => new(origin.X + numbers.Read(), origin.Y + numbers.Read());
    private static PointF Reflect(PointF around, PointF point) => new((2 * around.X) - point.X, (2 * around.Y) - point.Y);
}
