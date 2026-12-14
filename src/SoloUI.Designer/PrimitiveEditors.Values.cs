using System.Globalization;
using System.Text.Json;
using SoloUI.Controls;
using SoloUI.Drawing;
using SoloUI.Input;
using SoloUI.Text;

namespace SoloUI.Designer;

internal static partial class PrimitiveEditors
{
    private static void RegisterOrdinaryValues(DesignCatalog catalog)
    {
        RegisterNamed<Orientation>(catalog);
        RegisterNamed<ButtonStyle>(catalog);
        RegisterNamed<FixedPane>(catalog);
        RegisterNamed<GridSeparators>(catalog);
        RegisterNamed<ImageSizing>(catalog);
        RegisterNamed<ScrollMode>(catalog);
        RegisterNamed<TextSelectionBoundary>(catalog);
        RegisterNamed<TextTrimming>(catalog);
        RegisterNamed<TextWrapping>(catalog);
        RegisterNamed<WindowState>(catalog);
        RegisterNamed<PopupAlignment>(catalog);
        RegisterNamed<Edges>(catalog, flags: true);
        RegisterNamed<PopupAdjustments>(catalog, flags: true);
        catalog.RegisterEditor(static () => Number<float?>(
            static value => value?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty,
            ReadOptionalSingle, static (value, steps) => StepSingle(value ?? 0, steps)));
        RegisterOptionalChoice<bool>(catalog, ["Mixed", "Off", "On"], [null, false, true]);
        RegisterOptionalChoice<Alignment>(catalog,
            ["Use child alignment", "Start", "Center", "End", "Stretch"],
            [null, Alignment.Start, Alignment.Center, Alignment.End, Alignment.Stretch]);
        catalog.RegisterEditor(static () => Number(
            static (double value) => value.ToString("R", CultureInfo.InvariantCulture),
            static (string text, out double value) =>
                double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                double.IsFinite(value) && !text.Contains('\0', StringComparison.Ordinal),
            static (double value, int steps) => Math.Clamp(value + steps, -double.MaxValue, double.MaxValue)));
        catalog.RegisterEditor(static () => Text(
            static (Thickness value) => FormattableString.Invariant($"{value.Left:R}, {value.Top:R}, {value.Right:R}, {value.Bottom:R}"),
            TryThickness));
        catalog.RegisterEditor(static () => Text(
            static (CultureInfo culture) => culture.Name,
            static (string text, out CultureInfo culture) => (culture = CultureInfo.GetCultureInfo(text.Trim())) is not null));
        catalog.RegisterEditor(static () => Text(
            static (Shortcut? shortcut) => shortcut is { } value ? $"{value.Modifiers} + {value.Key}" : string.Empty,
            TryShortcut));
        catalog.RegisterEditor(static () => Text<IReadOnlyList<GridLength>>(FormatTracks, TryTracks));
        catalog.RegisterEditor(static () => Text<IReadOnlyList<string>>(FormatStrings, TryStrings));
    }

    private static void RegisterNamed<T>(DesignCatalog catalog, bool flags = false) where T : struct, Enum
    {
        if (!flags) { RegisterChoice(catalog, Enum.GetValues<T>()); }
        else
        {
            catalog.RegisterEditor(static () => Text(static (T value) => value.ToString(),
                static (string text, out T value) => TryNamed(text, out value, flags: true)));
        }
    }

    private static bool TryNamed<T>(string text, out T value, bool flags = false) where T : struct, Enum
    {
        if (!Enum.TryParse(text, ignoreCase: true, out value)) { return false; }
        if (!flags) { return Enum.IsDefined(value); }
        return text.Split(',', StringSplitOptions.TrimEntries).All(static part =>
            Enum.TryParse(part, ignoreCase: true, out T item) && Enum.IsDefined(item));
    }

    private static void RegisterOptionalChoice<T>(DesignCatalog catalog, string[] captions, T?[] values) where T : struct =>
        catalog.RegisterEditor(() =>
        {
            var choice = new ComboBox { Items = captions };
            return new CellEditorBinding<T?>(choice, new ChoiceDraft<T?>(choice, values));
        });

