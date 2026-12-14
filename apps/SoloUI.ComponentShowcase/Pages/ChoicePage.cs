using SoloUI.Controls;
using SoloUI.Drawing;

namespace SoloUI.ComponentShowcase.Pages;

internal static class ChoicePage
{
    internal static Control Create()
    {
        const string sample = "The quick brown fox jumps over the lazy dog.\nText ❤︎, emoji ❤️, joined 👩‍💻";
        var preview = new TextArea { Text = sample, VisibleLines = 3 };
        var wrap = new CheckBox { Text = "Wrap preview text", IsChecked = true };
        var light = new RadioButton { Text = "Light preview", IsChecked = true };
        var dark = new RadioButton { Text = "Dark preview" };
        var editable = new Toggle { Text = "Allow editing" };
        var size = new Slider { Minimum = 10, Maximum = 34, Value = 13 };
        var reset = new Button { Text = "Reset preview" };
        var lockSelection = new ToggleButton { Text = "Selectable caption", Icon = Lucide.Get("mouse-pointer-2") };
        var restoreText = new Button
        {
            Text = "Restore text",
            Icon = Lucide.Get("undo-2"),
            Style = ButtonStyle.Ghost,
        };
        var caption = new Button { Text = "Preview text", Style = ButtonStyle.Ghost };

        wrap.CheckedChanged += Refresh;
        light.CheckedChanged += Refresh;
        dark.CheckedChanged += Refresh;
        editable.IsOnChanged += Refresh;
        size.ValueChanged += Refresh;
        lockSelection.CheckedChanged += (_, _) =>
        {
            caption.TextSelectable = lockSelection.Checked;
            return default;
        };
        restoreText.Click += (_, _) =>
        {
            preview.Text = sample;
            return default;
        };
        reset.Click += (_, _) =>
        {
            size.Value = 13;
            wrap.IsChecked = true;
            light.IsChecked = true;
            editable.IsOn = false;
            Apply();
            return default;
        };
        Apply();

        return new Panel
        {
            Controls =
            [
                new Toolbar
                {
                    Controls = [reset, new Separator(), lockSelection, new Toolbar.Spacer(), restoreText],
                },
                new StackPanel
                {
                    Dock = Edges.Fill,
                    Padding = new Thickness(16),
                    Controls = [wrap, light, dark, editable, new Label { Text = "Text size" }, size, caption, preview],
                },
            ],
        };

        ValueTask Refresh(object sender, EventArgs args)
        {
            Apply();
            return default;
        }

        void Apply()
        {
            var palette = dark.IsChecked ? Theme.Black : Theme.White;
            preview.BackColor = palette.Background;
            preview.ForeColor = palette.Foreground;
            preview.WordWrap = wrap.IsChecked == true;
            preview.ReadOnly = !editable.IsOn;
            preview.Font = new SoloUI.Text.Font(preview.Font.Family, (float)size.Value);
        }
    }
}
