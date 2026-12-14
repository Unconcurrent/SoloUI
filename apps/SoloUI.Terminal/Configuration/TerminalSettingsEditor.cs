using System.Drawing;
using System.Globalization;
using SoloUI.Controls;
using SoloUI.Controls.Terminal;
using SoloUI.Text;

namespace SoloUI.Terminal.Configuration;

internal sealed partial class TerminalSettingsEditor : StackPanel
{
    private const string _custom = "Custom Font";
    private const string _fontSizeHint = "Enter a size from 6 to 36 points, for example 12.5.";
    private static readonly string[] _families = ["JetBrains Mono", "Inter", _custom];
    private static readonly string[] _exitValues = ["keep-open", "close-on-success", "always-close"];
    private static readonly string[] _launchValues = ["new-tab", "new-instance"];
    private readonly FontCatalogue _fonts;
    private readonly TerminalSettingsFile _file;
    private readonly TerminalProfile _profile;
    private readonly ComboBox _family = new() { Name = "SettingsFont", Items = _families };
    private readonly ComboBox _system = new() { Name = "SettingsSystemFont" };
    private readonly TextBox _fontSize = new()
    {
        Name = "SettingsFontSize",
        HorizontalAlignment = Alignment.Start,
        Size = new SizeF(120, 0),
        Placeholder = "6–36",
    };
    private readonly ComboBox _exit = new()
    {
        Name = "SettingsExitBehavior",
        HorizontalAlignment = Alignment.Stretch,
        Items = ["Keep open", "Close on successful exit", "Always close"],
    };
    private readonly ComboBox _launch = new()
    {
        Name = "SettingsLaunchBehavior",
        HorizontalAlignment = Alignment.Stretch,
        Items = ["Open a new tab in the existing window", "Open a new SoloTerm instance"],
    };
    private readonly Label _message = new() { Name = "SettingsStatus", Visible = false, Wrapping = TextWrapping.Wrap };
    private readonly Label _unavailable = new() { Name = "SettingsFontNotice", Visible = false, Wrapping = TextWrapping.Wrap };
    private readonly Label _preview = new() { Name = "SettingsFontPreview", Text = TerminalFont.PreviewText, Padding = new(8) };
    private readonly Label _selectionPreview = new()
    {
        Name = "SettingsSelectionPreview",
        Text = TerminalFont.SelectionPreviewText,
        Padding = new(8),
    };
    private readonly ColorSwatch[] _ansiPreview = new ColorSwatch[16];
    private readonly List<ColorSetting> _colors = [];
    private bool _loadedFamilies;
    private bool _fontRefreshPending;
    private long _fontRevision;
    private float _previewSizePoints;

