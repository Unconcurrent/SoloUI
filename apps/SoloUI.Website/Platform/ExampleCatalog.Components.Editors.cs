using System.Drawing;
using SoloUI.Controls;

namespace SoloUI.Website;

internal static partial class ExampleCatalog
{
    private static Panel[] EditorTiles() =>
    [
        Tile("Label · TextBox · SearchBox", TextFieldSpecimen()),
        Tile("TextArea · live line count", TextExample.CreateContent()),
        Tile("NumericBox · Slider · ProgressBar", NumberSpecimen()),
        Tile("DatePicker · ComboBox · ColorPicker", ChoiceSpecimen()),
    ];

    private static StackPanel TextFieldSpecimen()
    {
        var title = new TextBox { Name = "CatalogTextBox", Text = "Release draft" };
        var status = new Label { Name = "CatalogTextMirror", Text = title.Text };
        title.TextChanged += (_, _) => { status.Text = title.Text; return default; };
        var search = new SearchBox { Name = "CatalogSearchBox", Placeholder = "Find text above" };
        var result = new Label { Name = "CatalogSearchResult", Text = "Type a search and press Enter." };
        search.Search += (_, _) =>
        {
            result.Text = string.IsNullOrWhiteSpace(search.Text) ? "Enter text to find." :
                title.Text.Contains(search.Text, StringComparison.OrdinalIgnoreCase) ? "Draft matches." : "No match.";
            return default;
        };
        return Column(title, status, search, result);
    }

    private static StackPanel NumberSpecimen()
    {
        var number = new NumericBox
        {
            Name = "CatalogNumeric",
            Minimum = 0,
            Maximum = 100,
            Step = 1,
            MaximumDecimalDigits = 2,
            Value = 35,
        };
        var slider = new Slider { Name = "CatalogSlider", Minimum = 0, Maximum = 100, Value = 35 };
        var meter = new ProgressBar { Name = "CatalogProgress", Value = .35 };
        var readout = new Label { Name = "CatalogProgressText", Text = "35% complete" };
        void Set(decimal value)
        {
            number.Value = value;
            value = number.Value;
            slider.Value = (double)value;
            meter.Value = (double)(value / 100);
            readout.Text = $"{value:0.##}% complete";
        }
        number.ValueChanged += (_, _) => { Set(number.Value); return default; };
        slider.ValueChanged += (_, _) => { Set(Math.Round((decimal)slider.Value, 2)); return default; };
        return Column(number, slider, readout, meter);
    }

    private static StackPanel ChoiceSpecimen()
    {
        const DateCalendar historical = DateCalendar.HistoricalGregorian;
        var date = new DatePicker
        {
            Name = "CatalogDate",
            Value = ContinuousDateOnly.FromComponents(new(DateEra.AnnoDomini, 1582, 10, 4), historical).Value,
        };
        var mode = new CheckBox { Name = "CatalogHistorical", Text = "Historical Gregorian", IsChecked = true };
        mode.CheckedChanged += (_, _) =>
        {
            date.CalendarMode = mode.IsChecked == true ? historical : DateCalendar.ProlepticGregorian;
            return default;
        };
        var queue = new ComboBox
        {
            Name = "CatalogCombobox",
            Items = ["Daily review", "Weekly review", "Release review"],
            SelectedIndex = 1,
        };
        var tint = new ColorPicker { Name = "CatalogColorPicker", Value = Color.FromArgb(226, 178, 146) };
        var swatch = new Panel { Name = "CatalogColorSample", BackColor = tint.Value, Size = new(54, 18) };
        var status = new Label { Name = "CatalogChoiceStatus", Text = "October 4 is followed by October 15, 1582." };
        void Changed()
        {
            var draft = date.ParseDraft();
            status.Text = !draft.IsSuccess && draft.Error is DateConversionException { Failure: DateConversionFailure.HistoricalGap }
                ? draft.Error.Message : $"{queue.Text} · {date.Text}";
        }
        date.TextChanged += (_, _) => { Changed(); return default; };
        queue.SelectionChanged += (_, _) => { Changed(); return default; };
        tint.ValueChanged += (_, _) => { swatch.BackColor = tint.Value; return default; };
        return Column(date, mode, queue, Row(tint, swatch), status);
    }
}
