using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Terminal.Configuration;

internal sealed partial class TerminalSettingsEditor
{
    private readonly Window? _backdropOwner;
    private readonly Slider _opacity = new() { Name = "SettingsBackgroundOpacity", Maximum = 100, SmallChange = 1, LargeChange = 10 };
    private readonly Slider _blur = new() { Name = "SettingsBackgroundBlur", Maximum = 100, SmallChange = 1, LargeChange = 10 };
    private readonly CheckBox _presetBlur = new() { Name = "SettingsBackdropPreset", Text = "Use system blur" };
    private readonly Label _opacityStatus = new() { Wrapping = TextWrapping.Wrap };
    private readonly Label _blurStatus = new() { Wrapping = TextWrapping.Wrap };
    private bool _refreshingBackdrop;

    internal WindowBackdrop BackdropRequest => new((int)MathF.Round(_opacity.Value), (int)MathF.Round(_blur.Value));

    private void AddBackdropSettings()
    {
        if (_backdropOwner is null) { return; }
        Controls.Add(new Label { Text = "Background opacity" });
        Controls.Add(_opacity);
        Controls.Add(_opacityStatus);
        Controls.Add(new Label { Text = "Backdrop blur" });
        Controls.Add(_blur);
        Controls.Add(_presetBlur);
        Controls.Add(_blurStatus);

        _opacity.Value = _profile.Backdrop.OpacityPercent;
        _blur.Value = _profile.Backdrop.BlurPercent;
        _opacity.ValueChanged += (_, _) => { RefreshBackdropSettings(); return default; };
        _blur.ValueChanged += (_, _) => { RefreshBackdropSettings(); return default; };
        _presetBlur.CheckedChanged += (_, _) =>
        {
            if (!_refreshingBackdrop)
            {
                _blur.Value = _presetBlur.IsChecked == true ? Math.Max(1, _profile.Backdrop.BlurPercent) : 0;
            }
            return default;
        };
        RefreshBackdropSettings();
    }

    internal void RefreshBackdropSettings()
    {
        if (_backdropOwner is not { } owner || IsDisposed) { return; }
        var support = owner.BackdropSupport;
        var current = owner.EffectiveBackdrop;
        var request = BackdropRequest;
        _opacity.Enabled = support.Transparency;
        _opacityStatus.Text = support switch
        {
            { Transparency: false } => $"Saved: {request.OpacityPercent}%. This desktop uses an opaque background.",
            { TransparencyRequiresNewWindow: true } =>
                $"{request.OpacityPercent}%. New windows use this setting. Current window: {current.OpacityPercent}%.",
            _ => $"{request.OpacityPercent}%. Current window: {current.OpacityPercent}%. Save to apply.",
        };
        _blur.Visible = support.Blur != WindowBlurSupport.SystemPreset;
        _blur.Enabled = support.Blur == WindowBlurSupport.Adjustable;
        _presetBlur.Visible = support.Blur == WindowBlurSupport.SystemPreset;
        _refreshingBackdrop = true;
        try { _presetBlur.IsChecked = request.BlurPercent != 0; }
        finally { _refreshingBackdrop = false; }
        string onOff = current.BlurPercent == 0 ? "off" : "on";
        string hidden = current.OpacityPercent == 100 && current.BlurPercent != 0
            ? " The opaque background covers the effect." : string.Empty;
        _blurStatus.Text = support.Blur switch
        {
            WindowBlurSupport.SystemPreset => $"The desktop controls strength. Current window: {onOff}." + hidden,
            WindowBlurSupport.Adjustable => $"{request.BlurPercent}%. Current window: {current.BlurPercent}%." + hidden,
            _ => $"Saved: {request.BlurPercent}%. This desktop has no backdrop blur.",
        };
    }

    private void AddBackdropEdits(List<TerminalSettingsFile.Edit> changes)
    {
        if (_backdropOwner is null) { return; }
        var request = BackdropRequest;
        if (request.OpacityPercent != _profile.Backdrop.OpacityPercent)
        {
            changes.Add(new("background-opacity", request.OpacityPercent.ToString(CultureInfo.InvariantCulture)));
        }
        if (request.BlurPercent != _profile.Backdrop.BlurPercent)
        {
            changes.Add(new("background-blur", request.BlurPercent.ToString(CultureInfo.InvariantCulture)));
        }
    }
}