    internal TerminalSettingsEditor(FontCatalogue fonts, TerminalSettingsFile file, Func<string>? inheritedDirectory = null,
        Window? backdropOwner = null)
    {
        Spacing = 7;
        Padding = new(12);
        _fonts = fonts;
        _file = file;
        _profile = file.ReadProfile();
        _previewSizePoints = _profile.FontSizePoints;
        _fontSize.Text = _previewSizePoints.ToString(CultureInfo.InvariantCulture);
        _backdropOwner = backdropOwner;
        _inheritedDirectory = inheritedDirectory ?? (() => Environment.CurrentDirectory);
        _exit.SelectedIndex = (int)_profile.ExitBehavior;
        _launch.SelectedIndex = (int)_profile.LaunchBehavior;
        _family.SelectedIndex = Array.FindIndex(_families, 0, _families.Length - 1,
            family => string.Equals(family, _profile.FontFamily, StringComparison.OrdinalIgnoreCase));
        if (_family.SelectedIndex < 0) { _family.SelectedIndex = _families.Length - 1; }

        AddHeading("Startup and exit");
        Controls.Add(new Label
        {
            Text = "Changes apply to future launches using your default profile.",
            Wrapping = TextWrapping.Wrap,
        });
        Controls.Add(new Label { Text = "When a process exits" });
        Controls.Add(_exit);
        Controls.Add(new Label { Text = "When SoloTerm is launched again" });
        Controls.Add(_launch);
        AddStartingSettings();
        AddHeading("Appearance");
        AddBackdropSettings();
        Controls.Add(new Label { Text = "Font" });
        Controls.Add(_family);
        Controls.Add(_system);
        Controls.Add(new Label { Text = "Font Size (pt)" });
        Controls.Add(_fontSize);
        Controls.Add(_unavailable);
        Controls.Add(_preview);
        Controls.Add(_selectionPreview);
        Controls.Add(new Label { Text = "ANSI palette preview" });
        for (int first = 0; first < _ansiPreview.Length; first += 8)
        {
            var band = new StackPanel { Orientation = Orientation.Horizontal };
            for (int index = first; index < first + 8; index++)
            {
                var swatch = new ColorSwatch { Size = new(24, 18), Name = $"SettingsAnsiSwatch{index}" };
                _ansiPreview[index] = swatch;
                band.Controls.Add(swatch);
            }
            Controls.Add(band);
        }

        AddColor("Foreground", "foreground", _profile.Foreground);
        AddColor("Background", "background", _profile.Background);
        AddColor("Selection foreground", "selection-foreground", _profile.SelectionForeground);
        AddColor("Selection background", "selection-background", _profile.SelectionBackground);
        for (int index = 0; index < _profile.Palette.Count; index++)
        {
            AddColor($"ANSI {index}", "palette", _profile.Palette[index], index);
        }
        Controls.Add(_message);

        _family.SelectionChanged += (_, _) => { Refresh(); return default; };
        _system.SelectionChanged += (_, _) => { Refresh(); return default; };
        _fontSize.TextChanged += (_, _) =>
        {
            if (TerminalProfileLoader.TryReadFontSizePoints(_fontSize.Text, out float size))
            {
                _previewSizePoints = size;
                _fontSize.ErrorText = string.Empty;
                if (_message.Text == _fontSizeHint) { _message.Visible = false; }
                RefreshFontPreview();
            }
            return default;
        };
        Refresh();
        RefreshColors();
    }

    private void AddHeading(string heading) => Controls.Add(new PreferenceHeading
    {
        Text = heading,
        Margin = new(0, 8, 0, 2),
    });

    private sealed class PreferenceHeading : Label
    {
        protected override Font DefaultFont(Theme theme) => new(theme.Font.Family, theme.Font.Size + 2, weight: 600);
    }

    private bool IsCustom => _family.SelectedIndex == _families.Length - 1;

    private string? Family => IsCustom ? _system.SelectedItem : _family.SelectedItem;

    private void Refresh()
    {
        _system.Visible = IsCustom;
        if (IsCustom && !_loadedFamilies)
        {
            _loadedFamilies = true;
            var families = _fonts.InstalledFamilies().ToList();
            if (!IsBundled(_profile.FontFamily)) { families.Add(_profile.FontFamily); }
            _system.Items = families.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
            var selected = Array.FindIndex(_system.Items.ToArray(),
                family => string.Equals(family, _profile.FontFamily, StringComparison.OrdinalIgnoreCase));
            _system.SelectedIndex = selected;
        }
        RefreshFontPreview();
    }

    private void RefreshFontPreview()
    {
        var family = Family;
        var fallback = TerminalAppearance.Default.FontFamily;
        float size = TerminalProfile.LogicalFontSize(_previewSizePoints);
        var effective = family is null ? fallback : TerminalFont.ResolveFamily(_fonts, family, size);
        _unavailable.Visible = family is not null && family != effective;
        if (_unavailable.Visible && family is not null)
        {
            string reason = _fonts.ContainsFamily(family) ? "This font has no usable face here." : "This font is unavailable here.";
            _unavailable.Text = $"{reason} The terminal and preview use {effective}.";
        }
        _preview.Font = _selectionPreview.Font = new Font(effective, size);
        _fontRevision = _fonts.ValidationRevision;
    }

    protected override void OnAttached(Window window)
    {
        base.OnAttached(window);
        _fonts.FaceRejected += QueueFontRefresh;
    }

    protected override void OnDetached(Window window)
    {
        _fonts.FaceRejected -= QueueFontRefresh;
        base.OnDetached(window);
    }

    private void QueueFontRefresh()
    {
        if (_fontRefreshPending || Surface?.Host is not { } host || Window is not { } window) { return; }
        _fontRefreshPending = true;
        host.Application.Dispatcher.Post(() =>
        {
            _fontRefreshPending = false;
            if (Window == window && _fontRevision != _fonts.ValidationRevision) { RefreshFontPreview(); }
        });
    }

