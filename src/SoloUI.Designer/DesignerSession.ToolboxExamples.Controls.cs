using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

public sealed partial class DesignerSession
{
    private static LinkLabel CreateLinkExample() => new() { Name = "PreviewLinkLabel", Text = "Show details" };

    private static StackPanel CreateLinkTryExample()
    {
        var status = new Label { Text = "Details hidden" };
        var link = CreateLinkExample();
        link.Click += (_, _) => { status.Text = "Details shown"; return default; };
        return PreviewStack(link, status);
    }

    private static Toggle CreateToggleExample() => new() { Name = "PreviewToggle" };

    private static Toggle CreateToggleTryExample() => new() { Name = "PreviewToggle", Text = "Show details" };

    private static ToggleButton CreateToggleButtonExample() => new() { Name = "PreviewToggleButton", Text = "Pin item" };

    private static ComboBox CreateComboExample() => new()
    {
        Name = "PreviewComboBox",
        HorizontalAlignment = Alignment.Stretch,
    };

    private static ComboBox CreateComboTryExample() => new()
    {
        Name = "PreviewComboBox",
        Items = ["Today", "This week", "This month"],
        SelectedIndex = 0,
        HorizontalAlignment = Alignment.Stretch,
    };

    private static NumericBox CreateNumericExample() => new()
    {
        Name = "PreviewNumericBox",
        HorizontalAlignment = Alignment.Stretch,
    };

    private static NumericBox CreateNumericTryExample() => new()
    {
        Name = "PreviewNumericBox",
        Minimum = 1,
        Maximum = 10,
        Value = 3,
        HorizontalAlignment = Alignment.Stretch,
    };

    private static RadioButton CreateRadioExample() => new() { Name = "PreviewRadioButton" };

    private static CheckBox CreateCheckExample() => new() { Name = "PreviewCheckBox" };

    private static CheckBox CreateCheckTryExample() => new() { Name = "PreviewCheckBox", Text = "Enable updates" };

    private static Func<Control>? ReadChoiceToolboxTry(DesignTable table)
    {
        if (ReferenceEquals(table, CheckBox.DesignInfo)) { return CreateCheckTryExample; }
        if (ReferenceEquals(table, RadioButton.DesignInfo)) { return CreateRadioTryExample; }
        return ReferenceEquals(table, Toggle.DesignInfo) ? CreateToggleTryExample : null;
    }

    private static StackPanel CreateRadioTryExample() => PreviewStack(
        new RadioButton { Name = "PreviewRadioButton", Text = "Daily", IsChecked = true },
        new RadioButton { Text = "Weekly" });

    private static Label CreateLabelExample() => new() { Name = "PreviewLabel", Text = "Label" };

    private static StackPanel CreateLabelTryExample()
    {
        var label = new Label
        {
            Name = "PreviewLabel",
            Text = "Select part of this text or change the wrapping.",
            Wrapping = TextWrapping.Wrap,
            HorizontalAlignment = Alignment.Stretch,
        };
        var wrap = new CheckBox { Text = "Wrap text", IsChecked = true };
        wrap.CheckedChanged += (_, _) =>
        {
            label.Wrapping = wrap.IsChecked == true ? TextWrapping.Wrap : TextWrapping.NoWrap;
            return default;
        };
        return PreviewStack(label, wrap);
    }

    private static TextArea CreateTextAreaExample() => new()
    {
        Name = "PreviewTextArea",
        HorizontalAlignment = Alignment.Stretch,
    };

    private static TextArea CreateTextAreaTryExample() => new()
    {
        Name = "PreviewTextArea",
        Text = "Pick a line.\nAdd another note.\nScroll for more.\nMonday\nTuesday\nWednesday",
        VisibleLines = 3,
        HorizontalAlignment = Alignment.Stretch,
    };

    private static SearchBox CreateSearchExample() => new()
    {
        Name = "PreviewSearchBox",
        HorizontalAlignment = Alignment.Stretch,
    };

    private static StackPanel CreateSearchTryExample()
    {
        string[] choices = ["Apple", "Apricot", "Berry", "Cherry"];
        var search = new SearchBox { Name = "PreviewSearchBox", Placeholder = "Filter fruit", HorizontalAlignment = Alignment.Stretch };
        var result = new Label { Text = string.Join(", ", choices), Wrapping = TextWrapping.Wrap };
        search.TextChanged += (_, _) =>
        {
            result.Text = string.Join(", ", choices.Where(choice => choice.Contains(search.Text, StringComparison.OrdinalIgnoreCase)));
            return default;
        };
        return PreviewStack(search, result);
    }

    private static DatePicker CreateDateExample() => new()
    {
        Name = "PreviewDatePicker",
        HorizontalAlignment = Alignment.Stretch,
    };

    private static DatePicker CreateDateTryExample() => new()
    {
        Name = "PreviewDatePicker",
        Value = ContinuousDateOnly.FromDateOnly(new DateOnly(2026, 6, 15)),
        HorizontalAlignment = Alignment.Stretch,
    };

    private static ProgressBar CreateProgressExample() => new() { Name = "PreviewProgressBar" };

    private static StackPanel CreateProgressTryExample()
    {
        var progress = new ProgressBar { Name = "PreviewProgressBar", Value = 0.25, HorizontalAlignment = Alignment.Stretch };
        var advance = new Button { Text = "Advance", Style = ButtonStyle.Secondary };
        advance.Click += (_, _) =>
        {
            progress.Value = progress.Value == 1 ? 0.25 : Math.Min(1, progress.Value + 0.25);
            return default;
        };
        return PreviewStack(progress, advance);
    }
}
