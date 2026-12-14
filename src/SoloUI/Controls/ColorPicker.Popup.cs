using System.Drawing;
using SoloUI.Input;

namespace SoloUI.Controls;

public sealed partial class ColorPicker
{
    private sealed class PickerPopup : Popup
    {
        private readonly ColorPicker _owner;
        private readonly ColorSwatch _current = new() { Name = "PickerCurrentColor" };
        private readonly ColorSwatch _draft = new() { Name = "PickerDraftColor" };
        private readonly TextBox _hex = new() { Name = "PickerHex", Placeholder = "#RRGGBB", Size = new(112, 0) };
        private readonly HueSlider _hue = new() { Name = "PickerHue", Maximum = 360, LargeChange = 30 };
        private readonly ColorPlane _plane;
        private ColorCoordinates _coordinates;
        private string _generatedHex = string.Empty;

        internal PickerPopup(ColorPicker owner)
        {
            _owner = owner;
            _plane = new ColorPlane(UpdatePlane) { Name = "PickerIntensity" };
            var cancel = new Button { Text = "Cancel", Style = ButtonStyle.Secondary, Name = "PickerCancel" };
            cancel.Click += (_, _) => { Close(); return default; };
            var apply = new Button { Text = "Apply", Name = "PickerApply" };
            apply.Click += (_, _) => { Apply(); return default; };

            var samples = Row(new Label { Text = "Current" }, _current, new Label { Text = "New" }, _draft);
            var buttons = Row(cancel, apply);
            buttons.HorizontalAlignment = Alignment.End;
            Controls.Add(new StackPanel
            {
                Spacing = 8,
                Padding = new(12),
                Controls = [samples, _plane, new Label { Text = "Hue" }, _hue, Row(new Label { Text = "Hex" }, _hex), buttons],
            });
            _hue.ValueChanged += (_, _) =>
            {
                if (_hue.Value != _coordinates.Hue)
                {
                    Update(_coordinates with { Hue = (float)_hue.Value });
                }
                return default;
            };
            _hex.TextChanged += (_, _) =>
            {
                _hex.ErrorText = string.Empty;
                if (_hex.Text != _generatedHex && HexColorField.TryParse(_hex.Text, allowAlpha: false, out var value))
                {
                    Project(ColorCoordinates.FromRgb(value, _coordinates.Hue), value);
                }
                return default;
            };
        }

        internal void Reset(Color current)
        {
            _current.Value = current;
            WriteHex(current);
            Project(ColorCoordinates.FromRgb(current, 0), current);
        }

        internal void FocusHex() => _hex.Focus();

        protected override ValueTask OnKeyDown(KeyEventArgs e)
        {
            if (!e.Handled && e.Modifiers == KeyModifiers.None && e.Key is Key.Enter or Key.NumpadEnter)
            {
                e.Handled = true;
                if (!e.IsRepeat) { Apply(); }
            }
            return default;
        }

        private void Apply()
        {
            if (!HexColorField.TryParse(_hex.Text, allowAlpha: false, out var value))
            {
                _hex.ErrorText = "Enter #RRGGBB.";
                _hex.Focus();
                return;
            }

            // Restore the anchor before notifying callers that may recompose or close the surrounding window.
            var host = _owner.Surface?.Host;
            Close();
            if (host is not null && _owner.Surface?.Host == host && !_owner.IsDisposingOrDisposed) { _owner.Accept(value); }
        }

        private void UpdatePlane(float saturation, float brightness) =>
            Update(_coordinates with { Saturation = saturation, Brightness = brightness });

        private void Update(ColorCoordinates next)
        {
            var value = next.ToRgb();
            WriteHex(value);
            Project(next, value);
        }

        private void WriteHex(Color value)
        {
            _generatedHex = HexColorField.FormatRgb(value);
            _hex.Text = _generatedHex;
            _hex.ErrorText = string.Empty;
        }

        private void Project(ColorCoordinates coordinates, Color value)
        {
            _coordinates = coordinates;
            _hue.Value = coordinates.Hue;
            _plane.Show(coordinates);
            _draft.Value = value;
        }

        private static StackPanel Row(params Control[] controls)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, CrossAlignment = Alignment.Center, Spacing = 8 };
            foreach (var control in controls) { row.Controls.Add(control); }
            return row;
        }
    }
}