    private static bool ReadOptionalSingle(string text, out float? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) { return true; }
        if (!Single(text, out float number)) { return false; }
        value = number;
        return true;
    }

    internal static CellEditorBinding<float?> Spacing() => Number<float?>(
        static value => value?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty, TrySpacing,
        static (value, steps) => MathF.Max(0, StepSingle(value ?? 0, steps)),
        "Enter a finite nonnegative number, or leave blank for theme spacing.");

    private static bool TrySpacing(string text, out float? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) { return true; }
        if (text.Contains('\0', StringComparison.Ordinal) || !Single(text, out float spacing) || spacing < 0) { return false; }
        value = spacing;
        return true;
    }

    private static bool TryThickness(string text, out Thickness value)
    {
        value = default;
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (!Single(parts[0], out float left)) { return false; }
        if (parts.Length == 1) { value = new(left); return true; }
        if (!Single(parts[1], out float top)) { return false; }
        if (parts.Length == 2) { value = new(left, top); return true; }
        if (parts.Length != 4 || !Single(parts[2], out float right) || !Single(parts[3], out float bottom)) { return false; }
        value = new(left, top, right, bottom);
        return true;
    }

    internal static CellEditorBinding<Shortcut?> MenuShortcut() => Text<Shortcut?>(
        static shortcut => shortcut is { } value ? $"{value.Modifiers} + {value.Key}" : string.Empty, TryMenuShortcut,
        "Enter a key or a named chord such as Primary, Shift + F9.");

    internal static bool TryMenuShortcut(string text, out Shortcut? shortcut)
    {
        shortcut = null;
        if (string.IsNullOrWhiteSpace(text)) { return true; }
        int plus = text.IndexOf('+', StringComparison.Ordinal);
        var keyText = text[(plus + 1)..].Trim();
        if (!TryEnumName(keyText, out Key key) || key == Key.None) { return false; }

        var modifiers = KeyModifiers.None;
        if (plus >= 0)
        {
            var names = text[..plus].Split(',', StringSplitOptions.TrimEntries);
            foreach (var name in names)
            {
                if (!TryEnumName(name, out KeyModifiers part) || (modifiers & part) != 0 ||
                    (part == KeyModifiers.None && names.Length != 1)) { return false; }
                modifiers |= part;
            }
        }
        shortcut = new(key, modifiers);
        return true;
    }

    private static bool TryEnumName<T>(string name, out T value) where T : struct, Enum =>
        Enum.TryParse(name, ignoreCase: true, out value) &&
        string.Equals(name, Enum.GetName(value), StringComparison.OrdinalIgnoreCase);

    private static bool TryShortcut(string text, out Shortcut? shortcut)
    {
        shortcut = null;
        if (string.IsNullOrWhiteSpace(text)) { return true; }
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (!TryNamed(parts[^1], out Key key)) { return false; }
        if (parts.Length == 1) { shortcut = new(key, KeyModifiers.None); return true; }
        if (parts.Length != 2 || !TryNamed(parts[0], out KeyModifiers modifiers, flags: true)) { return false; }
        shortcut = new(key, modifiers);
        return true;
    }

    private static string FormatTracks(IReadOnlyList<GridLength> tracks) => string.Join(", ", tracks.Select(static track =>
        track.Kind switch
        {
            GridLengthKind.Auto => "Auto",
            GridLengthKind.Share => track.Value.ToString("R", CultureInfo.InvariantCulture) + "*",
            _ => track.Value.ToString("R", CultureInfo.InvariantCulture),
        }));

    private static bool TryTracks(string text, out IReadOnlyList<GridLength> value)
    {
        var tracks = new List<GridLength>();
        value = tracks;
        if (string.IsNullOrWhiteSpace(text)) { return true; }
        foreach (string part in text.Split(',', StringSplitOptions.TrimEntries))
        {
            if (string.Equals(part, "Auto", StringComparison.OrdinalIgnoreCase)) { tracks.Add(GridLength.Auto); continue; }
            if (part == "*") { tracks.Add(GridLength.Share()); continue; }
            bool shares = part.EndsWith('*');
            if (!Single(shares ? part[..^1] : part, out float amount)) { return false; }
            tracks.Add(shares ? GridLength.Share(amount) : GridLength.Fixed(amount));
        }
        return true;
    }

    private static string FormatStrings(IReadOnlyList<string> values) =>
        "[" + string.Join(", ", values.Select(static value => "\"" + JsonEncodedText.Encode(value).ToString() + "\"")) + "]";

    private static bool TryStrings(string text, out IReadOnlyList<string> value)
    {
        var items = new List<string>();
        value = items;
        try
        {
            using var json = JsonDocument.Parse(text);
            if (json.RootElement.ValueKind != JsonValueKind.Array) { return false; }
            foreach (var item in json.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } itemText) { return false; }
                items.Add(itemText);
            }
            return true;
        }
        catch (JsonException) { return false; }
    }
}
