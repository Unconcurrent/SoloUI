using System.Drawing;
using System.Globalization;
using System.Text;
using SoloUI.Drawing;

namespace SoloUI.Controls.Terminal;

public partial class TerminalControl
{
    private const int _foregroundColor = 256;
    private const int _backgroundColor = 257;
    private const int _cursorColor = 258;
    private const int _selectedBackgroundColor = 259;
    private const int _selectedForegroundColor = 260;
    private static readonly Dictionary<int, Color> _profileColors = [];
    private Dictionary<int, Color> _colors = _profileColors;
    private Dictionary<int, Color>?[]? _colorStack;
    private int _colorStackDepth;
    private Dictionary<int, Color> PaintColors => _heldGrid?.Colors ?? _colors;

    private Color TerminalForeground => PaintColors.GetValueOrDefault(_foregroundColor, ForeColor);
    private Color TerminalBackground => PaintBackground.Color;
    private Color TerminalCursor => ReadPaintRole(_cursorColor, TerminalForeground);
    private Color SelectionForeground => ReadPaintRole(_selectedForegroundColor,
        PaintColors.ContainsKey(_selectedForegroundColor) ? TerminalBackground : _appearance.SelectionForeground);
    private Color SelectionBackground => ReadPaintRole(_selectedBackgroundColor,
        PaintColors.ContainsKey(_selectedBackgroundColor) ? TerminalForeground : _appearance.SelectionBackground);

    private Color ReadPaintRole(int index, Color fallback) =>
        PaintColors.TryGetValue(index, out var color) && !color.IsEmpty ? color : fallback;

    private Color QueryColor(int index) => _colors.TryGetValue(index, out var value) ? value : index switch
    {
        _foregroundColor => ForeColor,
        _backgroundColor => ResolveDefaultBackground().Color,
        _cursorColor => Color.Empty,
        _selectedForegroundColor => _appearance.SelectionForeground,
        _selectedBackgroundColor => _appearance.SelectionBackground,
        _ => DefaultPaletteColor(index),
    };

    private void SetColor(int index, Color? value)
    {
        if (_colors.TryGetValue(index, out var current) ? current == value : value is null) { return; }
        var next = new Dictionary<int, Color>(_colors);
        if (value is { } color) { next[index] = color; }
        else { next.Remove(index); }
        _colors = next.Count == 0 ? _profileColors : next;
    }

    private void ApplyColorOsc(int command, string payload)
    {
        switch (command)
        {
            case 4: ApplyAnsiColors(payload); break;
            case 21: ApplyNamedColors(payload); break;
            case 104: ResetAnsiColors(payload); break;
            case 30001 when payload.Length == 0: ApplyColorStack('P', 0); break;
            case 30101 when payload.Length == 0: ApplyColorStack('Q', 0); break;
            default: ApplyLegacyColor(command, payload); break;
        }
    }

    private void ApplyLegacyColor(int command, string payload)
    {
        bool reset = command >= 110;
        int operation = reset ? command - 100 : command;
        foreach (string field in payload.Split(';'))
        {
            int index = operation switch
            {
                10 => _foregroundColor,
                11 => _backgroundColor,
                12 => _cursorColor,
                17 => _selectedBackgroundColor,
                19 => _selectedForegroundColor,
                _ => -1,
            };
            if (index < 0) { return; }
            if (reset && field.Length == 0) { SetColor(index, null); }
            else if (field == "?")
            {
                Color color = QueryColor(index);
                // Legacy queries expect an RGB result even when the cursor follows the foreground.
                if (color.IsEmpty) { color = QueryColor(index == _selectedForegroundColor ? _backgroundColor : _foregroundColor); }
                QueueReply(FormattableString.Invariant($"\u001b]{operation};{EncodeColor(color, 4)}\u001b\\"));
            }
            else if (!reset && ParseOscColor(field.AsSpan()) is { } color) { SetColor(index, color); }
            operation++;
        }
    }

    private void ApplyAnsiColors(string payload)
    {
        var fields = payload.Split(';');
        for (int i = 0; i + 1 < fields.Length; i += 2)
        {
            if (!TryPaletteIndex(fields[i], out int index)) { continue; }
            string value = fields[i + 1];
            if (value == "?") { QueueReply(FormattableString.Invariant($"\u001b]4;{index};{EncodeColor(QueryColor(index), 4)}\u001b\\")); }
            else if (ParseOscColor(value) is { } color) { SetColor(index, color); }
        }
    }

