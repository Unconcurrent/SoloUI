using System.Globalization;
using SoloUI.Controls;
using SoloUI.Text;

namespace SoloUI.Designer;

internal sealed class FontEditor : StackPanel, ICellEditor<Font?>, IInspectorDraft<Font?>
{
    private static readonly CultureInfo _culture = CultureInfo.InvariantCulture;
    private readonly TextBox _family = new() { Name = "FontFamily" };
    private readonly NumericBox _size = new(StepSize) { Name = "FontSize" };
    private readonly NumericBox _weight = new(StepWeight) { Name = "FontWeight" };
    private readonly ComboBox _style = new() { Name = "FontStyle", Items = ["Regular", "Italic"] };
    private readonly Label _error = new() { Wrapping = TextWrapping.Wrap, Visible = false };
    private Font? _accepted;

    private FontEditor()
    {
        Controls.Add(new Label { Text = "Family" });
        Controls.Add(_family);
        Controls.Add(new Grid
        {
            Columns = 2,
            Controls = [Labeled("Size", _size), Labeled("Weight", _weight)],
        });
        Controls.Add(_style);
        Controls.Add(_error);
    }

    internal static CellEditorBinding<Font?> Create()
    {
        var editor = new FontEditor();
        return new(editor, editor);
    }

    public Font? Value
    {
        get => _accepted;
        set { _accepted = value; Cancel(); }
    }

    bool ICellEditor<Font?>.IsBusy => false;

    public string ErrorText
    {
        get => _error.Text;
        set { _error.Text = value; _error.Visible = value.Length != 0; }
    }

    public void Cancel()
    {
        _family.Text = _accepted?.Family ?? string.Empty;
        _size.Text = _accepted?.Size.ToString("R", _culture) ?? string.Empty;
        _weight.Text = (_accepted?.Weight ?? 400).ToString(_culture);
        _style.SelectedIndex = _accepted?.Style == FontStyle.Italic ? 1 : 0;
        ErrorText = _size.ErrorText = _weight.ErrorText = string.Empty;
    }

    void IInspectorDraft<Font?>.Accept(Font? value)
    {
        _accepted = value;
        if (value is not { } font || font.Family != _family.Text || !ReadSize(_size.Text, out float size) || size != font.Size ||
            !ReadWeight(_weight.Text, out int weight) || weight != font.Weight ||
            (_style.SelectedIndex == 1 ? FontStyle.Italic : FontStyle.Regular) != font.Style)
        {
            Cancel();
            return;
        }
        ErrorText = _size.ErrorText = _weight.ErrorText = string.Empty;
    }

    public ValueTask<Result<Font?, Exception>> CommitAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested) { return ValueTask.FromCanceled<Result<Font?, Exception>>(cancellationToken); }
        if (string.IsNullOrWhiteSpace(_family.Text) || _family.Text.Contains('\0', StringComparison.Ordinal))
        {
            return Invalid("Enter a font family.");
        }
        if (!ReadSize(_size.Text, out float size)) { return Invalid("Enter a positive finite font size."); }
        if (!ReadWeight(_weight.Text, out int weight)) { return Invalid("Enter a whole weight from 100 to 900."); }
        var style = _style.SelectedIndex == 1 ? FontStyle.Italic : FontStyle.Regular;
        return new(new Result<Font?, Exception>(new Font(_family.Text, size, weight, style)));
    }

    private static StackPanel Labeled(string title, Control field) =>
        new() { Controls = [new Label { Text = title }, field] };

    private static ValueTask<Result<Font?, Exception>> Invalid(string message) =>
        new(new Result<Font?, Exception>(new ArgumentException(message)));

    private static bool ReadSize(string text, out float size) =>
        float.TryParse(text, NumberStyles.Float, _culture, out size) && float.IsFinite(size) && size > 0 &&
        !text.Contains('\0', StringComparison.Ordinal);

    private static bool ReadWeight(string text, out int weight) =>
        int.TryParse(text, NumberStyles.Integer, _culture, out weight) && weight is >= 100 and <= 900 &&
        !text.Contains('\0', StringComparison.Ordinal);

    private static void StepSize(NumericBox field, int steps)
    {
        if (!ReadSize(field.Text, out float size)) { field.ErrorText = "Enter a positive finite font size."; return; }
        float next = Math.Clamp(size + steps, .1f, float.MaxValue);
        field.Text = next.ToString("R", _culture);
        field.ErrorText = string.Empty;
    }

    private static void StepWeight(NumericBox field, int steps)
    {
        if (!ReadWeight(field.Text, out int weight)) { field.ErrorText = "Enter a weight from 100 to 900."; return; }
        field.Text = Math.Clamp(weight + steps * 100, 100, 900).ToString(_culture);
        field.ErrorText = string.Empty;
    }
}
