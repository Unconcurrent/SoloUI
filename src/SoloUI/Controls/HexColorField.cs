using System.Drawing;
using System.Globalization;
using SoloUI.Visuals;

namespace SoloUI.Controls;

internal sealed class HexColorField : StackPanel
{
    private readonly ColorSwatch? _swatch;
    private readonly ColorPicker? _picker;
    private readonly bool _allowAlpha;

    internal HexColorField(string inputName, string swatchName = "", bool allowAlpha = false, string? pickerCaption = null)
    {
        _allowAlpha = allowAlpha;
        Input = new TextBox
        {
            Name = inputName,
            Size = new(174, 0),
            Placeholder = allowAlpha ? "#RRGGBB / #AARRGGBB" : "#RRGGBB",
        };
        Orientation = Orientation.Horizontal;
        CrossAlignment = Alignment.Center;
        if (pickerCaption is null)
        {
            _swatch = new ColorSwatch { Name = swatchName };
            Controls.Add(_swatch);
        }
        else
        {
            _picker = new ColorPicker { Name = swatchName, ToolTipText = $"Choose {pickerCaption} color" };
            _picker.Accepted = value => SetDraft(FormatRgb(value));
            Controls.Add(_picker);
        }
        Controls.Add(Input);
        Input.TextChanged += (_, _) =>
        {
            RefreshSwatch();
            Input.ErrorText = string.Empty;
            return default;
        };
    }

    internal TextBox Input { get; }

    internal void SetDraft(string text)
    {
        Input.Text = text;
        RefreshSwatch();
        Input.ErrorText = string.Empty;
    }

    internal bool TryReadDraft(out Color value) => TryParse(Input.Text.AsSpan(), _allowAlpha, out value);

    internal static string FormatRgb(Color value) => $"#{value.ToArgb() & 0xffffff:X6}";

    internal static bool TryParse(ReadOnlySpan<char> text, bool allowAlpha, out Color value)
    {
        value = Color.Empty;
        if ((text.Length != 7 && (!allowAlpha || text.Length != 9)) || text[0] != '#') { return false; }
        var digits = text[1..];
        foreach (char digit in digits)
        {
            if (!char.IsAsciiHexDigit(digit)) { return false; }
        }
        if (!uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint bits)) { return false; }
        value = Color.FromArgb(unchecked((int)(text.Length == 7 ? bits | 0xff000000 : bits)));
        return true;
    }

    private void RefreshSwatch()
    {
        bool valid = TryReadDraft(out var value);
        if (_swatch is { } swatch) { swatch.Value = valid ? value : Color.Empty; }
        if (valid && _picker is { } picker) { picker.Value = value; }
    }
}

internal sealed class ColorSwatch : Control
{
    private Color _value;

    internal ColorSwatch()
    {
        Size = new(30, 18);
        Composition.Add(new PreparedRectangles(PrepareSwatch, capacity: 6, translates: true), CompositionLayer.Content);
    }

    internal Color Value
    {
        set => Set(ref _value, value, Affects.Paint);
    }

    private void PrepareSwatch(PreparedRectangles marks, in PreparationContext context)
    {
        if (_value.IsEmpty) { return; }
        var bounds = LocalBounds;
        if (bounds.Width < 2 || bounds.Height < 2) { return; }
        var inset = RectangleF.Inflate(bounds, -1, -1);
        float width = inset.Width / 3;
        float height = inset.Height / 2;
        marks.Add(in inset, Color.Gainsboro, Color.Empty, 0);
        for (int row = 0; row < 2; row++)
        {
            for (int column = row; column < 3; column += 2)
            {
                marks.Add(new(inset.X + column * width, inset.Y + row * height, width, height), Color.Gray, Color.Empty, 0);
            }
        }
        if (_value.A != 0) { marks.Add(in inset, _value, Color.Empty, 0); }
        marks.Add(RectangleF.Inflate(bounds, -.5f, -.5f), Color.Empty, context.Theme.Border, 1);
    }
}
