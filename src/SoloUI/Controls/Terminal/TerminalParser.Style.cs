namespace SoloUI.Controls.Terminal;

internal sealed partial class TerminalParser
{
    private void ApplyStyle(ReadOnlySpan<int> parameters, ReadOnlySpan<byte> separators)
    {
        var style = Screen.Style;
        for (int index = 0; index < parameters.Length; index++)
        {
            int code = parameters[index];
            if (separators[index] == ':')
            {
                int start = index++;
                while (separators[index] == ':') { index++; }
                style = ApplySubparameters(style, code, parameters.Slice(start + 1, index - start));
                continue;
            }
            if (code == 0) { style = default; continue; }
            if (code is 38 or 48 or 58)
            {
                if (ReadColor(parameters, ref index) is { } color)
                {
                    style = SetColor(style, code, color);
                }
                continue;
            }

            style = code switch
            {
                >= 30 and <= 37 => style with { Foreground = TerminalColor.Palette(code - 30) },
                >= 40 and <= 47 => style with { Background = TerminalColor.Palette(code - 40) },
                >= 90 and <= 97 => style with { Foreground = TerminalColor.Palette(code - 90 + 8) },
                >= 100 and <= 107 => style with { Background = TerminalColor.Palette(code - 100 + 8) },
                4 => SetUnderline(style, 1),
                24 => SetUnderline(style, 0),
                39 => style with { Foreground = default },
                49 => style with { Background = default },
                59 => SetColor(style, 58, default),
                _ => style with { Effects = ApplyEffect(style.Effects, code) },
            };
        }
        Screen.Style = style;
    }

    private static CellStyle ApplySubparameters(CellStyle style, int code, ReadOnlySpan<int> values)
    {
        if (code == 4)
        {
            return values.Length == 1 ? SetUnderline(style, values[0]) : style;
        }
        if (code is not (38 or 48 or 58)) { return style; }
        if (values.Length == 2 && values[0] == 5)
        {
            var indexed = TerminalColor.Palette(values[1]);
            return SetColor(style, code, indexed);
        }
        if (values[0] != 2 || values.Length < 4 || (values.Length > 4 && values[1] != 0)) { return style; }
        int first = values.Length == 4 ? 1 : 2;
        var rgb = TerminalColor.Rgb(values[first], values[first + 1], values[first + 2]);
        return SetColor(style, code, rgb);
    }

    private static TerminalColor? ReadColor(ReadOnlySpan<int> parameters, ref int index)
    {
        if (++index >= parameters.Length) { return null; }
        if (parameters[index] == 5 && index + 1 < parameters.Length) { return TerminalColor.Palette(parameters[++index]); }
        int count = parameters[index] switch { 2 => 3, 5 => 1, _ => 0 };
        if (index + count >= parameters.Length)
        {
            index = parameters.Length - 1;
            return null;
        }
        if (count != 3) { return null; }
        var color = TerminalColor.Rgb(parameters[index + 1], parameters[index + 2], parameters[index + 3]);
        index += 3;
        return color;
    }

    private static CellStyle SetColor(CellStyle style, int code, TerminalColor color) => code switch
    {
        38 => style with { Foreground = color },
        48 => style with { Background = color },
        _ => style with { Underline = style.Underline with { Color = color } },
    };

    private static CellStyle SetUnderline(CellStyle style, int value)
    {
        if (value is < 0 or > 5) { return style; }
        return style with
        {
            Effects = value == 0 ? style.Effects & ~CellEffects.Underline : style.Effects | CellEffects.Underline,
            Underline = style.Underline with { Kind = value <= 1 ? UnderlineKind.None : (UnderlineKind)value },
        };
    }

    private static CellEffects ApplyEffect(CellEffects current, int code) => code switch
    {
        1 => current | CellEffects.Bold,
        2 => current | CellEffects.Faint,
        3 => current | CellEffects.Italic,
        5 or 6 => current | CellEffects.Blink,
        7 => current | CellEffects.Inverse,
        8 => current | CellEffects.Hidden,
        9 => current | CellEffects.Strike,
        22 => current & ~(CellEffects.Bold | CellEffects.Faint),
        23 => current & ~CellEffects.Italic,
        25 => current & ~CellEffects.Blink,
        27 => current & ~CellEffects.Inverse,
        28 => current & ~CellEffects.Hidden,
        29 => current & ~CellEffects.Strike,
        _ => current,
    };
}
