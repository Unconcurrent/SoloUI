using System.Drawing;
using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

internal sealed class BarChartDataEditor : StackPanel, ICellEditor<IReadOnlyList<BarChartItem>>,
    IInspectorDraft<IReadOnlyList<BarChartItem>>
{
    private static readonly CultureInfo _culture = CultureInfo.InvariantCulture;
    private readonly List<Row> _rows = [];
    private readonly StackPanel _items = new();
    private readonly Label _error = new() { Wrapping = TextWrapping.Wrap, Visible = false };
    private IReadOnlyList<BarChartItem> _accepted = [];

    private BarChartDataEditor()
    {
        var add = new Button { Name = "AddBar", Text = "Add bar", Style = ButtonStyle.Secondary };
        add.Click += (_, _) =>
        {
            int suffix = _rows.Count + 1;
            while (_rows.Any(row => row.Key.Text == ("bar" + suffix.ToString(_culture)))) { suffix++; }
            var row = Add(new("bar" + suffix.ToString(_culture), "Bar " + suffix.ToString(_culture), 1));
            row.Caption.Focus();
            Surface?.ReportValueChange(this);
            return default;
        };
        Controls = [_items, add, _error];
    }

    internal static CellEditorBinding<IReadOnlyList<BarChartItem>> Create()
    {
        var editor = new BarChartDataEditor();
        return new(editor, editor);
    }

    public IReadOnlyList<BarChartItem> Value
    {
        get => _accepted;
        set { _accepted = value ?? []; Cancel(); }
    }

    public string ErrorText
    {
        get => _error.Text;
        set { _error.Text = value; _error.Visible = value.Length != 0; }
    }

    bool ICellEditor<IReadOnlyList<BarChartItem>>.IsBusy => false;

    public ValueTask<Result<IReadOnlyList<BarChartItem>, Exception>> CommitAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<Result<IReadOnlyList<BarChartItem>, Exception>>(cancellationToken);
        }
        return new(ReadDraft());
    }

    private Result<IReadOnlyList<BarChartItem>, Exception> ReadDraft()
    {
        var data = new BarChartItem[_rows.Count];
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < data.Length; index++)
        {
            var row = _rows[index];
            var key = row.Key.Text;
            if (string.IsNullOrWhiteSpace(key) || key.Any(char.IsControl) || !keys.Add(key))
            {
                return new(new ArgumentException("Give every bar a unique, nonempty key."));
            }
            if (!Row.ReadNumber(row.Number.Text, out double number))
            {
                return new(new ArgumentException($"Bar {index + 1} needs a finite number."));
            }
            Color color = Color.Empty;
            if (row.Color.Text.Length != 0 && !PrimitiveEditors.TryColor(row.Color.Text, out color))
            {
                return new(new ArgumentException($"Bar {index + 1} needs #RRGGBB, #AARRGGBB, or blank for the theme color."));
            }
            if (!color.IsEmpty && row.AcceptedColor.ToArgb() == color.ToArgb() && !row.AcceptedColor.IsEmpty)
            {
                color = row.AcceptedColor;
            }
            data[index] = new(key, row.Caption.Text, number, color);
        }
        return new(data);
    }

    void IInspectorDraft<IReadOnlyList<BarChartItem>>.Accept(IReadOnlyList<BarChartItem> value)
    {
        _accepted = value;
        var draft = ReadDraft();
        if (!draft.IsSuccess || !draft.Value.SequenceEqual(value)) { Cancel(); return; }
        for (int index = 0; index < _rows.Count; index++) { _rows[index].AcceptedColor = value[index].Color; }
        ErrorText = string.Empty;
    }

    public void Cancel()
    {
        while (_rows.Count > _accepted.Count) { Remove(_rows[^1]); }
        for (int index = 0; index < _accepted.Count; index++)
        {
            if (index == _rows.Count) { Add(_accepted[index]); }
            else { _rows[index].Set(_accepted[index]); }
        }
        ErrorText = string.Empty;
    }

    private Row Add(BarChartItem item)
    {
        var row = new Row();
        row.Remove.Click += (_, _) =>
        {
            Remove(row);
            Surface?.ReportValueChange(this);
            return default;
        };
        row.Set(item);
        _rows.Add(row);
        row.NameFields(_rows.Count);
        _items.Controls.Add(row);
        return row;
    }

    private void Remove(Row row)
    {
        int index = _rows.IndexOf(row);
        if (index < 0) { return; }
        _rows.RemoveAt(index);
        _items.Controls.Remove(row);
        row.Dispose();
        for (; index < _rows.Count; index++) { _rows[index].NameFields(index + 1); }
    }

    private sealed class Row : StackPanel
    {
        private readonly Label _legend = new();
        internal TextBox Key { get; } = new();
        internal TextBox Caption { get; } = new();
        internal NumericBox Number { get; } = new(Step);
        internal TextBox Color { get; } = new() { Placeholder = "Theme color" };
        internal Button Remove { get; } = new() { Text = "Remove", Style = ButtonStyle.Ghost };
        internal Color AcceptedColor { get; set; }

        internal Row()
        {
            var band = new StackPanel { Orientation = Orientation.Horizontal, Controls = [_legend, Remove] };
            var fields = new Grid
            {
                Columns = 2,
                Controls = [Field("Label", Caption), Field("Value", Number), Field("Key", Key), Field("Color", Color)],
            };
            Controls = [band, fields];
        }

        internal void NameFields(int index)
        {
            string id = index.ToString(_culture);
            _legend.Text = "Bar " + id;
            Key.Name = "BarKey" + id;
            Caption.Name = "BarLabel" + id;
            Number.Name = "BarValue" + id;
            Color.Name = "BarColor" + id;
            Remove.Name = "RemoveBar" + id;
        }

        internal void Set(BarChartItem item)
        {
            Key.Text = item.Key;
            Caption.Text = item.Label;
            Number.Text = item.Value.ToString("R", _culture);
            AcceptedColor = item.Color;
            Color.Text = item.Color.IsEmpty ? "" : PrimitiveEditors.FormatColor(item.Color);
        }

        internal static bool ReadNumber(string text, out double value) =>
            double.TryParse(text, NumberStyles.Float, _culture, out value) && double.IsFinite(value) &&
            !text.Any(char.IsControl);

        private static void Step(NumericBox field, int steps)
        {
            if (!ReadNumber(field.Text, out double value)) { return; }
            field.Text = (value + steps).ToString("R", _culture);
        }

        private static StackPanel Field(string label, Control input) => new() { Controls = [new Label { Text = label }, input] };
    }
}