    private void AddColor(string caption, string key, Color value, int paletteIndex = -1)
    {
        string name = paletteIndex < 0 ? $"SettingsColor-{key}" : $"SettingsPalette{paletteIndex}";
        var field = new HexColorField(name, name + "-picker", pickerCaption: caption);
        field.SetDraft(HexColorField.FormatRgb(value));
        _colors.Add(new ColorSetting(caption, key, value, paletteIndex, field));
        Controls.Add(new Label { Text = caption });
        Controls.Add(field);
        field.Input.TextChanged += (_, _) => { RefreshColors(); return default; };
    }

    private void RefreshColors()
    {
        foreach (var setting in _colors)
        {
            var color = setting.Field.TryReadDraft(out var value) ? value : setting.Initial;
            switch (setting.Key)
            {
                case "foreground": _preview.ForeColor = color; break;
                case "background": _preview.BackColor = color; break;
                case "selection-foreground": _selectionPreview.ForeColor = color; break;
                case "selection-background": _selectionPreview.BackColor = color; break;
                case "palette": _ansiPreview[setting.PaletteIndex].Value = color; break;
            }
        }
    }

    internal enum SaveFailure { None, Draft, FontSize, ProfileWrite }

    internal bool TrySave() => TrySave(null, out _);

    internal bool TrySave(IReadOnlyList<TerminalSettingsFile.Edit>? shortcuts, out SaveFailure failure)
    {
        failure = SaveFailure.Draft;
        if (!TerminalProfileLoader.TryReadFontSizePoints(_fontSize.Text, out float size))
        {
            failure = SaveFailure.FontSize;
            _fontSize.ErrorText = _fontSizeHint;
            return ShowError(_fontSizeHint);
        }
        if (Family is not { } family) { return ShowError("Choose a system font."); }
        int exit = _exit.SelectedIndex, launch = _launch.SelectedIndex;
        if ((uint)exit >= _exitValues.Length || (uint)launch >= _launchValues.Length)
        {
            return ShowError("Choose an exit behavior and a new launch behavior.");
        }
        var changes = new List<TerminalSettingsFile.Edit>();
        try
        {
            if (!AddStartingEdits(changes)) { return false; }
            AddBackdropEdits(changes);
            if (exit != (int)_profile.ExitBehavior) { changes.Add(new("exit_behavior", _exitValues[exit])); }
            if (launch != (int)_profile.LaunchBehavior) { changes.Add(new("new_launch_behavior", _launchValues[launch])); }
            if (!string.Equals(family, _profile.FontFamily, StringComparison.OrdinalIgnoreCase))
            {
                changes.Add(TerminalSettingsFile.Edit.Font(family));
            }
            if (size != _profile.FontSizePoints) { changes.Add(TerminalSettingsFile.Edit.FontSize(size)); }
            foreach (var setting in _colors)
            {
                if (!setting.Field.TryReadDraft(out var value))
                {
                    setting.Field.Input.ErrorText = "Enter #RRGGBB.";
                    setting.Field.Input.Focus();
                    return ShowError($"{setting.Caption} needs a color in #RRGGBB form.");
                }
                if (value.ToArgb() != setting.Initial.ToArgb())
                {
                    changes.Add(TerminalSettingsFile.Edit.Rgb(setting.Key, in value, setting.PaletteIndex));
                }
            }
            if (shortcuts is not null) changes.AddRange(shortcuts);
            failure = SaveFailure.ProfileWrite;
            _file.Save(changes);
            failure = SaveFailure.None;
            return true;
        }
        catch (Exception error) when (IsFileError(error) || error is FormatException) { return ShowError(error.Message); }
    }

    internal void RevealFontSizeError(ScrollView viewport)
    {
        viewport.ScrollIntoView(_fontSize);
        _fontSize.Focus();
    }

    private readonly record struct ColorSetting(string Caption, string Key, Color Initial, int PaletteIndex, HexColorField Field);

    internal string SaveError => _message.Text;

    private bool ShowError(string message)
    {
        _message.Text = message;
        _message.Visible = true;
        return false;
    }

    private static bool IsBundled(string family) => family.Equals(_families[0], StringComparison.OrdinalIgnoreCase)
        || family.Equals(_families[1], StringComparison.OrdinalIgnoreCase);

    internal static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException
        or System.Text.DecoderFallbackException or System.Text.EncoderFallbackException;
}