    private void ResetAnsiColors(string payload)
    {
        if (payload.Length == 0)
        {
            if (_colors.Keys.All(key => key > 255)) { return; }
            _colors = _colors.Where(pair => pair.Key > 255).ToDictionary();
            return;
        }
        foreach (string field in payload.Split(';'))
        {
            if (TryPaletteIndex(field, out int index)) { SetColor(index, null); }
        }
    }

    private void ApplyNamedColors(string payload)
    {
        var reply = new StringBuilder("\u001b]21");
        foreach (string field in payload.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = field.IndexOf('=', StringComparison.Ordinal);
            string key = (equals < 0 ? field : field[..equals]).Trim();
            int index = TryPaletteIndex(key, out int palette) ? palette : key switch
            {
                "foreground" => _foregroundColor,
                "background" => _backgroundColor,
                "cursor" => _cursorColor,
                "selection_background" => _selectedBackgroundColor,
                "selection_foreground" => _selectedForegroundColor,
                _ => -1,
            };
            if (index < 0)
            {
                reply.Append(";unknown=").Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(key)).TrimEnd('='));
                continue;
            }
            if (equals < 0) { SetColor(index, null); continue; }
            var value = field.AsSpan(equals + 1).Trim();
            if (value.SequenceEqual("?")) { reply.Append(';').Append(key).Append('=').Append(EncodeColor(QueryColor(index), 2)); }
            else if (value.IsEmpty && index >= _cursorColor) { SetColor(index, Color.Empty); }
            else if (ParseOscColor(value) is { } color) { SetColor(index, color); }
        }
        if (reply.Length > 4) { QueueReply(reply.Append("\u001b\\").ToString()); }
    }

    private void ApplyColorStack(char command, int slot)
    {
        const int capacity = 10;
        if (slot is < 0 or > capacity) { return; }
        switch (command)
        {
            case 'P':
                if (slot == 0)
                {
                    if (_colorStackDepth == capacity) { return; }
                    slot = ++_colorStackDepth;
                }
                (_colorStack ??= new Dictionary<int, Color>[capacity])[slot - 1] = _colors;
                break;
            case 'Q' when _colorStack is { } stack:
                if (slot == 0)
                {
                    if (_colorStackDepth == 0) { return; }
                    slot = _colorStackDepth--;
                    if (stack[slot - 1] is { } last) { _colors = last; }
                    stack[slot - 1] = null;
                }
                else if (stack[slot - 1] is { } saved) { _colors = saved; }
                break;
            case 'R':
                int entries = _colorStack?.Count(entry => entry is not null) ?? 0;
                QueueReply(FormattableString.Invariant($"\u001b[{_colorStackDepth};{entries}#Q"));
                break;
            case 'c':
                _colors = _profileColors;
                _colorStack = null;
                _colorStackDepth = 0;
                break;
        }
    }

    private static bool TryPaletteIndex(ReadOnlySpan<char> value, out int index) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out index) && (uint)index <= 255;

    private static string EncodeColor(Color color, int digits)
    {
        if (color.IsEmpty) { return string.Empty; }
        var rgb = FormattableString.Invariant($"rgb:{color.R:x2}/{color.G:x2}/{color.B:x2}");
        return digits == 2 ? rgb : FormattableString.Invariant($"rgb:{color.R * 257:x4}/{color.G * 257:x4}/{color.B * 257:x4}");
    }

    private static Color? ParseOscColor(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty) { return null; }
        if (value[0] == '#')
        {
            int length = (value.Length - 1) / 3;
            if (length is < 1 or > 4 || value.Length != length * 3 + 1) { return null; }
            return OscComponents(value.Slice(1, length), value.Slice(1 + length, length), value[(1 + length * 2)..],
                scale: false, intensity: false);
        }
        bool intensity = value.StartsWith("rgbi:", StringComparison.OrdinalIgnoreCase);
        if (intensity || value.StartsWith("rgb:", StringComparison.OrdinalIgnoreCase))
        {
            value = value[(intensity ? 5 : 4)..];
            int first = value.IndexOf('/');
            if (first < 0) { return null; }
            int second = value[(first + 1)..].IndexOf('/') + first + 1;
            if (second <= first) { return null; }
            return OscComponents(value[..first], value[(first + 1)..second], value[(second + 1)..], scale: true, intensity);
        }

        string name = value.ToString();
        if (name.Equals("green", StringComparison.OrdinalIgnoreCase)) { return Color.Lime; }
        if (name.Equals("gray", StringComparison.OrdinalIgnoreCase) || name.Equals("grey", StringComparison.OrdinalIgnoreCase))
        {
            return Color.FromArgb(190, 190, 190);
        }
        var named = Color.FromName(name);
        return named.IsKnownColor && !named.IsSystemColor && named.A == 255 ? named : null;
    }

    private static Color? OscComponents(ReadOnlySpan<char> red, ReadOnlySpan<char> green, ReadOnlySpan<char> blue,
        bool scale, bool intensity)
    {
        int r = OscComponent(red, scale, intensity), g = OscComponent(green, scale, intensity), b = OscComponent(blue, scale, intensity);
        return r < 0 || g < 0 || b < 0 ? null : Color.FromArgb(r, g, b);
    }

    private static int OscComponent(ReadOnlySpan<char> value, bool scale, bool intensity)
    {
        if (intensity)
        {
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
            {
                return -1;
            }
            return (int)Math.Round(Math.Clamp(number, 0, 1) * 255);
        }
        if (value.Length is < 1 or > 4 ||
            !int.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int bits))
        {
            return -1;
        }
        int max = (1 << (value.Length * 4)) - 1;
        if (scale) { return (bits * 255 + max / 2) / max; }
        return (bits << (16 - value.Length * 4)) >> 8;
    }

    /// <summary>Gets the opacity of the terminal's default backdrop, independent of its color roles.</summary>
    protected virtual int DefaultBackgroundOpacityPercent => 100;

    internal virtual (Color Color, RelativeLinearGradient? Gradient) ResolveDefaultBackground()
    {
        var background = BackColor;
        return (background, _appearance.BackgroundGradient is { } gradient && background.ToArgb() == _appearance.Background.ToArgb()
            ? gradient : null);
    }

    private (Color Color, RelativeLinearGradient? Gradient) PaintBackground =>
        PaintColors.TryGetValue(_backgroundColor, out var color) ? (color, null) : ResolveDefaultBackground();

    private RelativeLinearGradient? ActiveBackgroundGradient =>
        DefaultBackgroundOpacityPercent == 100 ? PaintBackground.Gradient : null;

    internal (Color Color, LinearGradient? Gradient) ReadClientMaterial() =>
        (new WindowBackdrop(DefaultBackgroundOpacityPercent, 0).WithOpacity(TerminalBackground),
            ActiveBackgroundGradient?.Resolve(LocalBounds));

    /// <inheritdoc/>
    protected override void OnPaintBackground(in PaintContext context)
    {
        int opacity = DefaultBackgroundOpacityPercent;
        var (color, gradient) = PaintBackground;
        if (opacity != 100) { context.Canvas.FillRectangle(LocalBounds, new WindowBackdrop(opacity, 0).WithOpacity(color)); }
        else if (gradient is not null && context.Canvas.ExportTarget is null)
        {
            context.Canvas.FillRectangle(LocalBounds, gradient.Resolve(LocalBounds));
        }
        else if (!color.IsEmpty) { context.Canvas.FillRectangle(LocalBounds, color); }
    }

    private Color Resolve(TerminalColor color, Color fallback)
    {
        if (color.Kind == TerminalColorKind.Default) { return fallback; }
        int value = color.Value;
        if (color.Kind == TerminalColorKind.Rgb) { return Color.FromArgb(unchecked((int)0xff000000) | value); }
        return PaintColors.TryGetValue(value, out var changed) ? changed : DefaultPaletteColor(value);
    }

    private Color DefaultPaletteColor(int value)
    {
        if (value < 16) { return _palette[value]; }
        if (value >= 232)
        {
            int gray = 8 + 10 * (value - 232);
            return Color.FromArgb(gray, gray, gray);
        }
        value -= 16;
        return Color.FromArgb(Component(value / 36), Component(value / 6 % 6), Component(value % 6));
    }

    private static int Component(int index) => index == 0 ? 0 : 55 + 40 * index;

}
